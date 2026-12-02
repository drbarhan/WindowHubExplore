// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;

namespace WindowHub;

// Attachments are read locally, never executed, and sent only via the user's ChatGPT OAuth request.
// The current preview does not permanently retain binary attachment bytes after sending.
internal sealed record ChatAttachment(string Name, string Kind, string DataUrl, string TextContent)
{
    public static async Task<ChatAttachment> ReadAsync(StorageFile file)
    {
        const int maxBytes = 6 * 1024 * 1024;
        await using var stream = await file.OpenStreamForReadAsync();
        if (stream.Length > maxBytes)
            throw new InvalidOperationException("Ek dosya 6 MB sınırını geçiyor: " + file.Name);
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        var bytes = memory.ToArray();
        if (bytes.Length > maxBytes) throw new InvalidOperationException("Dosya çok büyük.");
        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        var safeName = Path.GetFileName(file.Name);
        string mime = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            _ => ""
        };
        if (mime.StartsWith("image/", StringComparison.Ordinal) || extension == ".pdf")
        {
            // PDF and images use official inline multimodal Responses input types.
            return new ChatAttachment(safeName, extension == ".pdf" ? "pdf" : "image",
                "data:" + mime + ";base64," + Convert.ToBase64String(bytes), "");
        }
        string text;
        if (extension is ".docx" or ".pptx" or ".xlsx")
            text = ExtractOpenXml(bytes, extension);
        else if (extension is ".txt" or ".md" or ".csv" or ".tsv" or ".json" or ".xml" or
                 ".cs" or ".js" or ".ts" or ".tsx" or ".jsx" or ".py" or ".java" or ".go" or
                 ".rs" or ".html" or ".css" or ".sql" or ".yml" or ".yaml" or ".log")
            text = new UTF8Encoding(false, true).GetString(bytes);
        else
            throw new NotSupportedException(safeName + ": Bu dosya türü şu anda desteklenmiyor. ZIP ve EXE dosyaları çalıştırılmaz.");
        if (text.Length > 100_000)
            throw new InvalidOperationException(safeName + ": Metin 100.000 karakter sınırını aşıyor.");
        return new ChatAttachment(safeName, "text", "", text);
    }

    private static string ExtractOpenXml(byte[] bytes, string extension)
    {
        using var memory = new MemoryStream(bytes);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        if (zip.Entries.Count > 400)
            throw new InvalidOperationException("Belge çok fazla bölüm içeriyor.");
        var pieces = new List<string>();
        var totalUncompressed = 0L;
        var sharedStrings = new List<string>();
        foreach (var entry in zip.Entries)
        {
            var file = entry.FullName;
            var relevant = extension switch
            {
                ".docx" => file == "word/document.xml",
                ".pptx" => file.StartsWith("ppt/slides/slide", StringComparison.Ordinal) &&
                           file.EndsWith(".xml", StringComparison.Ordinal),
                ".xlsx" => file == "xl/sharedStrings.xml" ||
                           (file.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) &&
                            file.EndsWith(".xml", StringComparison.Ordinal)),
                _ => false
            };
            if (!relevant) continue;
            if (entry.Length > 4_000_000)
                throw new InvalidOperationException("Belge içinde aşırı büyük bir bölüm var.");
            totalUncompressed += entry.Length;
            if (totalUncompressed > 8_000_000)
                throw new InvalidOperationException("Belge açıldığında aşırı büyük.");
            using var part = entry.Open();
            var doc = XDocument.Load(part, LoadOptions.None);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            if (extension == ".xlsx" && file == "xl/sharedStrings.xml")
            {
                sharedStrings = doc.Descendants(m + "si")
                    .Select(si => string.Concat(si.Descendants(m + "t").Select(t => t.Value))).ToList();
                continue;
            }
            string extracted;
            if (extension == ".docx")
                extracted = string.Join("\n", doc.Descendants(w + "p").Select(p =>
                    string.Concat(p.Descendants(w + "t").Select(t => t.Value))));
            else if (extension == ".pptx")
                extracted = string.Join("\n", doc.Descendants(a + "t").Select(t => t.Value));
            else
                extracted = string.Join("\n", doc.Descendants(m + "row").Select(row =>
                    string.Join("\t", row.Elements(m + "c").Select(cell =>
                    {
                        var raw = cell.Element(m + "v")?.Value ?? cell.Descendants(m + "t").FirstOrDefault()?.Value ?? "";
                        if (cell.Attribute("t")?.Value == "s" &&
                            int.TryParse(raw, out var index) && index >= 0 && index < sharedStrings.Count)
                            return sharedStrings[index];
                        return raw;
                    }))));
            if (!string.IsNullOrWhiteSpace(extracted)) pieces.Add(extracted);
        }
        var text = string.Join("\n", pieces);
        if (string.IsNullOrWhiteSpace(text))
            throw new NotSupportedException("Bu Office belgesinden okunabilir metin çıkarılamadı.");
        return text;
    }
}
