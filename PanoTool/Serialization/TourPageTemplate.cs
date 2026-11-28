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
    #zk-scenes button { display: flex; align-items: center; gap: 10px; width: 100%;
      padding: 6px; margin: 0 0 4px; border: 0; border-radius: 6px; background: transparent;
      color: inherit; font: inherit; font-size: 13px; text-align: left; cursor: pointer; }
    #zk-scenes button:hover, #zk-scenes button:focus-visible {
      background: rgba(255, 255, 255, 0.12); outline: none; }
    #zk-scenes button[aria-current="true"] { background: rgba(255, 255, 255, 0.2); font-weight: 600; }
    #zk-scenes img { width: 80px; height: 40px; flex: none; object-fit: cover;
      border-radius: 4px; background: #2a2d36; }
    #zk-scenes span { overflow-wrap: anywhere; }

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
    #zk-embed-pop { text-decoration: none; }
    #zk-embed-frame { flex: 1; width: 100%; border: 0; background: #fff; }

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
        <a id="zk-embed-pop" class="zk-btn" target="_blank" rel="noopener noreferrer"
           title="Open in a new tab" aria-label="Open in a new tab">&#8599;</a>
        <button id="zk-embed-close" class="zk-btn" type="button"
                title="Close" aria-label="Close">&#10005;</button>
      </div>
      <iframe id="zk-embed-frame" title="Linked page" referrerpolicy="no-referrer"
              sandbox="allow-scripts allow-same-origin allow-forms allow-popups"></iframe>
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

    // ── Embedded links ──────────────────────────────────────────────────────
    function openEmbed(url, title) {
      $('zk-embed-title').textContent = title || url;
      $('zk-embed-pop').href = url;
      $('zk-embed-frame').src = url;
      $('zk-embed').hidden = false;
      $('zk-embed-close').focus();
    }
    function closeEmbed() {
      $('zk-embed').hidden = true;
      $('zk-embed-frame').src = 'about:blank';   // stop whatever the page was doing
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
      if (ids.length < 2) return;   // nowhere to jump to

      $('zk-title').textContent = meta.title || document.title;
      $('zk-author').textContent = meta.author ? 'by ' + meta.author : '';
      $('zk-author').hidden = !meta.author;

      var buttons = {};
      ids.forEach(function (id) {
        var scene = config.scenes[id];
        var button = document.createElement('button');
        button.type = 'button';
        if (scene.zkThumb) {
          var img = document.createElement('img');
          img.src = scene.zkThumb;
          img.alt = '';
          img.loading = 'lazy';
          button.appendChild(img);
        }
        var label = document.createElement('span');
        label.textContent = scene.title || id;
        button.appendChild(label);
        button.addEventListener('click', function () {
          viewer.loadScene(id);
          if (window.matchMedia('(max-width: 700px)').matches) setPanelOpen(false);
        });
        var item = document.createElement('li');
        item.appendChild(button);
        $('zk-scenes').appendChild(item);
        buttons[id] = button;
      });

      function markCurrent(id) {
        Object.keys(buttons).forEach(function (key) {
          if (key === id) buttons[key].setAttribute('aria-current', 'true');
          else buttons[key].removeAttribute('aria-current');
        });
      }
      viewer.on('scenechange', markCurrent);
      markCurrent(viewer.getScene() || (config.default || {}).firstScene);

      $('zk-toggle').hidden = false;
    }

    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') return;
      if (!$('zk-embed').hidden) closeEmbed();
      else setPanelOpen(false);
    });

    // ── Start ───────────────────────────────────────────────────────────────
    function start(config) {
      var meta = config.zenkei || {};

      // tour.json cannot hold functions, so links marked for embedding get their
      // click handler here.
      Object.keys(config.scenes || {}).forEach(function (id) {
        (config.scenes[id].hotSpots || []).forEach(function (spot) {
          if (!spot.zkEmbed) return;
          spot.clickHandlerFunc = function () { openEmbed(spot.zkEmbed, spot.text); };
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
