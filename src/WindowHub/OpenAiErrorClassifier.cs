// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace WindowHub;

// Only provider-supplied, explicit usage-limit codes may trigger the Work/Codex hint.
// Never show raw provider messages or unverified five-hour reset times.
internal enum InferenceFailureKind { Other, UsageLimit, SessionInvalid }

internal static class OpenAiErrorClassifier
{
    internal const string UsageLimitMessage =
        "ChatGPT kullanım sınırına ulaşıldı. Work/Codex kullanım hakkınız dolmuş olabilir. " +
        "Kullanım durumunuzu ChatGPT ayarlarından kontrol edin.";

    internal static InferenceFailureKind Classify(JsonElement eventData) =>
        ReadErrorCode(eventData) switch
        {
            "subscription_sharing_usage_limit_exceeded" or "usage_limit_exceeded" or
            "work_usage_limit_exceeded" or "codex_usage_limit_exceeded" => InferenceFailureKind.UsageLimit,
            _ => InferenceFailureKind.Other
        };

    internal static InferenceFailureKind ClassifyHttp(int status, string? body)
    {
        if (status == 401) return InferenceFailureKind.SessionInvalid;
        if (string.IsNullOrEmpty(body) || body.Length > 65536) return InferenceFailureKind.Other;
        try { using var doc = JsonDocument.Parse(body); return Classify(doc.RootElement); }
        catch (JsonException) { return InferenceFailureKind.Other; }
    }

    internal static string FromStreamEvent(JsonElement eventData, string fallback)
    {
        var code = ReadErrorCode(eventData);
        return code switch
        {
            "subscription_sharing_usage_limit_exceeded" or
            "usage_limit_exceeded" or
            "work_usage_limit_exceeded" or
            "codex_usage_limit_exceeded" => UsageLimitMessage,
            "subscription_sharing_usage_unavailable" =>
                "ChatGPT plan kullanım hakkı şu anda kullanılamıyor.",
            _ => fallback
        };
    }

    private static string ReadErrorCode(JsonElement eventData)
    {
        var direct = Text(eventData, "code");
        if (direct.Length > 0) return direct;

        if (Object(eventData, "error", out var error))
        {
            var nested = Text(error, "code");
            if (nested.Length > 0) return nested;
        }

        if (Object(eventData, "response", out var response))
        {
            if (Object(response, "error", out var responseError))
            {
                var code = Text(responseError, "code");
                if (code.Length > 0) return code;
            }

            if (Object(response, "incomplete_details", out var incomplete))
                return Text(incomplete, "reason");
        }

        return "";
    }

    private static bool Object(JsonElement parent, string name, out JsonElement value)
    {
        if (parent.ValueKind == JsonValueKind.Object &&
            parent.TryGetProperty(name, out value) &&
            value.ValueKind == JsonValueKind.Object)
            return true;

        value = default;
        return false;
    }

    private static string Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object &&
        parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
