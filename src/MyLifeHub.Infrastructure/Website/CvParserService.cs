using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Domain.Modules.Website;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MyLifeHub.Infrastructure.Website;

/// <summary>
/// FR-WEB-01 ve NFR-GUV-02: Metin katmanlı PDF (PdfPig) ve DOCX (OpenXML — tablo, metin kutusu ve üstbilgi dahil)
/// CV dosyalarını doğrular ve ad, unvan, biyografi, eğitim, deneyim, yetkinlik alanlarını çıkarır.
/// </summary>
public sealed partial class CvParserService : ICvParserService
{
    private const long MaxFileSizeBytes = 20L * 1024 * 1024; // 20 MB
    private static readonly XNamespace WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public async Task<CvParseResult> ParseAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (fileSizeBytes <= 0 || fileSizeBytes > MaxFileSizeBytes)
        {
            return new CvParseResult(false, ErrorMessage: "CV dosyası 0 ile 20 MB arasında olmalıdır (NFR-GUV-02).");
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant();
        if (extension is not ".pdf" and not ".docx")
        {
            return new CvParseResult(false, ErrorMessage: "Yalnızca metin katmanlı PDF (.pdf) veya Word (.docx) CV dosyaları kabul edilir.");
        }

        using var memory = new MemoryStream();
        await fileStream.CopyToAsync(memory, cancellationToken);
        var bytes = memory.ToArray();

        if (bytes.Length < 4)
        {
            return new CvParseResult(false, ErrorMessage: "Geçersiz veya boş dosya.");
        }

        // NFR-GUV-02: Uzantısı değiştirilmiş çalıştırılabilir dosyaları engellemek için imza (magic bytes) kontrolü
        if (extension == ".pdf" && !(bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46))
        {
            return new CvParseResult(false, ErrorMessage: "Dosya içeriği geçerli bir PDF imzası (%PDF) taşımıyor.");
        }

        if (extension == ".docx" && !(bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04))
        {
            return new CvParseResult(false, ErrorMessage: "Dosya içeriği geçerli bir DOCX (ZIP/OpenXML) imzası taşımıyor.");
        }

        string extractedText;
        try
        {
            extractedText = extension == ".docx"
                ? ExtractTextFromDocx(bytes)
                : ExtractTextFromPdfWithPdfPig(bytes);
        }
        catch (Exception)
        {
            return new CvParseResult(false, ErrorMessage: "Belge okunamadı. Dosyanın bozuk olmadığından ve parola korumalı olmadığından emin olun.");
        }

        if (string.IsNullOrWhiteSpace(extractedText))
        {
            return new CvParseResult(false, ErrorMessage: "Belgede metin katmanı bulunamadı. Lütfen metin seçilebilir bir PDF veya DOCX CV yükleyin.");
        }

        return ParseStructuredFields(extractedText);
    }

    private static string ExtractTextFromDocx(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        var sb = new StringBuilder();

        // Üstbilgi dosyalarını da oku (birçok CV şablonunda ad/unvan üstbilgide yer alır)
        foreach (var headerEntry in archive.Entries
            .Where(e => e.FullName.StartsWith("word/header", StringComparison.OrdinalIgnoreCase)
                     && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase))
        {
            AppendWordXmlParagraphs(headerEntry, sb);
        }

        var mainEntry = archive.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("DOCX içinde word/document.xml bulunamadı.");

        AppendWordXmlParagraphs(mainEntry, sb);
        return sb.ToString();
    }

