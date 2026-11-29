using System.Globalization;
using System.Text;
using Zenkei.Models;
using Zenkei.Models.Markers;
using Zenkei.Storage;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Zenkei.Serialization;

/// <summary>
/// Loads and saves TourDocument to/from the YAML manifest format.
///
/// Two storage backends are supported:
///   • Legacy .yml  – Load(filePath) / Save(doc, filePath) with file-relative image paths.
///   • ZIP .zkp     – LoadFromStore(store) / SaveManifestToStore(doc) with store-entry keys.
/// </summary>
public static class TourYamlSerializer
{
    // ─── Public API ──────────────────────────────────────────────────────────

    /// <summary>Reads a legacy loose-file .yml project from disk.</summary>
    public static TourDocument Load(string filePath)
    {
        var yaml    = File.ReadAllText(filePath);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        var doc     = Deserialize(yaml, baseDir);
        doc.FilePath = filePath;
        return doc;
    }

    /// <summary>Writes a legacy loose-file .yml project to disk.</summary>
    public static void Save(TourDocument doc, string filePath)
    {
        var yaml = Serialize(doc);
        using var writer = new StreamWriter(filePath, append: false, Encoding.UTF8);
        writer.Write(yaml);
    }

    /// <summary>Reads a .zkp project from a <see cref="ZipProjectStore"/>.</summary>
    public static TourDocument LoadFromStore(ZipProjectStore store)
    {
        var yaml = store.GetManifestYaml();
        // No baseDir for ZIP projects — images are keyed by store entry, not filesystem path.
        var doc  = string.IsNullOrEmpty(yaml) ? new TourDocument() : Deserialize(yaml, baseDir: null);
        doc.Store = store;
        return doc;
    }

    /// <summary>
    /// Serialises <paramref name="doc"/> and stores the YAML as the manifest inside
    /// <c>doc.Store</c>.  Does not write to disk; call <see cref="ZipProjectStore.SaveToFile"/>
    /// after this to persist.
    /// </summary>
    public static void SaveManifestToStore(TourDocument doc)
    {
        if (doc.Store == null) throw new InvalidOperationException("Document has no store.");
        doc.Store.PutManifestYaml(Serialize(doc));
    }

