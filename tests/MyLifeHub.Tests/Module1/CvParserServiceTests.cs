using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using MyLifeHub.Infrastructure.Website;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// Modül 1 - FR-WEB-01 (PdfPig + DOCX tablo/üstbilgi) ve NFR-GUV-02 otomatik testleri.
/// </summary>
public sealed class CvParserServiceTests
{
    private readonly CvParserService _parser = new();

    [Fact]
    public async Task FR_WEB_01_ParseDocxCv_IncludingHeaderAndTable_ExtractsFieldsAndLeavesMissingEmpty()
    {
        var headerLines = new[]
        {
            "Cihat KAMA",
            "Kıdemli Yazılım Mimarı"
        };

        var bodyLines = new[]
        {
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

        using var docxStream = CreateTestDocxWithHeaderAndTable(headerLines, bodyLines);
        var result = await _parser.ParseAsync(docxStream, "cihat-cv.docx", docxStream.Length);

        Assert.True(result.IsSuccess);
        Assert.Equal("Cihat KAMA", result.FullName);
        Assert.Equal("Kıdemli Yazılım Mimarı", result.ProfessionalTitle);
        Assert.Null(result.Biography); // Biyografi bölümü yok -> boş kalmalı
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
    public async Task FR_WEB_01_ParseRealPdfWithPdfPig_ExtractsStructuredFields()
    {
        var pdfBytes = CreateRealPdfWithPdfPig(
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
        Assert.Single(result.Education!);
        Assert.Contains("C#", result.Skills!);
        Assert.Empty(result.Experiences!);
    }

    [Fact]
    public async Task NFR_GUV_02_RenamedExecutableAsPdf_IsRejected()
    {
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

    private static MemoryStream CreateTestDocxWithHeaderAndTable(string[] headerLines, string[] tableLines)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        var headerDoc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(w + "hdr",
                new XAttribute(XNamespace.Xmlns + "w", w),
                headerLines.Select(p => new XElement(w + "p", new XElement(w + "r", new XElement(w + "t", p))))));

        var tableRows = tableLines.Select(line =>
            new XElement(w + "tr",
                new XElement(w + "tc",
                    new XElement(w + "p",
                        new XElement(w + "r",
                            new XElement(w + "t", line))))));

        var mainDoc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(w + "document",
                new XAttribute(XNamespace.Xmlns + "w", w),
                new XElement(w + "body",
                    new XElement(w + "tbl", tableRows))));

        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var hEntry = archive.CreateEntry("word/header1.xml");
            using (var writer = new StreamWriter(hEntry.Open(), new UTF8Encoding(false)))
                writer.Write(headerDoc.ToString(SaveOptions.DisableFormatting));

            var dEntry = archive.CreateEntry("word/document.xml");
            using (var writer = new StreamWriter(dEntry.Open(), new UTF8Encoding(false)))
                writer.Write(mainDoc.ToString(SaveOptions.DisableFormatting));
        }

        ms.Position = 0;
        return ms;
    }

    private static byte[] CreateRealPdfWithPdfPig(string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(595, 842);

        double y = 780;
        foreach (var line in lines)
        {
            page.AddText(line, 12, new PdfPoint(40, y), font);
            y -= 24;
        }

        return builder.Build();
    }
}
