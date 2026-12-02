// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace WindowHub;

// A short child-readable preview. The surrounding conversation already supplies
// the context; no second model call or grammatical guessing is necessary.
internal static class ExploreTopicQuestions
{
    internal static string Preview(string topic)
    {
        topic = topic.Trim().TrimEnd('.', '?', '!', ':', ';', ',').Trim();
        return topic + " hakkında bilgi verir misin?";
    }

    internal static bool IsValid(string topic) =>
        topic.Length is >= 2 and <= 55 &&
        !topic.Contains("http", StringComparison.OrdinalIgnoreCase) &&
        topic.IndexOfAny(['\r', '\n', '⟦', '⟧']) < 0;

    // Conservative repair for a response with NO explicit markers, restricted
    // to a visible follow-up-choice section. Never link ordinary bold emphasis.
    private static readonly Regex FollowUpLead = new(
        @"(?:hangisiyle|hangisini|hangi konu|bir sonraki konu|şimdi ne).{0,90}(?:istersin|öğren|araştır|devam|seç)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BoldOption = new(
        @"\*\*([^*\r\n]{2,55})\*\*", RegexOptions.Compiled);

    internal static string EnsureFollowUpMarkers(string text)
    {
        if (text.Contains("⟦konu:", StringComparison.OrdinalIgnoreCase)) return text;
        // Do not inspect unrelated historical paragraphs or emphasize titles.
        var tailStart = Math.Max(0, text.Length - 800);
        var tail = text[tailStart..];
        var match = FollowUpLead.Match(tail);
        if (!match.Success) return text;
        var start = tailStart + match.Index;
        var count = 0;
        var transformed = BoldOption.Replace(text[start..], candidate =>
        {
            if (++count > 5) return candidate.Value;
            var label = candidate.Groups[1].Value.Trim();
            return IsValid(label) ? "⟦konu:" + label + "⟧" : candidate.Value;
        });
        return count >= 2 ? text[..start] + transformed : text;
    }
}