    private static void AppendWordXmlParagraphs(ZipArchiveEntry entry, StringBuilder sb)
    {
        using var entryStream = entry.Open();
        var doc = XDocument.Load(entryStream);

        // w:p düğümlerini (gövde, tablo hücreleri w:tbl ve metin kutuları w:txbxContent dahil) sırayla oku
        foreach (var paragraph in doc.Descendants(WordNs + "p"))
        {
            // İç içe metin kutusu paragraflarının çift okunmasını önle
            if (paragraph.Ancestors(WordNs + "p").Any())
            {
                continue;
            }

            var text = string.Concat(paragraph.Descendants(WordNs + "t").Select(t => t.Value)).Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                sb.AppendLine(text);
            }
        }
    }

    private static string ExtractTextFromPdfWithPdfPig(byte[] bytes)
    {
        var sb = new StringBuilder();
        using var document = PdfDocument.Open(bytes);

        foreach (var page in document.GetPages())
        {
            var words = page.GetWords().ToList();
            if (words.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(page.Text))
                {
                    sb.AppendLine(page.Text.Trim());
                }
                continue;
            }

            // Kelimeleri Y eksenine göre satırlara grupla (yukarıdan aşağıya, soldan sağa)
            var lines = new List<(double BaselineY, List<Word> Words)>();
            foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
            {
                var y = word.BoundingBox.Bottom;
                var existing = lines.FirstOrDefault(l => Math.Abs(l.BaselineY - y) <= 3.5);
                if (existing.Words is not null)
                {
                    existing.Words.Add(word);
                }
                else
                {
                    lines.Add((y, [word]));
                }
            }

            foreach (var (_, lineWords) in lines.OrderByDescending(l => l.BaselineY))
            {
                var lineText = string.Join(' ', lineWords.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)).Trim();
                if (!string.IsNullOrWhiteSpace(lineText))
                {
                    sb.AppendLine(lineText);
                }
            }
        }

        return sb.ToString();
    }

    private static CvParseResult ParseStructuredFields(string rawText)
    {
        var lines = rawText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        string? fullName = null;
        string? title = null;
        string? biography = null;
        string? email = null;
        string? privatePhone = null;
        string? privateAddress = null;

        var education = new List<EducationEntry>();
        var experiences = new List<ExperienceEntry>();
        var skills = new List<string>();

        var emailMatch = EmailRegex().Match(rawText);
        if (emailMatch.Success)
        {
            email = emailMatch.Value;
        }

        var phoneMatch = PhoneRegex().Match(rawText);
        if (phoneMatch.Success)
        {
            privatePhone = phoneMatch.Value.Trim();
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("Adres:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Ev Adresi:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Address:", StringComparison.OrdinalIgnoreCase))
            {
                privateAddress = line[(line.IndexOf(':') + 1)..].Trim();
                break;
            }
        }

        var currentSection = "header";
        var bioLines = new List<string>();
        var headerLines = new List<string>();

        foreach (var line in lines)
        {
            if (IsContactMetaLine(line))
            {
                continue;
            }

            var detectedSection = DetectSectionHeader(line);
            if (detectedSection is not null)
            {
                currentSection = detectedSection;
                var inlineValue = ExtractInlineSectionValue(line);
                if (!string.IsNullOrWhiteSpace(inlineValue))
                {
                    AppendToSection(currentSection, inlineValue, bioLines, education, experiences, skills);
                }
                continue;
            }

            if (currentSection == "header")
            {
                if (TryExtractLabeledValue(line, ["Ad Soyad", "Ad", "Name"], out var parsedName))
                {
                    fullName = parsedName;
                }
                else if (TryExtractLabeledValue(line, ["Unvan", "Mesleki Unvan", "Pozisyon", "Title"], out var parsedTitle))
                {
                    title = parsedTitle;
                }
                else
                {
                    headerLines.Add(line);
                }
            }
            else
            {
                AppendToSection(currentSection, line, bioLines, education, experiences, skills);
            }
        }

        if (string.IsNullOrWhiteSpace(fullName) && headerLines.Count > 0)
        {
            fullName = headerLines[0];
        }

        if (string.IsNullOrWhiteSpace(title) && headerLines.Count > 1)
        {
            title = headerLines[1];
        }

        if (bioLines.Count > 0)
        {
            biography = string.Join(" ", bioLines);
        }

        return new CvParseResult(
            IsSuccess: true,
            FullName: fullName,
            ProfessionalTitle: title,
            Biography: biography,
            Education: education,
            Experiences: experiences,
            Skills: skills.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            DetectedEmail: email,
            DetectedPrivatePhone: privatePhone,
            DetectedPrivateAddress: privateAddress);
    }

    private static bool IsContactMetaLine(string line)
    {
        return line.StartsWith("Telefon:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Tel:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Phone:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Adres:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Ev Adresi:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Address:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("E-posta:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Email:", StringComparison.OrdinalIgnoreCase);
    }

    private static string? DetectSectionHeader(string line)
    {
        var normalized = line.Trim().TrimEnd(':').ToLowerInvariant();
        var head = normalized.Contains(':') ? normalized[..normalized.IndexOf(':')].Trim() : normalized;

        if (head is "özet" or "ozet" or "biyografi" or "hakkımda" or "hakkimda" or "profil" or "summary" or "about" or "profile")
        {
            return "bio";
        }

        if (head is "eğitim" or "egitim" or "eğitim bilgileri" or "education")
        {
            return "education";
        }

        if (head is "deneyim" or "iş deneyimi" or "is deneyimi" or "mesleki deneyim" or "tecrübe" or "experience" or "work experience")
        {
            return "experience";
        }

        if (head is "yetkinlikler" or "yetenekler" or "beceriler" or "uzmanlıklar" or "skills" or "competencies")
        {
            return "skills";
        }

        return null;
    }

    private static string? ExtractInlineSectionValue(string line)
    {
        var idx = line.IndexOf(':');
        if (idx < 0 || idx >= line.Length - 1)
        {
            return null;
        }

        return line[(idx + 1)..].Trim();
    }

    private static bool TryExtractLabeledValue(string line, string[] labels, out string value)
    {
        foreach (var label in labels)
        {
            if (line.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase))
            {
                value = line[(label.Length + 1)..].Trim();
                return !string.IsNullOrWhiteSpace(value);
            }
        }

        value = string.Empty;
        return false;
    }

    private static void AppendToSection(
        string section,
        string line,
        List<string> bioLines,
        List<EducationEntry> education,
        List<ExperienceEntry> experiences,
        List<string> skills)
    {
        var clean = line.TrimStart('-', '•', '*', ' ').Trim();
        if (string.IsNullOrWhiteSpace(clean))
        {
            return;
        }

        switch (section)
        {
            case "bio":
                bioLines.Add(clean);
                break;

            case "education":
                education.Add(ParseEducationLine(clean));
                break;

            case "experience":
                experiences.Add(ParseExperienceLine(clean));
                break;

            case "skills":
                var tokens = clean.Split([',', ';', '|', '·'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                skills.AddRange(tokens.Where(t => t.Length is > 1 and <= 60));
                break;
        }
    }

    private static EducationEntry ParseEducationLine(string line)
    {
        var parts = line.Split(['|', '–', '—'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            >= 3 => new EducationEntry { Institution = parts[0], Degree = parts[1], Period = parts[2] },
            2 => new EducationEntry { Institution = parts[0], Degree = parts[1] },
            _ => new EducationEntry { Institution = line }
        };
    }

    private static ExperienceEntry ParseExperienceLine(string line)
    {
        var parts = line.Split(['|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            >= 4 => new ExperienceEntry { Role = parts[0], Organization = parts[1], Period = parts[2], Summary = parts[3] },
            3 => new ExperienceEntry { Role = parts[0], Organization = parts[1], Period = parts[2] },
            2 => new ExperienceEntry { Role = parts[0], Organization = parts[1] },
            _ => new ExperienceEntry { Role = line }
        };
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?:\+?90|0)?\s*(?:\(?\d{3}\)?[\s\-]?)\d{3}[\s\-]?\d{2}[\s\-]?\d{2}")]
    private static partial Regex PhoneRegex();
}
