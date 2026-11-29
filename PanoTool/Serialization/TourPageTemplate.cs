using System.Net;

namespace Zenkei.Serialization;

/// <summary>
/// The exported tour's <c>index.html</c>: the Pannellum viewer plus a little chrome of
/// our own — a scene list, a window for embedded links, and a readable error when the
/// tour cannot load.
///
/// The page is static and data-driven: everything it shows comes from <c>tour.json</c>
/// (Pannellum's config, plus the <c>zenkei</c> block and <c>zk…</c> keys the exporter
/// adds, which Pannellum ignores).  All text from the project is inserted with
/// <c>textContent</c>, never as HTML.
/// </summary>
internal static class TourPageTemplate
{
    /// <summary>Builds the page.  <paramref name="hotspotCss"/> is the generated marker-badge CSS.</summary>
    public static string Build(string? tourTitle, string hotspotCss)
    {
        var title = string.IsNullOrWhiteSpace(tourTitle) ? "Panoramic Tour" : tourTitle.Trim();
        return Page
            .Replace("{{TITLE}}", WebUtility.HtmlEncode(title))
            .Replace("{{HOTSPOT_CSS}}", hotspotCss.TrimEnd())
            .Replace("\r\n", "\n");
    }

    private const string Page = """
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>{{TITLE}}</title>
  <link rel="stylesheet" href="pannellum.min.css">
  <style>
    html, body { margin: 0; padding: 0; height: 100%; overflow: hidden; background: #111;
      font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; }
    #viewer { width: 100%; height: 100vh; }

    /* ── Marker badges ── */
{{HOTSPOT_CSS}}

    /* ── Scene-link hover preview: a picture of the destination above its label ── */
    .pnlm-tooltip span.zk-preview { padding: 6px; max-width: none; }
    .zk-preview img { display: block; width: 160px; height: 80px; object-fit: cover;
      border-radius: 2px; background: #2a2d36; }
    .zk-preview b { display: block; width: 160px; margin-top: 5px; font-weight: normal;
      font-size: 13px; overflow-wrap: anywhere; }

    /* ── Shared look of our own controls ──
       .zk-surface comes after .zk-btn on purpose: an element with both (the Scenes
       button) must keep the dark surface rather than the button's transparent one. */
    .zk-btn { border: 0; border-radius: 6px; padding: 7px 11px; font: inherit; font-size: 14px;
      color: inherit; background: transparent; cursor: pointer; line-height: 1; }
    .zk-btn:hover, .zk-btn:focus-visible { background: rgba(255, 255, 255, 0.16); outline: none; }
    .zk-surface { background: rgba(20, 22, 28, 0.88); color: #f2f2f2;
      -webkit-backdrop-filter: blur(6px); backdrop-filter: blur(6px); }
    .zk-btn.zk-surface:hover, .zk-btn.zk-surface:focus-visible { background: rgba(52, 56, 68, 0.95); }

    /* ── Scene list ── */
    #zk-toggle { position: absolute; top: 10px; right: 10px; z-index: 20;
      display: flex; align-items: center; gap: 7px; padding: 8px 12px;
      box-shadow: 0 1px 6px rgba(0, 0, 0, 0.4); }
    #zk-toggle svg { width: 16px; height: 16px; fill: currentColor; }
    #zk-panel { position: absolute; top: 0; right: 0; bottom: 0; z-index: 19;
      width: min(300px, 86vw); display: flex; flex-direction: column;
      box-shadow: -2px 0 12px rgba(0, 0, 0, 0.45);
      transform: translateX(105%); transition: transform 0.2s ease; visibility: hidden; }
    #zk-panel.zk-open { transform: none; visibility: visible; }
    #zk-panel header { padding: 14px 16px 12px; padding-right: 110px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.12); }
    #zk-title { margin: 0; font-size: 16px; font-weight: 600; overflow-wrap: anywhere; }
    #zk-author { margin: 3px 0 0; font-size: 12px; opacity: 0.65; }
    #zk-scenes { list-style: none; margin: 0; padding: 8px; overflow-y: auto; flex: 1; }
    #zk-scenes ul { list-style: none; margin: 0 0 6px; padding: 0 0 0 14px; }
    #zk-scenes ul[hidden], .zk-expand[hidden] { display: none; }
    .zk-scene-row { display: flex; align-items: stretch; gap: 2px; margin: 0 0 4px; }
    .zk-scene, .zk-point, .zk-expand { border: 0; border-radius: 6px; background: transparent;
      color: inherit; font: inherit; font-size: 13px; text-align: left; cursor: pointer; }
    .zk-scene { display: flex; align-items: center; gap: 10px; flex: 1; min-width: 0; padding: 6px; }
    .zk-scene:hover, .zk-scene:focus-visible, .zk-point:hover, .zk-point:focus-visible,
    .zk-expand:hover, .zk-expand:focus-visible { background: rgba(255, 255, 255, 0.12); outline: none; }
    .zk-scene[aria-current="true"] { background: rgba(255, 255, 255, 0.2); font-weight: 600; }
    .zk-scene img { width: 80px; height: 40px; flex: none; object-fit: cover;
      border-radius: 4px; background: #2a2d36; }
    .zk-scene span, .zk-point span { overflow-wrap: anywhere; min-width: 0; }
    /* Bookmarks: the chevron opens a scene's list; the scene in view is open by itself. */
    .zk-expand { flex: none; width: 30px; display: flex; align-items: center; justify-content: center; }
    .zk-expand svg { width: 12px; height: 12px; fill: currentColor; transition: transform 0.15s ease; }
    .zk-expand[aria-expanded="true"] svg { transform: rotate(90deg); }
    .zk-point { display: flex; align-items: center; gap: 8px; width: 100%; padding: 5px 6px; margin: 0 0 2px; }
    /* Colour and glyph come from the marker's zk-type-… / zk-icon-… classes, so no
       background colour here: it would override them. */
    .zk-point-badge { flex: none; width: 18px; height: 18px; border-radius: 50%;
      background-repeat: no-repeat; background-position: center; background-size: 11px 11px; }

    /* ── Embedded link window ── */
    #zk-embed { position: absolute; inset: 0; z-index: 30; display: flex;
      align-items: center; justify-content: center; background: rgba(0, 0, 0, 0.55); }
    #zk-embed[hidden], #zk-toggle[hidden], #zk-error[hidden] { display: none; }
    .zk-embed-win { display: flex; flex-direction: column; overflow: hidden;
      width: min(1100px, 94vw); height: min(760px, 88vh);
      border-radius: 8px; box-shadow: 0 8px 40px rgba(0, 0, 0, 0.6); }
    .zk-embed-bar { display: flex; align-items: center; gap: 4px; padding: 6px 6px 6px 14px; }
    #zk-embed-title { flex: 1; min-width: 0; font-size: 14px; font-weight: 600;
      white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .zk-embed-bar .zk-btn { display: inline-flex; padding: 7px 9px; }
    .zk-embed-bar svg { width: 16px; height: 16px; fill: currentColor; }
    #zk-embed-frame { flex: 1; width: 100%; border: 0; background: #fff; }
    #zk-embed-media { flex: 1; min-height: 0; display: flex; align-items: center;
      justify-content: center; background: #0d0e12; }
    #zk-embed-media img, #zk-embed-media video { max-width: 100%; max-height: 100%; }
    #zk-embed-media audio { width: min(520px, 90%); }
    #zk-embed-media p { max-width: 420px; padding: 24px; margin: 0; text-align: center;
      line-height: 1.5; opacity: 0.85; }
    #zk-embed-caption { margin: 0; padding: 10px 16px 12px; font-size: 13px; line-height: 1.5;
      white-space: pre-wrap; max-height: 25%; overflow: auto; }
    #zk-embed-frame[hidden], #zk-embed-media[hidden], #zk-embed-save[hidden],
    #zk-embed-caption[hidden] { display: none; }

    /* ── Load failure ── */
    #zk-error { position: absolute; left: 50%; top: 50%; transform: translate(-50%, -50%);
      z-index: 40; max-width: min(440px, 86vw); padding: 18px 22px; border-radius: 8px;
      font-size: 14px; line-height: 1.5; text-align: center; }
  </style>
</head>
<body>
  <div id="viewer"></div>

  <button id="zk-toggle" class="zk-btn zk-surface" type="button" hidden
          aria-controls="zk-panel" aria-expanded="false">
    <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M1 3h14v2H1zm0 4h14v2H1zm0 4h14v2H1z"/></svg>
    <span>Scenes</span>
  </button>
  <aside id="zk-panel" class="zk-surface" aria-label="Scenes">
    <header>
      <h1 id="zk-title"></h1>
      <p id="zk-author"></p>
    </header>
    <ul id="zk-scenes"></ul>
  </aside>

  <div id="zk-embed" hidden role="dialog" aria-modal="true" aria-labelledby="zk-embed-title">
    <div class="zk-embed-win zk-surface">
      <div class="zk-embed-bar">
        <span id="zk-embed-title"></span>
        <a id="zk-embed-save" class="zk-btn" hidden title="Download" aria-label="Download">
          <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M7.25 1h1.5v7.7l2.7-2.7 1.05 1.05L8 11.55 3.5 7.05 4.55 6l2.7 2.7zM2 13h12v1.5H2z"/></svg>
        </a>
        <a id="zk-embed-pop" class="zk-btn" target="_blank" rel="noopener noreferrer"
           title="Open in a new tab" aria-label="Open in a new tab">
          <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M9 2h5v5h-1.5V4.55L7.55 9.5 6.5 8.45 11.45 3.5H9zM3 4h4v1.5H4.5v6h6V9H12v4H3z"/></svg>
        </a>
        <button id="zk-embed-close" class="zk-btn" type="button" title="Close" aria-label="Close">
          <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3.3 2.25 8 6.95l4.7-4.7 1.05 1.05L9.05 8l4.7 4.7-1.05 1.05L8 9.05l-4.7 4.7-1.05-1.05L6.95 8l-4.7-4.7z"/></svg>
        </button>
      </div>
      <iframe id="zk-embed-frame" title="Preview" referrerpolicy="no-referrer"></iframe>
      <div id="zk-embed-media" hidden></div>
      <p id="zk-embed-caption" hidden></p>
    </div>
  </div>

  <div id="zk-error" class="zk-surface" hidden role="alert"></div>

  <script src="pannellum.min.js"></script>
  <script>
  (function () {
    'use strict';
    var $ = function (id) { return document.getElementById(id); };

    function fail(message) {
      $('zk-error').textContent = message;
      $('zk-error').hidden = false;
    }

    // ── Preview window: embedded links and attachments ──────────────────────
    // item: { url, title, caption, kind, name, pageUrl }.  pageUrl is where "open in a new
    // tab" goes when url is a video site's player rather than the page people know.  kind is 'page' for someone else's web page,
    // or how to show one of the tour's own files: 'image', 'video', 'audio', 'frame'
    // (PDF, text) or 'file' (no preview).  name is set for attachments and becomes
    // the download name.
    function openViewer(item) {
      var frame = $('zk-embed-frame');
      var media = $('zk-embed-media');
      media.textContent = '';

      $('zk-embed-title').textContent = item.title || item.name || item.url;
      $('zk-embed-pop').href = item.pageUrl || item.url;
      var caption = $('zk-embed-caption');
      caption.textContent = item.caption || '';   // textContent: the caption is plain text
      caption.hidden = !item.caption;
      var save = $('zk-embed-save');
      save.hidden = !item.name;
      if (item.name) {
        save.href = item.url;
        save.setAttribute('download', item.name);
      }

      var element = null;
      if (item.kind === 'image') {
        element = document.createElement('img');
        element.alt = item.title || item.name || '';
      } else if (item.kind === 'video' || item.kind === 'audio') {
        element = document.createElement(item.kind);
        element.controls = true;
      } else if (item.kind === 'file') {
        element = document.createElement('p');
        element.textContent = 'This kind of file cannot be previewed here. ' +
          'Use the buttons above to download it or open it in a new tab.';
      }

      if (element) {
        if (item.kind !== 'file') element.src = item.url;
        media.appendChild(element);
        frame.src = 'about:blank';
      } else {
        // Other people's pages are sandboxed.  The tour's own files are not: browsers
        // refuse to show a PDF inside a sandboxed frame.
        if (item.kind === 'page') {
          frame.setAttribute('sandbox', 'allow-scripts allow-same-origin allow-forms allow-popups');
          // Video players: full screen, and a referrer.  YouTube refuses to play a video
          // whose embedding page sends none (error 153), so "no-referrer" is only for
          // the tour's own files.
          frame.setAttribute('allow', 'autoplay; fullscreen; picture-in-picture; encrypted-media');
          frame.setAttribute('allowfullscreen', '');
          frame.setAttribute('referrerpolicy', 'strict-origin-when-cross-origin');
        } else {
          frame.removeAttribute('sandbox');
          frame.removeAttribute('allow');
          frame.removeAttribute('allowfullscreen');
          frame.setAttribute('referrerpolicy', 'no-referrer');
        }
        frame.src = item.url;
      }
      frame.hidden = !!element;
      media.hidden = !element;

      $('zk-embed').hidden = false;
      $('zk-embed-close').focus();
    }
    function closeEmbed() {
      $('zk-embed').hidden = true;
      $('zk-embed-frame').src = 'about:blank';   // stop whatever the page was doing
      $('zk-embed-media').textContent = '';      // …and any playing video or audio
    }
    $('zk-embed-close').addEventListener('click', closeEmbed);
    $('zk-embed').addEventListener('click', function (e) {
      if (e.target === $('zk-embed')) closeEmbed();   // click on the dimmed backdrop
    });

    // ── Scene list ──────────────────────────────────────────────────────────
    function setPanelOpen(open) {
      $('zk-panel').classList.toggle('zk-open', open);
      $('zk-toggle').setAttribute('aria-expanded', open ? 'true' : 'false');
    }
    $('zk-toggle').addEventListener('click', function () {
      setPanelOpen(!$('zk-panel').classList.contains('zk-open'));
    });

    function buildSceneList(config, viewer, meta) {
      var ids = Object.keys(config.scenes || {});
      var anyBookmarks = ids.some(function (id) { return (config.scenes[id].zkBookmarks || []).length > 0; });
      if (ids.length < 2 && !anyBookmarks) return;   // nowhere to jump to

      $('zk-title').textContent = meta.title || document.title;
      $('zk-author').textContent = meta.author ? 'by ' + meta.author : '';
      $('zk-author').hidden = !meta.author;

      function closeOnSmallScreens() {
        if (window.matchMedia('(max-width: 700px)').matches) setPanelOpen(false);
      }

      // A bookmark: turn to it if its scene is showing, otherwise go there looking at it.
      function goToPoint(sceneId, point) {
        if (viewer.getScene() === sceneId) viewer.lookAt(point.pitch, point.yaw, undefined, 800);
        else viewer.loadScene(sceneId, point.pitch, point.yaw);
        closeOnSmallScreens();
      }

      var current = null;
      var rows = {};        // scene id -> { scene button, expander, bookmark list }
      var userChoice = {};  // scene id -> true/false once the visitor used its chevron

      // A scene's bookmarks show when the visitor opened them, or — untouched — while
      // that scene is the one in view.
      function refresh() {
        Object.keys(rows).forEach(function (id) {
          var row = rows[id];
          if (id === current) row.scene.setAttribute('aria-current', 'true');
          else row.scene.removeAttribute('aria-current');
          if (!row.points) return;
          var open = userChoice.hasOwnProperty(id) ? userChoice[id] : id === current;
          row.points.hidden = !open;
          row.expander.setAttribute('aria-expanded', open ? 'true' : 'false');
        });
      }

      ids.forEach(function (id) {
        var scene = config.scenes[id];
        var title = scene.title || id;
        var item = document.createElement('li');
        var line = document.createElement('div');
        line.className = 'zk-scene-row';

        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'zk-scene';
        if (scene.zkThumb) {
          var img = document.createElement('img');
          img.src = scene.zkThumb;
          img.alt = '';
          img.loading = 'lazy';
          button.appendChild(img);
        }
        var label = document.createElement('span');
        label.textContent = title;
        button.appendChild(label);
        button.addEventListener('click', function () {
          viewer.loadScene(id);
          closeOnSmallScreens();
        });
        line.appendChild(button);
        item.appendChild(line);

        var row = { scene: button, expander: null, points: null };
        var bookmarks = scene.zkBookmarks || [];
        if (bookmarks.length > 0) {
          var expander = document.createElement('button');
          expander.type = 'button';
          expander.className = 'zk-expand';
          expander.setAttribute('aria-label', 'Bookmarks in ' + title);
          expander.title = 'Bookmarks';
          expander.innerHTML = '<svg viewBox="0 0 12 12" aria-hidden="true"><path d="M4 1.5 8.5 6 4 10.5 2.9 9.4 6.3 6 2.9 2.6z"/></svg>';
          expander.addEventListener('click', function () {
            userChoice[id] = row.points.hidden;   // show if hidden, hide if shown
            refresh();
          });
          line.appendChild(expander);

          var list = document.createElement('ul');
          bookmarks.forEach(function (point) {
            var entry = document.createElement('button');
            entry.type = 'button';
            entry.className = 'zk-point';
            var badge = document.createElement('i');
            badge.className = 'zk-point-badge ' + (point.badge || '');
            entry.appendChild(badge);
            var text = document.createElement('span');
            text.textContent = point.label;
            entry.appendChild(text);
            entry.addEventListener('click', function () { goToPoint(id, point); });
            var pointItem = document.createElement('li');
            pointItem.appendChild(entry);
            list.appendChild(pointItem);
          });
          item.appendChild(list);
          row.expander = expander;
          row.points = list;
        }

        $('zk-scenes').appendChild(item);
        rows[id] = row;
      });

      viewer.on('scenechange', function (id) { current = id; refresh(); });
      current = viewer.getScene() || (config.default || {}).firstScene;
      refresh();

      $('zk-toggle').hidden = false;
    }

    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') return;
      if (!$('zk-embed').hidden) closeEmbed();
      else setPanelOpen(false);
    });

    // ── Scene-link previews ─────────────────────────────────────────────────
    // A replacement for the viewer's text tooltip: the destination's thumbnail with
    // its name underneath.  Sizes are fixed in CSS so it can be positioned before the
    // image has loaded.
    function previewTooltip(hotSpot, args) {
      hotSpot.classList.add('pnlm-tooltip');
      var bubble = document.createElement('span');
      bubble.className = 'zk-preview';
      var img = document.createElement('img');
      img.src = args.image;
      img.alt = '';
      bubble.appendChild(img);
      if (args.label) {
        var label = document.createElement('b');
        label.textContent = args.label;
        bubble.appendChild(label);
      }
      hotSpot.appendChild(bubble);
      bubble.style.marginLeft = -(bubble.scrollWidth - hotSpot.offsetWidth) / 2 + 'px';
      bubble.style.marginTop = -bubble.scrollHeight - 12 + 'px';
    }

    // ── Start ───────────────────────────────────────────────────────────────
    function start(config) {
      var meta = config.zenkei || {};

      // tour.json cannot hold functions, so embedded links, attachments and scene-link
      // previews get their handlers here.
      Object.keys(config.scenes || {}).forEach(function (id) {
        (config.scenes[id].hotSpots || []).forEach(function (spot) {
          if (spot.zkPreview) {
            var target = (config.scenes || {})[spot.sceneId] || {};
            spot.createTooltipFunc = previewTooltip;
            spot.createTooltipArgs = { image: spot.zkPreview, label: spot.text || target.title || '' };
          }
          if (spot.zkEmbed) {
            spot.clickHandlerFunc = function () {
              openViewer({ url: spot.zkEmbed, title: spot.text, kind: 'page', pageUrl: spot.zkEmbedPage });
            };
          } else if (spot.zkAttachment) {
            var file = spot.zkAttachment;
            spot.clickHandlerFunc = function () {
              openViewer({ url: file.url, title: file.title || spot.text, caption: file.caption,
                          kind: file.kind, name: file.name });
            };
          }
        });
      });

      var viewer = pannellum.viewer('viewer', config);
      if (meta.sceneList) buildSceneList(config, viewer, meta);
    }

    fetch('tour.json')
      .then(function (response) {
        if (!response.ok) throw new Error('HTTP ' + response.status);
        return response.json();
      })
      .then(start)
      .catch(function (error) {
        fail(location.protocol === 'file:'
          ? 'This tour has to be opened through a web server: browsers do not let a page ' +
            'load its images from the local disk. Upload the folder to a web host, or ' +
            'serve it locally, and open it from there.'
          : 'The tour could not be loaded (' + error.message + ').');
      });
  })();
  </script>
</body>
</html>

""";
}
