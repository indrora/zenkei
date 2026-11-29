using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Zenkei.Icons;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Serialization;

/// <summary>
/// Exports a TourDocument to a Pannellum-compatible HTML/JSON tour package.
/// Output structure:
///   &lt;outDir&gt;/index.html
///   &lt;outDir&gt;/tour.json
///   &lt;outDir&gt;/pannellum.min.js  (copied from Assets/Viewer/)
///   &lt;outDir&gt;/pannellum.min.css
///   &lt;outDir&gt;/images/&lt;sceneId&gt;.jpg   (copied from source, or scaled down — see ExportOptions)
///   &lt;outDir&gt;/tiles/&lt;sceneId&gt;/…      (tile pyramid instead of images/, with ExportOptions.Tiles)
///   &lt;outDir&gt;/thumbs/&lt;sceneId&gt;.jpg   (small previews for the scene list and scene-link hovers)
///   &lt;outDir&gt;/files/&lt;name&gt;           (files carried by attachment markers)
///   &lt;outDir&gt;/icons/zk-&lt;name&gt;.png      (built-in marker icon glyphs in use)
///   &lt;outDir&gt;/icons/&lt;name&gt;.{png,svg}  (copied from user icon paths)
///
/// Hotspots are styled entirely by CSS classes written into index.html:
///   zk-hotspot            the round badge
///   zk-type-&lt;type&gt;        badge colour for info / scene / link (same as the editor)
///   zk-icon-&lt;name&gt;        white glyph of a built-in icon, layered on the badge
///   zk-custom-&lt;name&gt;      a user-supplied image that replaces the badge
///
/// Safe to run on a worker thread: it only reads the document and writes files.
/// </summary>
public static class PannellumExporter
{
    private const string BuiltInIconPrefix = "zk-";

    /// <param name="onProgress">
    /// Called after each scene image is written: (scenesCopied, totalScenes).
    /// Invoked on the calling thread — marshal to the UI thread if needed.
    /// </param>
    /// <param name="markerIconPngs">
    /// Glyph PNGs for the built-in marker icons, keyed by icon name — render them with
    /// <see cref="MarkerIconRenderer.RenderGlyphPngs"/> for <see cref="UsedBuiltInIconNames"/>
    /// on the UI thread before calling.  Icons without an entry export as a plain badge.
    /// </param>
    /// <param name="options">Image size, auto-load and scene-list choices; null = <see cref="ExportOptions.Default"/>.</param>
    public static void Export(TourDocument doc, string outputDir, string? tourBaseDir = null,
        Action<string>? log = null, Action<int, int>? onProgress = null,
        IReadOnlyDictionary<string, byte[]>? markerIconPngs = null,
        ExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentException.ThrowIfNullOrEmpty(outputDir);
        options = (options ?? ExportOptions.Default).Normalized();

        // A list of one scene is no use to a visitor — unless it has bookmarks to offer.
        var hasBookmarks  = doc.Scenes.Values.Any(s => s.Markers.Any(m => m.Bookmark));
        var withSceneList = options.SceneList && (doc.Scenes.Count > 1 || hasBookmarks);

        // Scenes that some scene link points at get a thumbnail for the hover preview.
        var previewTargets = options.ScenePreviews
            ? doc.Scenes.Values
                .SelectMany(s => s.Markers.ToList()).OfType<SceneMarker>()
                .Select(m => m.TargetScene)
                .Where(id => !string.IsNullOrEmpty(id) && doc.Scenes.ContainsKey(id))
                .ToHashSet()
            : [];

        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(outputDir, "images"));
        Directory.CreateDirectory(Path.Combine(outputDir, "icons"));
        if (withSceneList || previewTargets.Count > 0)
            Directory.CreateDirectory(Path.Combine(outputDir, "thumbs"));

        var baseDir = tourBaseDir
            ?? (doc.CurrentPath != null ? Path.GetDirectoryName(doc.CurrentPath) : null)
            ?? Directory.GetCurrentDirectory();

        // Copy pannellum assets
        var assetSrc = Path.Combine(AppContext.BaseDirectory, "Assets", "Viewer");
        foreach (var f in new[] { "pannellum.min.js", "pannellum.min.css" })
        {
            var src = Path.Combine(assetSrc, f);
            if (File.Exists(src))
                File.Copy(src, Path.Combine(outputDir, f), overwrite: true);
            else
                log?.Invoke($"Warning: viewer asset missing, the tour will not load without it: {src}");
        }

