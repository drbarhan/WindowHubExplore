// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

namespace WindowHub;

internal static class LegalResources
{
    private static Assembly Assembly => typeof(LegalResources).Assembly;
    internal static string Localized(string name, string language) => name + (language is "tr" or "sl" ? "." + language : "") + ".md";
    internal static string Read(string name)
    {
        using var stream = Assembly.GetManifestResourceStream("Legal/" + name)
            ?? throw new InvalidDataException("Missing legal resource: " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    internal static string[] OriginalNotices() => Assembly.GetManifestResourceNames()
        .Where(x => x.StartsWith("Legal/licenses/", StringComparison.Ordinal))
        .Select(x => x["Legal/".Length..]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
    // Display HTML as inert readable text only; original HTML remains embedded unchanged.
    internal static string HtmlPlainText(string value)
    {
        value = Regex.Replace(value, @"<head\b[^>]*>.*?</head\s*>|<!--.*?-->", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        value = Regex.Replace(value, @"</?(?:br|p|h[1-6]|pre|div|li|summary|address|details)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        return WebUtility.HtmlDecode(Regex.Replace(value, @"<[^>]*>", ""));
    }
    // Plain-text formatting for authored Markdown. All original legal resource bytes remain unchanged.
    internal static string Display(string name)
    {
        var raw = Read(name);
        if (name.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) return HtmlPlainText(raw);
        if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return raw;
        return Regex.Replace(Regex.Replace(raw, @"(?m)^#{1,6}\s+", ""), @"\*\*(.*?)\*\*", "$1");
    }
}
