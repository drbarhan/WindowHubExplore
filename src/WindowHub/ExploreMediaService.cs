// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowHub;

// Images are discovered inside the app, never by opening a browser.
// Only Wikipedia article thumbnails with verified Wikimedia Commons file metadata
// and supported free licenses are eligible. No untrusted generated image URLs.
internal sealed record ExploreMedia(
    string Title, string Description, string Author, string License,
    string Source, string ImageUrl, string SourceUrl = "", string LicenseUrl = "",
    string Credit = "", string Attribution = "", string Notices = "", string FileSha1 = "",
    string WorkTitle = "");

internal static class ExploreMediaService
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    })
    {
        Timeout = TimeSpan.FromSeconds(9)
    };
    private static readonly SemaphoreSlim LookupGate = new(1, 1);
    private static readonly Dictionary<string, IReadOnlyList<ExploreMedia>> Memory = new(StringComparer.OrdinalIgnoreCase);

    static ExploreMediaService()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "WindowHubExplore/0.1.16 (https://github.com/drbarhan/WindowHub)");
        Client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    internal static bool IsAllowedImageUri(string? raw)
    {
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
            uri.IsDefaultPort &&
            uri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase) &&
            uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
            uri.AbsolutePath.StartsWith("/wikipedia/commons/", StringComparison.Ordinal);
    }

    internal static string? ExtractSearchTopic(string response)
    {
        var match = Regex.Match(response,
            @"⟦görsel:([^⟦⟧\r\n]{3,90})⟧", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var term = match.Groups[1].Value.Trim();
        return term.Contains("http", StringComparison.OrdinalIgnoreCase) ? null : term;
    }

    internal static string StripImageDirectives(string text) =>
        Regex.Replace(text, @"⟦görsel:[^⟦⟧\r\n]{0,120}⟧", "", RegexOptions.IgnoreCase).Trim();

    // Only explicit, matching, unported CC versions; ambiguous PD labels and
    // jurisdiction-specific, restricted or missing terms are not guessed.
    internal static bool IsFreeLicense(string license) =>
        Regex.IsMatch(license ?? "", @"\ACC BY(?:-SA)? (?:2\.0|2\.5|3\.0|4\.0)\z",
            RegexOptions.CultureInvariant) ||
        license is "CC0" or "CC0 1.0" or "CC0 1.0 Universal";

    internal static string? VerifiedLicenseUrl(string? name, string? url)
    {
        if (name is null || !IsFreeLicense(name) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var u) ||
            (u.Scheme != "https" && u.Scheme != "http") || !u.IsDefaultPort ||
            u.Host != "creativecommons.org" || u.UserInfo.Length != 0 ||
            u.Query.Length != 0 || u.Fragment.Length != 0) return null;
        var path = name.StartsWith("CC0", StringComparison.Ordinal)
            ? "/publicdomain/zero/1.0/"
            : "/licenses/" + (name.StartsWith("CC BY-SA ", StringComparison.Ordinal) ? "by-sa/" : "by/") +
              name.Split(' ')[^1] + "/";
        if (u.AbsolutePath.TrimEnd('/') + "/" != path) return null;
        return "https://creativecommons.org" + path;
    }

    private static string FileKey(string name) =>
        name.Replace('_', ' ').Trim().Normalize();

    private static bool IsMatchingFile(string file, string sourceUrl, string imageUrl)
    {
        if (string.IsNullOrWhiteSpace(file) || !IsAllowedImageUri(imageUrl) ||
            !Uri.TryCreate(sourceUrl, UriKind.Absolute, out var source) ||
            source.Scheme != "https" || source.Host != "commons.wikimedia.org" ||
            !source.IsDefaultPort || source.UserInfo.Length != 0 ||
            source.Query.Length != 0 || source.Fragment.Length != 0) return false;
        const string prefix = "/wiki/File:";
        var sourcePath = Uri.UnescapeDataString(source.AbsolutePath);
        if (!sourcePath.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var parts = new Uri(imageUrl).AbsolutePath.Trim('/').Split('/');
        string? filename = null;
        if (parts.Length == 7 && parts[2] == "thumb") filename = parts[5];
        else if (parts.Length == 5 && parts[2] != "thumb") filename = parts[4];
        return filename is not null &&
            FileKey(file) == FileKey(sourcePath[prefix.Length..]) &&
            FileKey(file) == FileKey(Uri.UnescapeDataString(filename));
    }

    internal static bool IsVerifiedMedia(ExploreMedia? media)
    {
        if (media is null) return false;
        try
        {
            return !string.IsNullOrWhiteSpace(media.Title) && media.Title.Length <= 250 &&
                !string.IsNullOrWhiteSpace(media.Author) && media.Author.Length <= 8000 &&
                !string.IsNullOrWhiteSpace(media.WorkTitle) && media.WorkTitle.Length <= 8000 &&
                media.Description is { Length: > 0 and <= 500 } &&
                media.Credit is { Length: <= 8000 } &&
                media.Attribution is { Length: <= 8000 } &&
                media.Notices is { Length: <= 24000 } &&
                media.Source == "Wikimedia Commons" &&
                media.SourceUrl is { Length: <= 2048 } &&
                media.ImageUrl is { Length: <= 2048 } &&
                IsMatchingFile(media.Description, media.SourceUrl, media.ImageUrl) &&
                media.FileSha1 is { Length: > 0 and <= 40 } &&
                Regex.IsMatch(media.FileSha1, @"\A[0-9a-z]+\z", RegexOptions.CultureInvariant) &&
                VerifiedLicenseUrl(media.License, media.LicenseUrl) is string verified &&
                verified == media.LicenseUrl;
        }
        catch (Exception) { return false; }
    }

    internal static bool TryReadMedia(string json, out ExploreMedia media)
    {
        media = null!;
        try
        {
            if (json.Length > 120000) return false;
            var parsed = JsonSerializer.Deserialize<ExploreMedia>(json);
            if (!IsVerifiedMedia(parsed)) return false;
            media = parsed!;
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static async Task<IReadOnlyList<ExploreMedia>> SearchAsync(
        string term, int count = 1, CancellationToken ct = default)
    {
        term = term.Trim();
        if (term.Length is < 3 or > 90 || term.Contains("http", StringComparison.OrdinalIgnoreCase))
            return Array.Empty<ExploreMedia>();
        count = Math.Clamp(count, 1, 3);
        await LookupGate.WaitAsync(ct);
        try
        {
            if (Memory.TryGetValue(term, out var cached))
                return cached.Take(count).ToArray();

            var endpoint = "https://en.wikipedia.org/w/api.php?action=query&generator=search" +
                "&gsrnamespace=0&gsrlimit=6&gsrsearch=" + Uri.EscapeDataString(term) +
                "&prop=pageimages&piprop=name%7Cthumbnail&pilicense=free&pithumbsize=720" +
                "&format=json&formatversion=2";
            using var result = await QueryJsonAsync(endpoint, ct);
            var images = new List<ExploreMedia>();
            if (result is not null &&
                result.RootElement.TryGetProperty("query", out var query) &&
                query.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pages.EnumerateArray())
                {
                    if (images.Count >= 3) break;
                    var file = GetText(page, "pageimage");
                    var pageTitle = GetText(page, "title");
                    if (file.Length == 0 || pageTitle.Length == 0 ||
                        !page.TryGetProperty("thumbnail", out var thumb)) continue;
                    var imageUrl = GetText(thumb, "source");
                    if (!IsAllowedImageUri(imageUrl)) continue;
                    var verified = await CommonsMediaAsync(pageTitle, file, imageUrl, ct);
                    if (verified is null) continue;
                    if (images.Any(m => m.ImageUrl == verified.ImageUrl)) continue;
                    images.Add(verified);
                }
            }

            if (Memory.Count > 24) Memory.Clear();
            Memory[term] = images;
            return images.Take(count).ToArray();
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return Array.Empty<ExploreMedia>(); // No fake or unverified fallback.
        }
        finally { LookupGate.Release(); }
    }

    // A saved card is only a candidate. Recheck the same file and content
    // hash before display. Old cards without full provenance are hidden, not
    // deleted; changed, removed, restricted or unavailable files fail closed.
    internal static async Task<ExploreMedia?> RevalidateAsync(ExploreMedia media)
    {
        if (!IsVerifiedMedia(media)) return null;
        await LookupGate.WaitAsync();
        try
        {
            var current = await CommonsMediaAsync(media.Title, media.Description, media.ImageUrl,
                CancellationToken.None);
            return current is not null && current.FileSha1 == media.FileSha1 ? current : null;
        }
        catch (Exception) { return null; }
        finally { LookupGate.Release(); }
    }

    private static async Task<ExploreMedia?> CommonsMediaAsync(
        string title, string imageName, string requestedUrl, CancellationToken ct)
    {
        var name = imageName.StartsWith("File:", StringComparison.OrdinalIgnoreCase)
            ? imageName : "File:" + imageName;
        var endpoint = "https://commons.wikimedia.org/w/api.php?action=query&titles=" +
            Uri.EscapeDataString(name) +
            "&prop=imageinfo&iiprop=url%7Csha1%7Cextmetadata&iiurlwidth=720" +
            "&iiextmetadatalanguage=en&format=json&formatversion=2";
        using var doc = await QueryJsonAsync(endpoint, ct);
        if (doc is null || !doc.RootElement.TryGetProperty("query", out var query) ||
            !query.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var page in pages.EnumerateArray())
        {
            var fileTitle = GetText(page, "title");
            if (!fileTitle.StartsWith("File:", StringComparison.Ordinal) ||
                FileKey(fileTitle) != FileKey(name) ||
                !page.TryGetProperty("imageinfo", out var info) ||
                info.ValueKind != JsonValueKind.Array || info.GetArrayLength() == 0) continue;
            var media = ReadCommonsMetadata(title, fileTitle[5..], requestedUrl, info[0]);
            if (media is not null) return media;
        }
        return null;
    }

    // Public to the smoke test via the linked source file. Do not fetch
    // arbitrary URLs from metadata; only the Commons-provided matching file.
    internal static ExploreMedia? ReadCommonsMetadata(
        string title, string filename, string requestedUrl, JsonElement item)
    {
        try
        {
            var original = GetText(item, "url");
            var thumb = GetText(item, "thumburl");
            var sourceUrl = GetText(item, "descriptionurl");
            if (!IsMatchingFile(filename, sourceUrl, original) ||
                !IsMatchingFile(filename, sourceUrl, requestedUrl) ||
                (requestedUrl != original && requestedUrl != thumb) ||
                !item.TryGetProperty("extmetadata", out var metadata) ||
                metadata.ValueKind != JsonValueKind.Object) return null;
            // Do not guess missing licenses or additional reuse restrictions.
            if (metadata.TryGetProperty("Restrictions", out var restrictions) &&
                (!restrictions.TryGetProperty("value", out var rv) ||
                 (rv.ValueKind == JsonValueKind.Array ? rv.GetArrayLength() != 0 :
                  rv.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(rv.GetString()))))
                return null;
            var nonFree = Metadata(metadata, "NonFree");
            if (nonFree.Length != 0 && !nonFree.Equals("false", StringComparison.OrdinalIgnoreCase))
                return null;
            var license = Metadata(metadata, "LicenseShortName");
            var licenseUrl = VerifiedLicenseUrl(license, Metadata(metadata, "LicenseUrl"));
            if (licenseUrl is null) return null;
            var author = PlainMetadata(Metadata(metadata, "Artist"));
            var credit = PlainMetadata(Metadata(metadata, "Credit"));
            var attribution = PlainMetadata(Metadata(metadata, "Attribution"));
            var workTitle = PlainMetadata(Metadata(metadata, "ObjectName"));
            var required = Metadata(metadata, "AttributionRequired");
            if (string.IsNullOrWhiteSpace(author) ||
                (!license.StartsWith("CC0", StringComparison.Ordinal) &&
                 !required.Equals("true", StringComparison.OrdinalIgnoreCase))) return null;
            if (string.IsNullOrWhiteSpace(workTitle)) workTitle = filename;
            var notices = string.Join("\n", new[] {
                "Copyright", "CopyrightNotice", "Permission", "UsageTerms", "ImageDescription"
            }.Select(k => (Key: k, Value: PlainMetadata(Metadata(metadata, k))))
             .Where(x => x.Value.Length > 0).Select(x => x.Key + ": " + x.Value));
            var media = new ExploreMedia(title, filename, author, license,
                "Wikimedia Commons", requestedUrl, sourceUrl, licenseUrl, credit, attribution,
                notices, GetText(item, "sha1"), workTitle);
            return IsVerifiedMedia(media) ? media : null;
        }
        catch (Exception) { return null; }
    }

    private static string Metadata(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var field)) return "";
        if (field.ValueKind != JsonValueKind.Object ||
            !field.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String)
            throw new FormatException("Unexpected Commons metadata: " + key);
        return value.GetString() ?? "";
    }

    // Non-executing text only; retain link destinations as literal text.
    // Reject oversized/complex markup rather than silently truncating credit.
    internal static string PlainMetadata(string raw)
    {
        if (raw.Length > 32000) throw new FormatException("Oversized metadata");
        var withLinks = Regex.Replace(raw, @"<a\b([^>]*)>(.*?)</a\s*>", match =>
        {
            var href = Regex.Match(match.Groups[1].Value, @"\bhref\s*=\s*(?:""([^""]*)""|'([^']*)')",
                RegexOptions.IgnoreCase);
            if (!href.Success) throw new FormatException("Missing attribution link");
            var target = WebUtility.HtmlDecode(href.Groups[1].Success ? href.Groups[1].Value : href.Groups[2].Value);
            if (!Uri.TryCreate(new Uri("https://commons.wikimedia.org/"), target, out var link) ||
                (link.Scheme != "https" && link.Scheme != "http") || link.UserInfo.Length != 0)
                throw new FormatException("Invalid attribution link");
            return match.Groups[2].Value + " (" + link.AbsoluteUri + ")";
        }, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var plain = Regex.Replace(withLinks, @"</?(?:span|div|p|br|b|strong|i|em|small|sup|sub|ul|ol|li)(?:\s[^>]*)?\s*/?>",
            " ", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(plain, @"<[^>]+>")) throw new FormatException("Unsupported attribution markup");
        return Regex.Replace(WebUtility.HtmlDecode(plain), @"\s+", " ").Trim();
    }

    private static string GetText(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? "" : "";

    private static async Task<JsonDocument?> QueryJsonAsync(string url, CancellationToken ct)
    {
        // Exactly two fixed Wikimedia API origins; redirects are not followed.
        var uri = new Uri(url);
        if (uri.Scheme != Uri.UriSchemeHttps ||
            (uri.Host != "en.wikipedia.org" && uri.Host != "commons.wikimedia.org"))
            return null;
        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode ||
            response.Content.Headers.ContentLength > 800_000) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var memory = new System.IO.MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + read > 800_000) return null;
            memory.Write(buffer, 0, read);
        }
        memory.Position = 0;
        return await JsonDocument.ParseAsync(memory, cancellationToken: ct);
    }
}