        // Write images — from ZIP store for .zkp projects, from filesystem for legacy .yml
        var imageMap = new Dictionary<string, string>(); // sceneId → relative images/ path
        var thumbMap = new Dictionary<string, string>(); // sceneId → relative thumbs/ path
        var tileMap  = new Dictionary<string, CubeTiler.Result>(); // sceneId → its tile pyramid
        var sceneEntries = doc.Scenes
            .Where(kv => !string.IsNullOrEmpty(kv.Value.Image))
            .ToList();
        int total = sceneEntries.Count;
        int copied = 0;

        // View limits that cannot work are exported as they are (the viewer copes in its
        // own way), but not silently.
        foreach (var message in ViewLimitCheck.ForTour(doc.Default).Values.Distinct())
            log?.Invoke($"Warning: tour defaults: {message}");
        foreach (var (id, scene) in doc.Scenes)
            foreach (var message in ViewLimitCheck.Messages(scene, doc.Default))
                log?.Invoke($"Warning: scene '{id}': {message}");

        foreach (var (id, scene) in sceneEntries)
        {
            byte[]? bytes;
            if (doc.Store != null)
            {
                bytes = doc.Store.GetImageBytes(scene.Image!);
                if (bytes == null)
                {
                    log?.Invoke($"Warning: image not found in archive for scene '{id}': {scene.Image}");
                    continue;
                }
            }
            else
            {
                var srcImage = Path.IsPathRooted(scene.Image!)
                    ? scene.Image!
                    : Path.Combine(baseDir, scene.Image!);
                if (!File.Exists(srcImage))
                {
                    log?.Invoke($"Warning: image not found for scene '{id}': {srcImage}");
                    continue;
                }
                bytes = File.ReadAllBytes(srcImage);
            }

            // Tiled: a pyramid under tiles/<id>/ replaces the single image.  If the
            // image cannot be tiled (undecodable, tiny) it is exported whole instead.
            CubeTiler.Result? tiles = null;
            // A partial panorama cannot be cut into cube faces (and the viewer's coverage
            // settings only apply to a single image), so it is always exported whole.
            var partial = !PanoramaCoverage.For(scene, doc.Default).IsFull;
            if (options.Tiles && partial)
            {
                log?.Invoke($"Note: scene '{id}' is a partial panorama, so it is exported as one image (not tiled).");
            }
            else if (options.Tiles)
            {
                try
                {
                    tiles = CubeTiler.Generate(bytes, Path.Combine(outputDir, "tiles", id),
                        options.MaxImageWidth, options.JpegQuality);
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Warning: could not tile scene '{id}' ({ex.Message}); exporting it as one image.");
                }
                if (tiles != null)
                {
                    tileMap[id] = tiles;
                    log?.Invoke($"Tiled scene '{id}': {tiles.TileCount} tiles, {tiles.MaxLevel} levels, {tiles.CubeResolution} px cube");
                }
                else
                {
                    log?.Invoke($"Note: scene '{id}' is exported as one image (not tiled).");
                }
            }

            if (tiles == null)
            {
                // Scale down when asked to and the image is wider than the limit; otherwise
                // the original bytes go out untouched (no re-encoding, no quality loss).
                var ext    = Path.GetExtension(scene.Image!).ToLowerInvariant();
                var scaled = options.MaxImageWidth is { } maxWidth
                    ? ImageScaler.ScaleDown(bytes, maxWidth, options.JpegQuality)
                    : null;
                var destName = scaled != null ? $"{id}.jpg" : $"{id}{ext}";
                File.WriteAllBytes(Path.Combine(outputDir, "images", destName), scaled ?? bytes);
                imageMap[id] = $"images/{destName}";
                log?.Invoke(scaled != null
                    ? $"Wrote image: {destName} (scaled to {options.MaxImageWidth} px wide)"
                    : $"Copied image: {destName}");
            }

            if (withSceneList || previewTargets.Contains(id))
            {
                var thumb = ImageScaler.ScaleDown(bytes, ThumbnailWidth, ThumbnailQuality, always: true);
                if (thumb != null)
                {
                    File.WriteAllBytes(Path.Combine(outputDir, "thumbs", $"{id}.jpg"), thumb);
                    thumbMap[id] = $"thumbs/{id}.jpg";
                }
                else
                {
                    // The list still works without a picture.
                    log?.Invoke($"Warning: could not make a thumbnail for scene '{id}'.");
                }
            }

            onProgress?.Invoke(++copied, total);
        }

