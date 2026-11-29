using System.Web;

namespace Zenkei.Serialization;

/// <summary>
/// Recognises links to the common video sites and turns them into the address of the
/// site's embeddable player.
///
/// <para>
/// A watch-page address (<c>youtube.com/watch?v=…</c>) refuses to load inside a frame:
/// the site sends <c>X-Frame-Options: DENY</c> for it.  Each site has a separate player
/// address meant for embedding, so the exporter swaps one for the other when a link is
/// set to open embedded.  Anything not recognised is returned as null and used as is.
/// </para>
///
/// <para>
/// Sites needing extra setup that a static tour cannot provide are left out on
/// purpose: Twitch demands a <c>parent=</c> naming the host page's domain, which is not
/// known until the tour is uploaded.
/// </para>
/// </summary>
public static class EmbedUrls
{
    /// <summary>
    /// The player address for <paramref name="url"/>, or null when it is not a
    /// recognised video link (or has no usable video id).
    /// </summary>
    public static string? ToPlayerUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        // Accept "youtu.be/abc" typed without a scheme, as people paste them.
        var text = url.Trim();
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

        var host     = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query    = HttpUtility.ParseQueryString(uri.Query);

        return host switch
        {
            "youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtube-nocookie.com"
                => YouTube(segments, query, uri.Fragment),
            "youtu.be"
                => segments.Length >= 1 ? YouTubePlayer(segments[0], query, uri.Fragment) : null,
            "vimeo.com"        => Vimeo(segments, query),
            "player.vimeo.com" => segments.Length >= 2 && segments[0] == "video"
                                      ? VimeoPlayer(segments[1], query["h"]) : null,
            "dailymotion.com"  => segments.Length >= 2 && segments[0] == "video"
                                      ? DailymotionPlayer(segments[1]) : null,
            "dai.ly"           => segments.Length >= 1 ? DailymotionPlayer(segments[0]) : null,
            "loom.com"         => segments.Length >= 2 && segments[0] is ("share" or "embed")
                                      ? LoomPlayer(segments[1]) : null,
            _                  => null,
        };
    }

    // ── YouTube ───────────────────────────────────────────────────────────────

    private static string? YouTube(string[] segments, System.Collections.Specialized.NameValueCollection query, string fragment)
    {
        if (segments.Length == 0) return null;
        return segments[0] switch
        {
            "watch"                       => YouTubePlayer(query["v"], query, fragment),
            "shorts" or "live" or "embed" or "v"
                                          => segments.Length >= 2 ? YouTubePlayer(segments[1], query, fragment) : null,
            _                             => null,
        };
    }

    // youtube-nocookie.com is YouTube's own "privacy-enhanced" player host: the same
    // video without setting tracking cookies until the visitor presses play.
    private static string? YouTubePlayer(string? id, System.Collections.Specialized.NameValueCollection query, string fragment)
    {
        if (!IsId(id, 6, 20)) return null;
        var player = $"https://www.youtube-nocookie.com/embed/{id}";

        // Keep the start time: ?t=1m30s, ?start=90 or #t=90.
        var start = ParseSeconds(query["start"] ?? query["t"] ?? FragmentTime(fragment));
        return start > 0 ? $"{player}?start={start}" : player;
    }

    private static string? FragmentTime(string fragment) =>
        fragment.StartsWith("#t=", StringComparison.Ordinal) ? fragment[3..] : null;

    /// <summary>"90", "90s", "1m30s" or "1h2m3s" as seconds; 0 when it is none of those.</summary>
    internal static int ParseSeconds(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (int.TryParse(text, out var plain)) return Math.Max(plain, 0);

        var total = 0;
        var number = 0;
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsAsciiDigit(c)) { number = number * 10 + (c - '0'); continue; }
            total += c switch { 'h' => number * 3600, 'm' => number * 60, 's' => number, _ => 0 };
            if (c is not ('h' or 'm' or 's')) return 0;
            number = 0;
        }
        return total;
    }

    // ── Vimeo ─────────────────────────────────────────────────────────────────

    // vimeo.com/123456789 or, for an unlisted video, vimeo.com/123456789/abcdef1234 —
    // the second part is a privacy hash the player needs as ?h=.  Channel and group
    // pages (vimeo.com/channels/x/123) carry the id last.
    private static string? Vimeo(string[] segments, System.Collections.Specialized.NameValueCollection query)
    {
        if (segments.Length == 0) return null;
        var idIndex = Array.FindIndex(segments, s => s.All(char.IsAsciiDigit));
        if (idIndex < 0) return null;
        var hash = idIndex + 1 < segments.Length ? segments[idIndex + 1] : query["h"];
        return VimeoPlayer(segments[idIndex], hash);
    }

    private static string? VimeoPlayer(string id, string? hash)
    {
        if (!IsId(id, 1, 15) || !id.All(char.IsAsciiDigit)) return null;
        var player = $"https://player.vimeo.com/video/{id}";
        return IsId(hash, 4, 40) ? $"{player}?h={hash}" : player;
    }

    // ── Others ────────────────────────────────────────────────────────────────

    private static string? DailymotionPlayer(string id)
    {
        // Page addresses read "video/x8abc12_some-title"; the id is the part before "_".
        id = id.Split('_')[0];
        return IsId(id, 4, 20) ? $"https://www.dailymotion.com/embed/video/{id}" : null;
    }

    private static string? LoomPlayer(string id) =>
        IsId(id, 8, 64) ? $"https://www.loom.com/embed/{id}" : null;

    /// <summary>
    /// Letters, digits, '-' and '_' only.  The id goes into a URL path without escaping,
    /// so nothing that could change the address (a slash, '?', a quote) may pass.
    /// </summary>
    private static bool IsId(string? id, int min, int max) =>
        id != null && id.Length >= min && id.Length <= max
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