    /// <summary>Serialises <paramref name="doc"/> to a YAML string.</summary>
    public static string Serialize(TourDocument doc)
    {
        var root = new YamlMappingNode();

        var info = new YamlMappingNode();
        info.Add("author", doc.Information.Author ?? "");
        info.Add("title",  doc.Information.Title  ?? "");
        root.Add("information", info);

        var defaults = new YamlMappingNode();
        defaults.Add("hfov", NumNode(doc.Default.HFov));
        if (!string.IsNullOrEmpty(doc.Default.FirstScene))
            defaults.Add("firstScene", doc.Default.FirstScene);
        // Only written for a non-default theme, so existing files are unchanged.
        if (doc.Default.MarkerTheme != Zenkei.Icons.MarkerIconTheme.Fluent)
            defaults.Add("markerTheme", doc.Default.MarkerTheme.ToString().ToLowerInvariant());
        // Tour-wide viewer defaults: written only when set, like the per-scene ones.
        foreach (var (key, get, _) in ViewerSettingTable.Numbers)
            if (get(doc.Default) is { } number)
                defaults.Add(key, NumNode(number));
        if (doc.Default.Compass)
            defaults.Add("compass", "true");
        root.Add("default", defaults);

        // Whole-viewer options, under the viewer's own names; the section is only
        // written when something is set, so existing files are unchanged.
        if (!doc.Viewer.IsEmpty)
        {
            var viewer = new YamlMappingNode();
            foreach (var (key, get, _, inverted) in TourViewerOptions.Flags)
                if (get(doc.Viewer) is { } flag)
                    viewer.Add(key, (inverted ? !flag : flag) ? "true" : "false");
            foreach (var (key, get, _) in TourViewerOptions.Numbers)
                if (get(doc.Viewer) is { } number)
                    viewer.Add(key, NumNode(number));
            if (doc.Viewer.MouseZoom != MouseZoomMode.Default)
                viewer.Add("mouseZoom", doc.Viewer.MouseZoom switch
                {
                    MouseZoomMode.On  => "true",
                    MouseZoomMode.Off => "false",
                    _                 => "fullscreenonly",
                });
            if (doc.Viewer.BackgroundColor is { } background)
                viewer.Add("backgroundColor", background);
            root.Add("viewer", viewer);
        }

        var scenesMap = new YamlMappingNode();
        foreach (var (id, scene) in doc.Scenes)
        {
            var sceneMap = new YamlMappingNode();
            sceneMap.Add("image", scene.Image);
            sceneMap.Add("title", scene.Title);
            if (!string.IsNullOrEmpty(scene.Description))
                sceneMap.Add("description", scene.Description);
            if (scene.HFov.HasValue)
                sceneMap.Add("hfov", NumNode(scene.HFov.Value));

            sceneMap.Add("initial", FlowSeq(NumNode(scene.Initial.Yaw), NumNode(scene.Initial.Pitch)));

            // Optional viewer settings: written only when set.
            if (!string.IsNullOrEmpty(scene.Author))
                sceneMap.Add("author", scene.Author);
            foreach (var (key, get, _) in ViewerSettingTable.Numbers)
                if (get(scene) is { } number)
                    sceneMap.Add(key, NumNode(number));
            // true and false are both worth writing: false overrides a tour default of true.
            if (scene.Compass is { } compass)
                sceneMap.Add("compass", compass ? "true" : "false");

            if (scene.Markers.Count > 0)
            {
                var markersSeq = new YamlSequenceNode();
                foreach (var m in scene.Markers)
                    markersSeq.Add(BuildMarkerNode(m));
                sceneMap.Add("markers", markersSeq);
            }

            scenesMap.Add(id, sceneMap);
        }
        root.Add("scenes", scenesMap);

        if (doc.Icons.Count > 0)
        {
            var iconsMap = new YamlMappingNode();
            foreach (var (name, path) in doc.Icons)
                iconsMap.Add(name, path);
            root.Add("markers", iconsMap);
        }

        var yamlStream = new YamlStream(new YamlDocument(root));
        var sb = new StringBuilder();
        using var writer = new StringWriter(sb);
        yamlStream.Save(writer, assignAnchors: false);
        return sb.ToString();
    }

    // ─── Internal parse helpers ───────────────────────────────────────────────

