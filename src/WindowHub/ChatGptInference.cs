// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowHub;

internal sealed record ChatResult(string Model, string Text);
internal sealed record AvailableModel(string Slug, string Name);
internal sealed class InferenceException(string message, InferenceFailureKind kind = InferenceFailureKind.Other) : Exception(message)
{
    internal InferenceFailureKind Kind { get; } = kind;
}

internal sealed class ChatGptInference(ChatGptSignIn signIn)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private IReadOnlyList<AvailableModel>? _models;

    public void ResetModels() => _models = null;

    public async Task<IReadOnlyList<AvailableModel>> ListModelsAsync(CancellationToken ct = default)
    {
        if (_models is not null) return _models;
        var credential = await signIn.GetInferenceTokenAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw await HttpFailureAsync(response, ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!json.RootElement.TryGetProperty("models", out var items) ||
            items.ValueKind != JsonValueKind.Array)
            throw new InferenceException("ChatGPT model listesi beklenen biçimde değil.");
        var models = new List<AvailableModel>();
        foreach (var item in items.EnumerateArray())
        {
            if (Str(item, "visibility") != "list") continue;
            var slug = Str(item, "slug");
            if (string.IsNullOrWhiteSpace(slug)) continue;
            var name = Str(item, "display_name");
            models.Add(new AvailableModel(slug, string.IsNullOrWhiteSpace(name) ? slug : name));
        }
        if (models.Count == 0)
            throw new InferenceException("Hesabınızda erişilebilir model bulunamadı.");
        _models = models;
        return models;
    }

    public async Task<ChatResult> CompleteAsync(
        IReadOnlyList<(string Role, string Text)> history,
        string? selectedModel = null,
        CancellationToken ct = default,
        Action<string>? onDelta = null,
        IReadOnlyList<ChatAttachment>? attachments = null)
    {
        var models = await ListModelsAsync(ct);
        var chosen = string.IsNullOrEmpty(selectedModel)
            ? models[0] : models.FirstOrDefault(m => m.Slug == selectedModel);
        if (chosen is null)
            throw new InferenceException("Seçili model artık hesabınızda kullanılabilir değil. Başka model seçin.");
        var credential = await signIn.GetInferenceTokenAsync(ct);
        var input = new List<object>();
        foreach (var entry in history)
            input.Add(new { role = entry.Role, content = (object)entry.Text });
        if (attachments is { Count: > 0 })
        {
            // File contents are included only in the user's final turn; never on an assistant turn.
            if (input.Count == 0 || history[^1].Role != "user")
                throw new InferenceException("Dosya ekleri yalnızca kullanıcı mesajıyla gönderilebilir.");
            input.RemoveAt(input.Count - 1);
            var parts = new List<object> { new { type = "input_text", text = history[^1].Text } };
            foreach (var file in attachments)
            {
                if (file.Kind == "image")
                    parts.Add(new { type = "input_image", image_url = file.DataUrl });
                else if (file.Kind == "pdf")
                    parts.Add(new { type = "input_file", filename = file.Name, file_data = file.DataUrl });
                else
                    parts.Add(new { type = "input_text", text = $"[Ek dosya: {file.Name}]\n{file.TextContent}" });
            }
            input.Add(new { role = "user", content = (object)parts });
        }
        var requestBody = JsonSerializer.Serialize(new { model = chosen.Slug, input, store = false, stream = true });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Content = new StringContent(requestBody, Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw await HttpFailureAsync(response, ct);
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var result = new StringBuilder();
        var eventData = new StringBuilder();
        var completed = false;
        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) break;
            if (line.Length == 0)
            {
                if (eventData.Length == 0) continue;
                completed = ProcessEvent(eventData.ToString(), result, onDelta) || completed;
                eventData.Clear();
                if (completed) break;
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length > 0) eventData.Append('\n');
                eventData.Append(line[5..].TrimStart());
                if (eventData.Length > 1_000_000)
                    throw new InferenceException("Yanıt akışında aşırı büyük bir olay alındı.");
            }
        }
        if (!completed)
            throw new InferenceException("AI yanıtı tamamlanmadan bağlantı kesildi.");
        if (result.Length == 0)
            throw new InferenceException("AI yanıtında görüntülenebilir metin yok.");
        return new ChatResult(chosen.Name, result.ToString());
    }

    private static bool ProcessEvent(string raw, StringBuilder output, Action<string>? onDelta)
    {
        if (raw == "[DONE]") return false;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var ev = doc.RootElement;
            switch (Str(ev, "type"))
            {
                case "response.output_text.delta":
                    var delta = Str(ev, "delta");
                    if (output.Length + delta.Length > 100_000)
                        throw new InferenceException("Yanıt test sınırını aştı.");
                    output.Append(delta);
                    onDelta?.Invoke(delta);
                    return false;
                case "response.completed":
                    return true;
                case "response.failed":
                    throw new InferenceException(OpenAiErrorClassifier.FromStreamEvent(
                        ev, "OpenAI yanıtı başarısız oldu."), OpenAiErrorClassifier.Classify(ev));
                case "response.incomplete":
                case "error":
                    throw new InferenceException(OpenAiErrorClassifier.FromStreamEvent(
                        ev, "OpenAI yanıtı tamamlanamadı."), OpenAiErrorClassifier.Classify(ev));
                default: return false;
            }
        }
        catch (JsonException)
        {
            throw new InferenceException("OpenAI yanıt akışı okunamadı.");
        }
    }

    private static string Str(JsonElement node, string prop) =>
        node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(prop, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static async Task<InferenceException> HttpFailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        // Only a bounded provider error body is inspected; never display or log it.
        string? body = null;
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[65537];
            var count = 0;
            while (count < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(count), ct);
                if (read == 0) break;
                count += read;
            }
            if (count < buffer.Length) body = Encoding.UTF8.GetString(buffer, 0, count);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { }
        var kind = OpenAiErrorClassifier.ClassifyHttp((int)response.StatusCode, body);
        return new InferenceException(kind == InferenceFailureKind.UsageLimit
            ? OpenAiErrorClassifier.UsageLimitMessage : HttpError(response.StatusCode), kind);
    }

    private static string HttpError(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "ChatGPT oturum izni reddedildi (401).",
        HttpStatusCode.Forbidden => "ChatGPT plan veya bölge erişimi reddedildi (403).",
        HttpStatusCode.TooManyRequests => "ChatGPT isteği geçici olarak sınırlandı (429). Daha sonra yeniden deneyin.",
        _ => $"ChatGPT sunucusu isteği kabul etmedi (HTTP {(int)status})."
    };
}
