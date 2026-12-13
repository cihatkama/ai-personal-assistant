using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Modules.Knowledge;
using MyLifeHub.Infrastructure.AI;
using UglyToad.PdfPig;

namespace MyLifeHub.Infrastructure.Knowledge;

/// <summary>
/// FR-BIL-08: PDF metin katmanı, DOCX, düz metin ve taranmış görsellerden (PNG/JPEG metin blokları veya Gemini Vision OCR)
/// aranabilir metin çıkarır.
/// </summary>
public sealed class LocalOcrService : IOcrService
{
    private static readonly XNamespace WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GeminiOptions _geminiOptions;
    private readonly ILogger<LocalOcrService> _logger;

    public LocalOcrService(
        IHttpClientFactory httpClientFactory,
        IOptions<GeminiOptions> geminiOptions,
        ILogger<LocalOcrService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _geminiOptions = geminiOptions.Value;
        _logger = logger;
    }

    public async Task<OcrExtractionResult> ExtractTextAsync(
        byte[] fileBytes,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (fileBytes.Length == 0)
        {
            return new OcrExtractionResult(false, string.Empty, 0, ErrorMessage: "Boş dosya.");
        }

        var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
        try
        {
            switch (ext)
            {
                case ".txt" or ".csv":
                    return new OcrExtractionResult(true, Encoding.UTF8.GetString(fileBytes), 1, "PlainText");

                case ".docx":
                    return new OcrExtractionResult(true, ExtractDocxText(fileBytes), 1, "OpenXml");

                case ".pdf":
                {
                    var (text, pages) = ExtractPdfText(fileBytes);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return new OcrExtractionResult(true, text, pages, "PdfPig");
                    }

                    // Taranmış metin katmansız PDF ise Gemini Vision dene
                    if (!string.IsNullOrWhiteSpace(_geminiOptions.ApiKey))
                    {
                        var visionText = await TryGeminiVisionOcrAsync(fileBytes, "application/pdf", cancellationToken);
                        if (!string.IsNullOrWhiteSpace(visionText))
                            return new OcrExtractionResult(true, visionText, pages, "GeminiVisionOCR");
                    }

                    return new OcrExtractionResult(true, string.Empty, pages, "PdfPig-Empty");
                }

                case ".png" or ".jpg" or ".jpeg":
                {
                    var embeddedText = ExtractEmbeddedImageText(fileBytes, ext);
                    if (!string.IsNullOrWhiteSpace(embeddedText))
                    {
                        return new OcrExtractionResult(true, embeddedText, 1, "ImageEmbeddedOCR");
                    }

                    if (!string.IsNullOrWhiteSpace(_geminiOptions.ApiKey))
                    {
                        var mime = ext == ".png" ? "image/png" : "image/jpeg";
                        var visionText = await TryGeminiVisionOcrAsync(fileBytes, mime, cancellationToken);
                        if (!string.IsNullOrWhiteSpace(visionText))
                            return new OcrExtractionResult(true, visionText, 1, "GeminiVisionOCR");
                    }

                    return new OcrExtractionResult(true, string.Empty, 1, "ImageNoText");
                }

                default:
                    return new OcrExtractionResult(false, string.Empty, 0, ErrorMessage: $"Desteklenmeyen OCR dosya türü: {ext}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OCR metin çıkarımı sırasında hata oluştu: {FileName}", fileName);
            return new OcrExtractionResult(false, string.Empty, 0, ErrorMessage: "Belgeden metin okunamadı.");
        }
    }

    private static (string Text, int PageCount) ExtractPdfText(byte[] bytes)
    {
        using var doc = PdfDocument.Open(bytes);
        var sb = new StringBuilder();
        var count = 0;
        foreach (var page in doc.GetPages())
        {
            count++;
            var pageText = string.Join(' ', page.GetWords().Select(w => w.Text));
            if (string.IsNullOrWhiteSpace(pageText))
            {
                pageText = page.Text;
            }
            if (!string.IsNullOrWhiteSpace(pageText))
            {
                sb.AppendLine($"[Sayfa {page.Number}] {pageText.Trim()}");
            }
        }
        return (sb.ToString().Trim(), Math.Max(1, count));
    }