        // Attachment files: one copy per file in use, under files/.
        var attachmentUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // key → relative URL
        foreach (var marker in doc.Scenes.Values.SelectMany(s => s.Markers.ToList()).OfType<AttachmentMarker>())
        {
            var key = marker.File;
            if (string.IsNullOrEmpty(key) || attachmentUrls.ContainsKey(key)) continue;

            byte[]? bytes = doc.Store?.GetImageBytes(key);
            if (bytes == null)
            {
                // Legacy loose-file project: the "key" is a path beside the tour file.
                var source = Path.IsPathRooted(key) ? key : Path.Combine(baseDir, key);
                if (File.Exists(source)) bytes = File.ReadAllBytes(source);
            }
            if (bytes == null)
            {
                log?.Invoke($"Warning: attachment not found, its marker exports without a file: {key}");
                continue;
            }

            Directory.CreateDirectory(Path.Combine(outputDir, "files"));
            var fileName = CssSafeFileName(Path.GetFileName(key));
            File.WriteAllBytes(Path.Combine(outputDir, "files", fileName), bytes);
            attachmentUrls[key] = $"files/{fileName}";
            log?.Invoke($"Copied attachment: {fileName}");
        }

        // Built-in marker icons: write the glyph PNG for each one a marker uses.
        var builtInIconFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // name → icons/ file
        foreach (var name in UsedBuiltInIconNames(doc))
        {
            if (markerIconPngs == null || !markerIconPngs.TryGetValue(name, out var png) || png.Length == 0)
            {
                log?.Invoke($"Warning: no image supplied for marker icon '{name}'; its markers export as plain badges.");
                continue;
            }
            var fileName = $"{BuiltInIconPrefix}{name}.png";
            File.WriteAllBytes(Path.Combine(outputDir, "icons", fileName), png);
            builtInIconFiles[name] = fileName;
        }
        if (builtInIconFiles.Count > 0)
            log?.Invoke($"Wrote {builtInIconFiles.Count} marker icon(s).");