    /// <summary>
    /// Parses a YAML string into a TourDocument.
    /// <paramref name="baseDir"/> is set on each scene for resolving file-relative image
    /// paths; pass null for ZIP projects where images come from the store.
    /// </summary>
    private static TourDocument Deserialize(string yaml, string? baseDir)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));

        var doc = new TourDocument();
        if (stream.Documents.Count == 0) return doc;

        var root = (YamlMappingNode)stream.Documents[0].RootNode;

        if (TryGetMapping(root, "information", out var infoNode))
        {
            doc.Information.Author = GetString(infoNode, "author") ?? "";
            doc.Information.Title  = GetString(infoNode, "title")  ?? "Untitled Tour";
        }

        if (TryGetMapping(root, "default", out var defNode))
        {
            if (TryGetDouble(defNode, "hfov", out var hfov))
                doc.Default.HFov = hfov;
            var firstScene = GetString(defNode, "firstScene");
            if (!string.IsNullOrEmpty(firstScene))
                doc.Default.FirstScene = firstScene;
            doc.Default.MarkerTheme = Zenkei.Icons.MarkerIconLibrary.ParseTheme(GetString(defNode, "markerTheme"));
            foreach (var (key, _, set) in ViewerSettingTable.Numbers)
                if (TryGetDouble(defNode, key, out var number))
                    set(doc.Default, number);
            doc.Default.Compass = GetBool(defNode, "compass");
        }

        if (TryGetMapping(root, "viewer", out var viewerNode))
        {
            foreach (var (key, _, set, inverted) in TourViewerOptions.Flags)
                if (GetString(viewerNode, key) != null)
                    set(doc.Viewer, GetBool(viewerNode, key) != inverted);
            foreach (var (key, _, set) in TourViewerOptions.Numbers)
                if (TryGetDouble(viewerNode, key, out var number))
                    set(doc.Viewer, number);
            if (GetString(viewerNode, "mouseZoom")?.Trim() is { Length: > 0 } mouseZoom)
                doc.Viewer.MouseZoom =
                    mouseZoom.Equals("fullscreenonly", StringComparison.OrdinalIgnoreCase) ? MouseZoomMode.FullScreenOnly
                    : GetBool(viewerNode, "mouseZoom") ? MouseZoomMode.On : MouseZoomMode.Off;
            doc.Viewer.BackgroundColor = GetString(viewerNode, "backgroundColor"); // normalised by the setter
        }

        if (TryGetMapping(root, "markers", out var iconsNode))
        {
            foreach (var kvp in iconsNode.Children)
                doc.Icons[Scalar(kvp.Key)] = Scalar(kvp.Value);
        }

        if (TryGetMapping(root, "scenes", out var scenesNode))
        {
            foreach (var kvp in scenesNode.Children)
            {
                var id       = Scalar(kvp.Key);
                var sceneMap = (YamlMappingNode)kvp.Value;
                var scene    = ParseScene(id, sceneMap);
                scene.BaseDirectory = baseDir;
                doc.Scenes[id] = scene;
            }
        }

        return doc;
    }

    private static Scene ParseScene(string id, YamlMappingNode node)
    {
        var scene = new Scene { Id = id };
        scene.Image       = GetString(node, "image")       ?? "";
        scene.Title       = GetString(node, "title")       ?? id;
        scene.Description = GetString(node, "description");

        if (TryGetDouble(node, "hfov", out var hfov))
            scene.HFov = hfov;

        scene.Author = GetString(node, "author");
        foreach (var (key, _, set) in ViewerSettingTable.Numbers)
            if (TryGetDouble(node, key, out var number))
                set(scene, number);
        // Absent = follow the tour's default; present = this scene's own choice.
        scene.Compass = GetString(node, "compass") == null ? null : GetBool(node, "compass");

        if (TryGetSequence(node, "initial", out var initialSeq) && initialSeq.Children.Count >= 2)
        {
            scene.Initial = new YawPitch(
                ParseDouble(Scalar(initialSeq.Children[0])),
                ParseDouble(Scalar(initialSeq.Children[1]))
            );
        }

        if (TryGetSequence(node, "markers", out var markersSeq))
        {
            foreach (var item in markersSeq.Children)
            {
                if (item is YamlMappingNode markerMap)
                    scene.Markers.Add(ParseMarker(markerMap));
            }
        }

        return scene;
    }

    private static MarkerBase ParseMarker(YamlMappingNode node)
    {
        var type = GetString(node, "type") ?? "info";

        MarkerBase marker = type switch
        {
            "link"  => new LinkMarker
            {
                Url   = GetString(node, "url") ?? "",
                Text  = GetString(node, "text"),
                Embed = GetBool(node, "embed"),
            },
            "attachment" => new AttachmentMarker
            {
                File     = GetString(node, "file") ?? "",
                FileName = GetString(node, "name"),
                Text     = GetString(node, "text"),
                Title    = GetString(node, "title"),
                Caption  = GetString(node, "caption"),
            },
            "scene" => new SceneMarker
            {
                TargetScene = GetString(node, "scene") ?? "",
                Text        = GetString(node, "text")
            },
            _       => new InfoMarker { Text = GetString(node, "text") ?? "" }
        };

        marker.Marker   = GetString(node, "marker");
        marker.Bookmark = GetBool(node, "bookmark");

        if (TryGetSequence(node, "coords", out var coordsSeq) && coordsSeq.Children.Count >= 2)
        {
            marker.Coords = new YawPitch(
                ParseDouble(Scalar(coordsSeq.Children[0])),
                ParseDouble(Scalar(coordsSeq.Children[1]))
            );
        }

        return marker;
    }

    private static YamlMappingNode BuildMarkerNode(MarkerBase m)
    {
        var node = new YamlMappingNode();
        node.Add("type", m.Type);
        if (m.Coords.HasValue)
            node.Add("coords", FlowSeq(NumNode(m.Coords.Value.Yaw), NumNode(m.Coords.Value.Pitch)));
        if (!string.IsNullOrEmpty(m.Marker))
            node.Add("marker", m.Marker);
        if (m.Bookmark)
            node.Add("bookmark", "true");
        switch (m)
        {
            case LinkMarker  lm:
                node.Add("url", lm.Url);
                if (!string.IsNullOrEmpty(lm.Text)) node.Add("text", lm.Text);
                // Written only when set, so files without embedded links are unchanged.
                if (lm.Embed) node.Add("embed", "true");
                break;
            case InfoMarker  im: node.Add("text",  im.Text ?? "");   break;
            case AttachmentMarker am:
                node.Add("file", am.File);
                if (!string.IsNullOrEmpty(am.FileName)) node.Add("name", am.FileName);
                if (!string.IsNullOrEmpty(am.Text))     node.Add("text", am.Text);
                if (!string.IsNullOrEmpty(am.Title))    node.Add("title", am.Title);
                if (!string.IsNullOrEmpty(am.Caption))  node.Add("caption", am.Caption);
                break;
            case SceneMarker sm:
                node.Add("scene", sm.TargetScene);
                if (!string.IsNullOrEmpty(sm.Text)) node.Add("text", sm.Text);
                break;
        }
        return node;
    }

    // ─── YAML helpers ─────────────────────────────────────────────────────────

    private static string Scalar(YamlNode node) =>
        node is YamlScalarNode s ? s.Value ?? "" : "";

    private static string? GetString(YamlMappingNode node, string key)
    {
        var k = new YamlScalarNode(key);
        return node.Children.TryGetValue(k, out var v) && v is YamlScalarNode sv ? sv.Value : null;
    }

    private static bool TryGetMapping(YamlMappingNode node, string key, out YamlMappingNode result)
    {
        result = null!;
        if (node.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlMappingNode m)
        { result = m; return true; }
        return false;
    }

    private static bool TryGetSequence(YamlMappingNode node, string key, out YamlSequenceNode result)
    {
        result = null!;
        if (node.Children.TryGetValue(new YamlScalarNode(key), out var v) && v is YamlSequenceNode s)
        { result = s; return true; }
        return false;
    }

    private static bool TryGetDouble(YamlMappingNode node, string key, out double value)
    {
        value = 0;
        var s = GetString(node, key);
        return s != null && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }

    /// True only for an explicit YAML true ("true"/"yes"/"on", any case); absent = false.
    private static bool GetBool(YamlMappingNode node, string key)
    {
        var s = GetString(node, key)?.Trim();
        return s != null && (s.Equals("true", StringComparison.OrdinalIgnoreCase)
                          || s.Equals("yes",  StringComparison.OrdinalIgnoreCase)
                          || s.Equals("on",   StringComparison.OrdinalIgnoreCase));
    }

    private static double ParseDouble(string s) =>
        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static YamlScalarNode NumNode(double v) =>
        new(v.ToString("G6", CultureInfo.InvariantCulture));

    private static YamlSequenceNode FlowSeq(params YamlNode[] items) =>
        new(items) { Style = YamlDotNet.Core.Events.SequenceStyle.Flow };
}
