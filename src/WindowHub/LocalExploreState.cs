// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Text.Json;

namespace WindowHub;

// Minimal pre-acceptance read: no account, research, diagnostics or network.
internal static class LocalExploreState
{
    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowHubExplore");
    private const string AcceptanceMarker = "accepted-v1";
    internal static bool IsAccepted() => IsAcceptedAt(DirectoryPath);
    internal static bool IsAcceptedAt(string directory)
    {
        try { return File.ReadAllText(Path.Combine(directory, "first-use.accepted")) == AcceptanceMarker; }
        catch { return false; }
    }
    internal static bool TryAccept() => TryAcceptAt(DirectoryPath);
    internal static bool TryAcceptAt(string directory)
    {
        try { WriteAtomic(directory, "first-use.accepted", AcceptanceMarker); return IsAcceptedAt(directory); }
        catch { return false; }
    }
    // Only a local pseudonymous account key and a constant marker; no credentials or telemetry.
    internal static string PlanNoticeKey(string subject) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(subject)));
    private static string PlanNoticeFile(string key)
    {
        if (key.Length != 64 || !System.Linq.Enumerable.All(key, Uri.IsHexDigit))
            throw new ArgumentException("Invalid local plan notice key.", nameof(key));
        return "plan-notice-" + key + ".seen";
    }
    internal static bool IsPlanNoticeSeen(string key) => IsPlanNoticeSeenAt(DirectoryPath, key);
    internal static bool IsPlanNoticeSeenAt(string directory, string key)
    {
        try { return File.ReadAllText(Path.Combine(directory, PlanNoticeFile(key))) == "seen-v1"; }
        catch { return false; }
    }
    internal static bool TryMarkPlanNotice(string key) => TryMarkPlanNoticeAt(DirectoryPath, key);
    internal static bool TryMarkPlanNoticeAt(string directory, string key)
    {
        try { WriteAtomic(directory, PlanNoticeFile(key), "seen-v1"); return IsPlanNoticeSeenAt(directory, key); }
        catch { return false; }
    }
    internal sealed record ReleaseCache(DateTimeOffset? LastSuccess = null, DateTimeOffset? LastAttempt = null, string? VersionText = null)
    {
        internal Version? Latest => Version.TryParse(VersionText, out var version) && version.Build >= 0
            && version.Revision < 0 && version.ToString(3) == VersionText ? version : null;
    }
    internal static ReleaseCache LoadRelease()
    {
        try { return JsonSerializer.Deserialize<ReleaseCache>(File.ReadAllText(Path.Combine(DirectoryPath, "release-check.json"))) ?? new(); }
        catch { return new(); }
    }
    internal static void SaveRelease(ReleaseCache cache)
    {
        try { WriteAtomic(DirectoryPath, "release-check.json", JsonSerializer.Serialize(cache)); }
        catch { /* Optional metadata; never interrupt research. */ }
    }
    private static void WriteAtomic(string directory, string name, string text)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text); File.Move(temp, path, overwrite: true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