        // Copy user icons (legacy projects: name → image path in the tour file).
        var customIconFiles = new Dictionary<string, string>(); // iconName → icons/ file
        // SVG icons that are a complete badge (their own disc included), by icon name.
        var wholeBadgeIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path) in doc.Icons)
        {
            // Imported icons live in the archive; legacy projects point at a file.
            var iconBytes = doc.Store?.GetImageBytes(path);
            if (iconBytes == null)
            {
                var srcIcon = Path.IsPathRooted(path) ? path : Path.Combine(baseDir, path);
                if (!File.Exists(srcIcon)) { log?.Invoke($"Warning: icon not found '{name}': {srcIcon}"); continue; }
                iconBytes = File.ReadAllBytes(srcIcon);
            }
            // Name the copy after the icon, not the source file, so the CSS below can
            // find it whatever the original was called.
            var destName = CssSafe(name) + Path.GetExtension(path).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(outputDir, "icons", destName), iconBytes);
            customIconFiles[name] = destName;
            if (destName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                && Encoding.UTF8.GetString(iconBytes).Contains(Zenkei.Icons.IconDrawing.WholeBadgeMarker, StringComparison.Ordinal))
                wholeBadgeIcons.Add(name);
            log?.Invoke($"Copied icon: {destName}");
        }

        // Plain UTF-8 without a byte-order mark, as web servers and JSON tools expect.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        // Build tour.json
        var tourJson = BuildTourJson(doc, imageMap, thumbMap, tileMap, customIconFiles, attachmentUrls, options, withSceneList);
        File.WriteAllText(Path.Combine(outputDir, "tour.json"), tourJson, utf8);
        log?.Invoke("Wrote tour.json");

        // Build index.html
        var css  = BuildHotspotCss(builtInIconFiles, customIconFiles, wholeBadgeIcons);
        var html = TourPageTemplate.Build(doc.Information.Title, css);
        File.WriteAllText(Path.Combine(outputDir, "index.html"), html, utf8);
        log?.Invoke("Wrote index.html");
    }

    // Scene-list previews: 2:1 panoramas shown at 80×40 CSS px, so 320 px covers 4× displays.
    private const int ThumbnailWidth   = 320;
    private const int ThumbnailQuality = 80;

    /// <summary>
    /// Names of the built-in icons the tour's markers resolve to (type defaults
    /// included), i.e. the glyphs an export needs.  Markers that use a custom icon from
    /// <see cref="TourDocument.Icons"/> are not counted.
    /// </summary>
    public static IReadOnlyCollection<string> UsedBuiltInIconNames(TourDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var scene in doc.Scenes.Values)
            foreach (var marker in scene.Markers.ToList()) // snapshot: the UI may be editing
                if (!UsesCustomIcon(marker, doc.Icons))
                    names.Add(MarkerIconLibrary.Resolve(marker).Name);
        return names;
    }

    private static bool UsesCustomIcon(MarkerBase marker, IReadOnlyDictionary<string, string> customIcons) =>
        !string.IsNullOrEmpty(marker.Marker) && customIcons.ContainsKey(marker.Marker);

    private static string BuildTourJson(
        TourDocument doc,
        Dictionary<string, string> imageMap,
        Dictionary<string, string> thumbMap,
        Dictionary<string, CubeTiler.Result> tileMap,
        Dictionary<string, string> customIconFiles,
        Dictionary<string, string> attachmentUrls,
        ExportOptions options,
        bool withSceneList)
    {
        using var ms = new MemoryStream();
        using var jw = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true });

        jw.WriteStartObject();

        // Read by index.html, ignored by Pannellum (as are the "zk…" keys further down).
        jw.WriteStartObject("zenkei");
        jw.WriteString("title", doc.Information.Title ?? "");
        jw.WriteString("author", doc.Information.Author ?? "");
        jw.WriteBoolean("sceneList", withSceneList);
        jw.WriteEndObject();

        // default section
        jw.WriteStartObject("default");
        // Open on the scene chosen in the project, falling back to the first one when
        // none is set or the setting points at a scene that no longer exists.
        var firstScene = !string.IsNullOrEmpty(doc.Default.FirstScene) && doc.Scenes.ContainsKey(doc.Default.FirstScene)
            ? doc.Default.FirstScene
            : doc.Scenes.Keys.FirstOrDefault() ?? "";
        jw.WriteString("firstScene", firstScene);
        jw.WriteNumber("hfov", doc.Default.HFov);
        // Tour-wide viewer defaults.  Pannellum itself applies its "default" section
        // to every scene and lets a scene's own setting win, which is exactly the
        // inheritance the editor shows.
        foreach (var (key, get, _) in ViewerSettingTable.Numbers)
            if (get(doc.Default) is { } number)
                jw.WriteNumber(key, number);
        if (doc.Default.Compass)
            jw.WriteBoolean("compass", true);
        // Whole-viewer options.  The scene fade is always written: the editor's own
        // default (one second) differs from the viewer's (none).
        var viewer = doc.Viewer;
        foreach (var (key, get, _, inverted) in TourViewerOptions.Flags)
            if (get(viewer) is { } flag)
                jw.WriteBoolean(key, inverted ? !flag : flag);
        foreach (var (key, get, _) in TourViewerOptions.Numbers)
        {
            if (key == "sceneFadeDuration") continue; // written below, with its default
            if (get(viewer) is { } number)
                jw.WriteNumber(key, number);
        }
        jw.WriteNumber("sceneFadeDuration", viewer.SceneFadeDuration ?? ViewerBuiltIns.SceneFadeDuration);
        switch (viewer.MouseZoom)
        {
            case MouseZoomMode.On:             jw.WriteBoolean("mouseZoom", true); break;
            case MouseZoomMode.Off:            jw.WriteBoolean("mouseZoom", false); break;
            case MouseZoomMode.FullScreenOnly: jw.WriteString("mouseZoom", "fullscreenonly"); break;
        }
        if (viewer.BackgroundRgb is { } rgb)
        {
            // The viewer takes red, green and blue from 0 to 1.
            jw.WriteStartArray("backgroundColor");
            jw.WriteNumberValue(Round(rgb.R));
            jw.WriteNumberValue(Round(rgb.G));
            jw.WriteNumberValue(Round(rgb.B));
            jw.WriteEndArray();
        }
        if (options.AutoLoad)
            jw.WriteBoolean("autoLoad", true);
        jw.WriteEndObject();

        // scenes section
        jw.WriteStartObject("scenes");
        foreach (var (id, scene) in doc.Scenes)
        {
            jw.WriteStartObject(id);
            if (tileMap.TryGetValue(id, out var tiles))
            {
                // Paths follow CubeTiler's layout: <level>/<face><row>_<column>.jpg
                jw.WriteString("type", "multires");
                jw.WriteStartObject("multiRes");
                jw.WriteString("basePath", $"tiles/{id}");
                jw.WriteString("path", "/%l/%s%y_%x");
                jw.WriteString("fallbackPath", "/fallback/%s");
                jw.WriteString("extension", "jpg");
                jw.WriteNumber("tileResolution", tiles.TileResolution);
                jw.WriteNumber("maxLevel", tiles.MaxLevel);
                jw.WriteNumber("cubeResolution", tiles.CubeResolution);
                jw.WriteEndObject();
            }
            else
            {
                jw.WriteString("type", "equirectangular");
                jw.WriteString("panorama", imageMap.GetValueOrDefault(id, ""));
            }
            jw.WriteString("title", scene.Title);
            // Only the scene list reads zkThumb; hover previews use zkPreview on the link.
            if (withSceneList && thumbMap.TryGetValue(id, out var thumb))
                jw.WriteString("zkThumb", thumb);

            var (initYaw, initPitch) = RadToPannellum(scene.Initial.Yaw, scene.Initial.Pitch);
            jw.WriteNumber("yaw", Round(initYaw));
            jw.WriteNumber("pitch", Round(initPitch));
            jw.WriteNumber("hfov", scene.HFov ?? doc.Default.HFov);

            // Optional per-scene viewer settings; the YAML keys are Pannellum's own names.
            if (!string.IsNullOrWhiteSpace(scene.Author))
                jw.WriteString("author", scene.Author);
            foreach (var (key, get, _) in ViewerSettingTable.Numbers)
                if (get(scene) is { } number)
                    jw.WriteNumber(key, number);
            if (scene.Compass is { } compass)
                jw.WriteBoolean("compass", compass);

            // Bookmarked markers, listed under the scene in the page's Scenes panel.
            var bookmarks = withSceneList ? scene.Markers.ToList().Where(m => m.Bookmark).ToList() : [];
            if (bookmarks.Count > 0)
            {
                jw.WriteStartArray("zkBookmarks");
                foreach (var m in bookmarks)
                {
                    var at = m.Coords ?? new YawPitch(0.0, Math.PI / 2);
                    var (bYaw, bPitch) = RadToPannellum(at.Yaw, at.Pitch);
                    jw.WriteStartObject();
                    jw.WriteString("label", BookmarkLabel(m, doc));
                    jw.WriteNumber("yaw", Round(bYaw));
                    jw.WriteNumber("pitch", Round(bPitch));
                    jw.WriteString("badge", BadgeClasses(m, customIconFiles));
                    jw.WriteEndObject();
                }
                jw.WriteEndArray();
            }

            if (scene.Markers.Count > 0)
            {
                jw.WriteStartArray("hotSpots");
                foreach (var m in scene.Markers.ToList())
                    WriteHotspot(jw, m, customIconFiles, attachmentUrls,
                        options.ScenePreviews ? thumbMap : null);
                jw.WriteEndArray();
            }

            jw.WriteEndObject();
        }
        jw.WriteEndObject();

        jw.WriteEndObject();
        jw.Flush();

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteHotspot(
        Utf8JsonWriter jw,
        MarkerBase m,
        Dictionary<string, string> customIconFiles,
        Dictionary<string, string> attachmentUrls,
        Dictionary<string, string>? previews)
    {
        var coords = m.Coords ?? new YawPitch(0.0, Math.PI / 2);
        var (yaw, pitch) = RadToPannellum(coords.Yaw, coords.Pitch);

        jw.WriteStartObject();
        jw.WriteNumber("yaw", Round(yaw));
        jw.WriteNumber("pitch", Round(pitch));

        switch (m)
        {
            case LinkMarker lm:
                jw.WriteString("type", "info");
                jw.WriteString("text", LinkLabel(lm));
                // "URL" makes Pannellum open a new tab itself.  An embedded link must not
                // have it; index.html attaches a click handler to "zkEmbed" instead.
                // A video site's watch page cannot be framed, so a recognised address is
                // swapped for the site's player; the original stays as the "open in a new
                // tab" target (zkEmbedPage).
                if (lm.Embed && !string.IsNullOrWhiteSpace(lm.Url))
                {
                    var player = EmbedUrls.ToPlayerUrl(lm.Url);
                    jw.WriteString("zkEmbed", player ?? lm.Url);
                    if (player != null) jw.WriteString("zkEmbedPage", lm.Url.Trim());
                }
                else
                {
                    jw.WriteString("URL", lm.Url);
                }
                break;
            case InfoMarker im:
                jw.WriteString("type", "info");
                jw.WriteString("text", im.Text);
                break;
            case AttachmentMarker am:
            {
                var name = string.IsNullOrWhiteSpace(am.FileName) ? Path.GetFileName(am.File) : am.FileName.Trim();
                jw.WriteString("type", "info");
                jw.WriteString("text", !string.IsNullOrWhiteSpace(am.Text)  ? am.Text.Trim()
                                     : !string.IsNullOrWhiteSpace(am.Title) ? am.Title.Trim()
                                     : !string.IsNullOrEmpty(name)          ? name
                                     : "Attachment");
                // index.html opens a preview for "zkAttachment"; without the file the
                // marker is still shown, as a plain tooltip.
                if (attachmentUrls.TryGetValue(am.File, out var url))
                {
                    jw.WriteStartObject("zkAttachment");
                    jw.WriteString("url", url);
                    jw.WriteString("name", string.IsNullOrEmpty(name) ? Path.GetFileName(url) : name);
                    jw.WriteString("kind", AttachmentKind(name));
                    if (!string.IsNullOrWhiteSpace(am.Title))   jw.WriteString("title", am.Title.Trim());
                    if (!string.IsNullOrWhiteSpace(am.Caption)) jw.WriteString("caption", am.Caption.Trim());
                    jw.WriteEndObject();
                }
                break;
            }
            case SceneMarker sm:
                jw.WriteString("type", "scene");
                jw.WriteString("sceneId", sm.TargetScene);
                if (!string.IsNullOrEmpty(sm.Text))
                    jw.WriteString("text", sm.Text);
                // index.html shows this picture of the destination while hovering the link.
                if (previews != null && previews.TryGetValue(sm.TargetScene, out var preview))
                    jw.WriteString("zkPreview", preview);
                break;
        }

        // Pannellum appends cssClass to its positioning class, so several classes are fine.
        jw.WriteString("cssClass", "zk-hotspot " + BadgeClasses(m, customIconFiles));

        jw.WriteEndObject();
    }

    private static string BuildHotspotCss(
        Dictionary<string, string> builtInIconFiles,
        Dictionary<string, string> customIconFiles,
        HashSet<string> wholeBadgeIcons)
    {
        var sb = new StringBuilder();

        // The badge.  Pannellum centres hotspots on their box, so any size works.
        sb.AppendLine("    .zk-hotspot { width: 32px; height: 32px; box-sizing: border-box; border-radius: 50%;");
        sb.AppendLine("      border: 2px solid rgba(255,255,255,0.85); background-color: rgb(120,120,120);");
        sb.AppendLine("      background-repeat: no-repeat; background-position: center; background-size: 20px 20px;");
        sb.AppendLine("      box-shadow: 0 1px 4px rgba(0,0,0,0.5); cursor: pointer; }");
        sb.AppendLine("    .zk-hotspot:hover { filter: brightness(1.2); }");

        // Badge colours, matching the editor.
        foreach (var type in MarkerIconLibrary.MarkerTypes)
        {
            var (fill, _) = MarkerIconLibrary.ColorsFor(type);
            sb.AppendLine($"    .zk-type-{type} {{ background-color: rgb({fill.R},{fill.G},{fill.B}); }}");
        }

        foreach (var (name, file) in builtInIconFiles.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.AppendLine($"    .zk-icon-{CssSafe(name)} {{ background-image: url('icons/{file}'); }}");

        foreach (var (name, file) in customIconFiles.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && !wholeBadgeIcons.Contains(name))
            {
                // An icon taken from an icon set: a drawing on the type's disc, just
                // like a built-in icon (the browser draws the SVG itself).  One saved
                // with a disc of its own falls through to the whole-badge rule below.
                sb.AppendLine($"    .zk-custom-{CssSafe(name)} {{ background-image: url('icons/{file}'); }}");
                continue;
            }
            // An imported picture, or a set icon with its own disc, is the whole hotspot:
            // no disc and no border from the marker type.
            sb.AppendLine($"    .zk-custom-{CssSafe(name)} {{ background-image: url('icons/{file}'); background-size: cover;" +
                          " background-color: transparent; border: none; border-radius: 0; box-shadow: none; }");
        }

        return sb.ToString();
    }

    /// <summary>The CSS classes that colour a marker's badge and give it its icon.</summary>
    private static string BadgeClasses(MarkerBase m, Dictionary<string, string> customIconFiles)
    {
        var typeClass = $"zk-type-{CssSafe(m.Type)}";
        return !string.IsNullOrEmpty(m.Marker) && customIconFiles.ContainsKey(m.Marker)
            ? $"{typeClass} zk-custom-{CssSafe(m.Marker)}"
            : $"{typeClass} zk-icon-{CssSafe(MarkerIconLibrary.Resolve(m).Name)}";
    }

    /// <summary>
    /// What a bookmark is called in the Scenes panel: the marker's own text or label
    /// (first line), else what it leads to, else its kind.
    /// </summary>
    internal static string BookmarkLabel(MarkerBase m, TourDocument doc)
    {
        string? text = m switch
        {
            InfoMarker im       => im.Text,
            SceneMarker sm      => !string.IsNullOrWhiteSpace(sm.Text) ? sm.Text
                                 : doc.Scenes.TryGetValue(sm.TargetScene ?? "", out var target)
                                       ? (string.IsNullOrWhiteSpace(target.Title) ? target.Id : target.Title)
                                       : sm.TargetScene,
            LinkMarker lm       => LinkLabel(lm),
            AttachmentMarker am => !string.IsNullOrWhiteSpace(am.Text) ? am.Text
                                 : !string.IsNullOrWhiteSpace(am.Title) ? am.Title : am.FileName,
            _                   => null,
        };

        var line = (text ?? "").Split('\n', '\r')[0].Trim();
        if (line.Length > 60) line = line[..59] + "…";
        if (line.Length > 0) return line;

        return m switch
        {
            SceneMarker      => "Scene link",
            LinkMarker       => "Link",
            AttachmentMarker => "Attachment",
            _                => "Point of interest",
        };
    }

    /// <summary>
    /// How the tour page previews a file, from its extension: "image", "video" and
    /// "audio" get the matching element, "frame" (PDF, plain text) is shown in a frame,
    /// and "file" has no preview — only download / open.
    /// </summary>
    internal static string AttachmentKind(string? fileName) =>
        Path.GetExtension(fileName ?? "").ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".avif" or ".bmp" or ".svg" => "image",
            ".mp4" or ".webm" or ".ogv" or ".mov" or ".m4v"                                 => "video",
            ".mp3" or ".wav" or ".ogg" or ".oga" or ".m4a" or ".flac" or ".aac"              => "audio",
            ".pdf" or ".txt"                                                                => "frame",
            _                                                                               => "file",
        };

    /// <summary>A file name safe to use in a URL path without escaping.</summary>
    private static string CssSafeFileName(string name)
    {
        var ext  = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        return CssSafe(stem) + new string(ext.Where(c => char.IsAsciiLetterOrDigit(c) || c == '.').ToArray());
    }

    /// <summary>Tooltip (and embedded-window title) for a web link: its label, else the site name.</summary>
    private static string LinkLabel(LinkMarker link)
    {
        if (!string.IsNullOrWhiteSpace(link.Text)) return link.Text.Trim();
        if (Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            return uri.Host;
        return "Link";
    }

    /// <summary>
    /// Reduces a name to characters that are safe in a CSS class and a file name
    /// (letters, digits, '-', '_').  Icon names from hand-written tour files can
    /// contain anything.
    /// </summary>
    private static string CssSafe(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "unnamed";
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return sb.ToString();
    }

    // Converts our internal radians (yaw: -π..π, pitch: 0..π top-to-bottom)
    // to Pannellum degrees (yaw: -180..180, pitch: 90=up..-90=down)
    private static (double yaw, double pitch) RadToPannellum(double yawRad, double pitchRad)
    {
        var yaw = yawRad * (180.0 / Math.PI);
        var pitch = 90.0 - pitchRad * (180.0 / Math.PI);
        return (yaw, pitch);
    }

    private static double Round(double v) =>
        Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
