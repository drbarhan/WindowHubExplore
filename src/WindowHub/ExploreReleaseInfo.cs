// SPDX-License-Identifier: MPL-2.0
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowHub;

// Public distribution metadata only. Never use account credentials, chat data,
// local identifiers, or a URL supplied by the release response. No auto-download.
internal static class ExploreReleaseInfo
{
    internal static readonly Uri ReleasesPage = new("https://github.com/drbarhan/WindowHubExplore/releases/latest");
    private static readonly Uri LatestEndpoint = new("https://api.github.com/repos/drbarhan/WindowHubExplore/releases/latest");
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 256 * 1024
    };

    internal enum CheckStatus { Valid, NoAccessibleRelease, Failed }
    internal sealed record CheckResult(CheckStatus Status, Version? Latest);
    internal static async Task<CheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestEndpoint);
            request.Headers.UserAgent.ParseAdd("WindowHubExplore");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new(CheckStatus.NoAccessibleRelease, null);
            if (!response.IsSuccessStatusCode) return new(CheckStatus.Failed, null);
            var latest = ParseLatest(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return latest is null ? new(CheckStatus.Failed, null) : new(CheckStatus.Valid, latest);
        }
        catch (Exception) { return new(CheckStatus.Failed, null); }
    }

    internal static bool IsDue(DateTimeOffset now, DateTimeOffset? lastSuccess, DateTimeOffset? lastAttempt)
    {
        if (lastSuccess is { } success && success <= now && now - success < TimeSpan.FromHours(48)) return false;
        // Automatic network requests are limited to one every 48 hours, including failed attempts.
        return lastAttempt is not { } attempt || attempt > now || now - attempt >= TimeSpan.FromHours(48);
    }

    internal static Version? ParseLatest(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;
            var raw = tag.GetString();
            if (raw is null || raw.Length > 40) return null;
            if (raw.StartsWith("v", StringComparison.Ordinal)) raw = raw[1..];
            if (!Version.TryParse(raw, out var version) || version.Build < 0 ||
                version.Revision >= 0 || raw != version.ToString(3)) return null;
            // Do not advertise a release without a completed distributable EXE
            // or the explicitly named single-EXE ZIP.
            var zip = "WindowHub-Explore-v" + version.ToString(3) + "-win-x64-single-exe.zip";
            var assetPrefix = "WindowHubExplore-v" + version.ToString(3) + "-x64";
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object ||
                    !asset.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                    !asset.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String ||
                    state.GetString() != "uploaded" ||
                    !asset.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
                    !size.TryGetInt64(out var length) || length <= 0) continue;
                if (string.Equals(name.GetString(), "WindowHubExplore.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name.GetString(), zip, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name.GetString(), assetPrefix + ".zip", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name.GetString(), assetPrefix + ".exe", StringComparison.OrdinalIgnoreCase))
                    return version;
            }
        }
        catch (JsonException) { }
        return null;
    }

    internal static bool IsNewer(Version latest, Version installed)
    {
        // Assembly version usually has a fourth (revision) component; public
        // releases compare the same three version components.
        return new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build))
            > new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
    }
}