    private static string ExtractDocxText(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml");
        if (entry is null) return string.Empty;

        using var stream = entry.Open();
        var xdoc = XDocument.Load(stream);
        var sb = new StringBuilder();
        foreach (var p in xdoc.Descendants(WordNs + "p"))
        {
            var t = string.Concat(p.Descendants(WordNs + "t").Select(x => x.Value)).Trim();
            if (!string.IsNullOrWhiteSpace(t)) sb.AppendLine(t);
        }
        return sb.ToString().Trim();
    }

    private static string ExtractEmbeddedImageText(byte[] bytes, string ext)
    {
        var sb = new StringBuilder();

        if (ext == ".png" && bytes.Length > 8)
        {
            // PNG tEXt ve iTXt chunk'larını oku
            var pos = 8;
            while (pos + 12 <= bytes.Length)
            {
                var length = (bytes[pos] << 24) | (bytes[pos + 1] << 16) | (bytes[pos + 2] << 8) | bytes[pos + 3];
                if (length < 0 || pos + 12 + length > bytes.Length) break;

                var type = Encoding.ASCII.GetString(bytes, pos + 4, 4);
                if (type == "tEXt")
                {
                    var chunk = Encoding.Latin1.GetString(bytes, pos + 8, length);
                    var nul = chunk.IndexOf('\0');
                    sb.AppendLine(nul >= 0 ? chunk[(nul + 1)..] : chunk);
                }
                else if (type == "iTXt")
                {
                    var chunk = Encoding.UTF8.GetString(bytes, pos + 8, length);
                    var lastNul = chunk.LastIndexOf('\0');
                    sb.AppendLine(lastNul >= 0 ? chunk[(lastNul + 1)..] : chunk);
                }
                else if (type == "IEND")
                {
                    break;
                }

                pos += 12 + length;
            }
        }
        else if (ext is ".jpg" or ".jpeg" && bytes.Length > 4)
        {
            // JPEG COM (0xFF 0xFE) ve APP1 (0xFF 0xE1) metin/XMP/EXIF bloklarını oku
            var pos = 2;
            while (pos + 4 <= bytes.Length)
            {
                if (bytes[pos] != 0xFF) break;
                var marker = bytes[pos + 1];
                if (marker == 0xDA || marker == 0xD9) break; // SOS / EOI
                var segLen = (bytes[pos + 2] << 8) | bytes[pos + 3];
                if (segLen < 2 || pos + 2 + segLen > bytes.Length) break;

                if (marker == 0xFE || marker == 0xE1)
                {
                    var content = Encoding.UTF8.GetString(bytes, pos + 4, segLen - 2).Trim('\0', ' ');
                    if (!string.IsNullOrWhiteSpace(content))
                    {
                        sb.AppendLine(content);
                    }
                }

                pos += 2 + segLen;
            }
        }

        return sb.ToString().Trim();
    }

    private async Task<string?> TryGeminiVisionOcrAsync(byte[] bytes, string mimeType, CancellationToken cancellationToken)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);

            var endpoint = $"{_geminiOptions.BaseUrl.TrimEnd('/')}/models/{_geminiOptions.Model}:generateContent";
            var payload = new
            {
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new object[]
                        {
                            new { text = "Bu belgedeki veya görseldeki tüm okunabilir metni eksiksiz olarak Türkçe/orijinal diliyle çıkar. Yorum ekleme, sadece metni ver." },
                            new { inline_data = new { mime_type = mimeType, data = Convert.ToBase64String(bytes) } }
                        }
                    }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(payload) };
            req.Headers.Add("x-goog-api-key", _geminiOptions.ApiKey);

            using var res = await client.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode) return null;

            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString();
        }
        catch
        {
            return null;
        }
    }
}
