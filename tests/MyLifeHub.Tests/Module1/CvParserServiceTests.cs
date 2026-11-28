using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using MyLifeHub.Infrastructure.Website;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// Modül 1 - FR-WEB-01 ve NFR-GUV-02 otomatik birim testleri.
/// </summary>
public sealed class CvParserServiceTests
{
    private readonly CvParserService _parser = new();

    [Fact]
    public async Task FR_WEB_01_ParseDocxCv_ExtractsAvailableFieldsAndLeavesMissingEmpty()
    {
        var lines = new[]
        {
            "Cihat KAMA",
            "Kıdemli Yazılım Mimarı",
            "E-posta: cihat.kama@ornek.org",
            "Telefon: +90 532 111 22 33",
            "Ev Adresi: Çankaya Mah. No:10 Ankara",
            "Eğitim:",
            "Ankara Bilim Üniversitesi | Bilgisayar Mühendisliği | 2024 - 2026",
            "Deneyim:",
            "Sistem Mimarı | Kamu Dijital Birimi | 2022 - Günümüz | Kurumsal .NET projeleri",
            "Yetkinlikler:",
            "C#, .NET 10, ASP.NET Core, Veri Yönetişimi"
        };

        using var docxStream = CreateTestDocx(lines);
        var result = await _parser.ParseAsync(docxStream, "cihat-cv.docx", docxStream.Length);

        Assert.True(result.IsSuccess);
        Assert.Equal("Cihat KAMA", result.FullName);
        Assert.Equal("Kıdemli Yazılım Mimarı", result.ProfessionalTitle);
        Assert.Null(result.Biography); // CV'de biyografi bölümü yok -> boş kalmalı (FR-WEB-01)
        Assert.Single(result.Education!);
        Assert.Equal("Ankara Bilim Üniversitesi", result.Education![0].Institution);
        Assert.Single(result.Experiences!);
        Assert.Equal("Sistem Mimarı", result.Experiences![0].Role);
        Assert.Contains("C#", result.Skills!);
        Assert.Equal("cihat.kama@ornek.org", result.DetectedEmail);
        Assert.Equal("+90 532 111 22 33", result.DetectedPrivatePhone);
        Assert.Equal("Çankaya Mah. No:10 Ankara", result.DetectedPrivateAddress);
    }

    [Fact]
    public async Task FR_WEB_01_ParseTextLayerPdfCv_ExtractsStructuredFields()
    {
        var pdfBytes = CreateMinimalTextPdf(
        [
            "Cihat KAMA",
            "Strateji ve Yazilim Uzmani",
            "Biyografi:",
            "Kurumsal yazilim mimarisi ve yapay zeka entegrasyonu.",
            "Egitim:",
            "ODTU | Bilgisayar Muhendisligi | 2016 - 2020",
            "Yetkinlikler:",
            "C#, ASP.NET Core, SQL"
        ]);

        using var pdfStream = new MemoryStream(pdfBytes);
        var result = await _parser.ParseAsync(pdfStream, "cihat-cv.pdf", pdfBytes.Length);

        Assert.True(result.IsSuccess);
        Assert.Equal("Cihat KAMA", result.FullName);
        Assert.Equal("Strateji ve Yazilim Uzmani", result.ProfessionalTitle);
        Assert.Contains("Kurumsal yazilim mimarisi", result.Biography);
        Assert.Contains("C#", result.Skills!);
        Assert.Empty(result.Experiences!); // PDF'de deneyim bölümü yok -> boş kalmalı
    }

    [Fact]
    public async Task NFR_GUV_02_RenamedExecutableAsPdf_IsRejected()
    {
        // MZ header (Windows .exe) sahte .pdf uzantısıyla
        var fakeExeBytes = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 };
        using var stream = new MemoryStream(fakeExeBytes);

        var result = await _parser.ParseAsync(stream, "zararli-dosya.pdf", fakeExeBytes.Length);

        Assert.False(result.IsSuccess);
        Assert.Contains("PDF imzası", result.ErrorMessage);
    }

    [Fact]
    public async Task NFR_GUV_02_FileLargerThan20Mb_IsRejected()
    {
        var tinyValidHeader = Encoding.ASCII.GetBytes("%PDF-1.4\n");
        using var stream = new MemoryStream(tinyValidHeader);
        const long twentyOneMb = 21L * 1024 * 1024;

        var result = await _parser.ParseAsync(stream, "buyuk-cv.pdf", twentyOneMb);

        Assert.False(result.IsSuccess);
        Assert.Contains("20 MB", result.ErrorMessage);
    }

    [Fact]
    public async Task NFR_GUV_02_UnsupportedExtension_IsRejected()
    {
        var bytes = Encoding.UTF8.GetBytes("echo test");
        using var stream = new MemoryStream(bytes);

        var result = await _parser.ParseAsync(stream, "script.bat", bytes.Length);

        Assert.False(result.IsSuccess);
        Assert.Contains("PDF", result.ErrorMessage);
    }

    private static MemoryStream CreateTestDocx(string[] paragraphs)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(w + "document",
                new XAttribute(XNamespace.Xmlns + "w", w),
                new XElement(w + "body",
                    paragraphs.Select(p =>
                        new XElement(w + "p",
                            new XElement(w + "r",
                                new XElement(w + "t", p)))))));

        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(doc.ToString(SaveOptions.DisableFormatting));
        }

        ms.Position = 0;
        return ms;
    }

    private static byte[] CreateMinimalTextPdf(string[] lines)
    {
        var sb = new StringBuilder();
        sb.AppendLine("%PDF-1.4");
        sb.AppendLine("1 0 obj << /Length 200 >> stream");
        sb.AppendLine("BT");
        foreach (var line in lines)
        {
            sb.AppendLine($"({line}) Tj T*");
        }
        sb.AppendLine("ET");
        sb.AppendLine("endstream endobj");
        sb.AppendLine("%%EOF");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }
}
