using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Domain.Modules.Website;

namespace MyLifeHub.Infrastructure.Website;

/// <summary>
/// FR-WEB-05: Yalnızca onaylanmış herkese açık alanları içeren yayıma özel CV (.docx) üretir.
/// Özel ev adresi ve telefon numarası bu belgeye asla dahil edilmez.
/// </summary>
public sealed class PublicCvDocxGenerator : IPublicCvGenerator
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public PublicCvFileResult GeneratePublicCv(PublishedSiteVersion publishedVersion)
    {
        var bodyElements = new List<XElement>
        {
            CreateParagraph(publishedVersion.FullName, bold: true, fontSizeHalfPt: 36),
            CreateParagraph(publishedVersion.ProfessionalTitle, bold: false, fontSizeHalfPt: 24, colorHex: "0F5C4D")
        };

        // Yalnızca kullanıcının herkese açık olarak onayladığı iletişim bilgileri
        var publicContactParts = new List<string>();
        if (publishedVersion.Contact.ShowCity && !string.IsNullOrWhiteSpace(publishedVersion.Contact.City))
        {
            publicContactParts.Add(publishedVersion.Contact.City);
        }

        if (publishedVersion.Contact.ShowEmail && !string.IsNullOrWhiteSpace(publishedVersion.Contact.PublicEmail))
        {
            publicContactParts.Add(publishedVersion.Contact.PublicEmail);
        }

        if (publishedVersion.Contact.ShowLinkedIn && !string.IsNullOrWhiteSpace(publishedVersion.Contact.LinkedInUrl))
        {
            publicContactParts.Add(publishedVersion.Contact.LinkedInUrl);
        }

        if (publicContactParts.Count > 0)
        {
            bodyElements.Add(CreateParagraph(string.Join("  |  ", publicContactParts), fontSizeHalfPt: 19, colorHex: "5D6E82"));
        }

        bodyElements.Add(CreateParagraph($"Yayıma Özel Genel CV · Sürüm v{publishedVersion.VersionNumber}", fontSizeHalfPt: 16, colorHex: "8A98A8"));

        if (!string.IsNullOrWhiteSpace(publishedVersion.Biography))
        {
            bodyElements.Add(CreateSectionHeading("ÖZET / BİYOGRAFİ"));
            bodyElements.Add(CreateParagraph(publishedVersion.Biography));
        }

        if (publishedVersion.Experiences.Count > 0)
        {
            bodyElements.Add(CreateSectionHeading("MESLEKİ DENEYİM"));
            foreach (var exp in publishedVersion.Experiences)
            {
                var header = string.Join(" · ", new[] { exp.Role, exp.Organization, exp.Period }.Where(s => !string.IsNullOrWhiteSpace(s)));
                bodyElements.Add(CreateParagraph(header, bold: true));
                if (!string.IsNullOrWhiteSpace(exp.Summary))
                {
                    bodyElements.Add(CreateParagraph(exp.Summary));
                }
            }
        }

        if (publishedVersion.Education.Count > 0)
        {
            bodyElements.Add(CreateSectionHeading("EĞİTİM"));
            foreach (var edu in publishedVersion.Education)
            {
                var line = string.Join(" · ", new[] { edu.Institution, edu.Degree, edu.Period }.Where(s => !string.IsNullOrWhiteSpace(s)));
                bodyElements.Add(CreateParagraph("• " + line));
            }
        }

        if (publishedVersion.Skills.Count > 0)
        {
            bodyElements.Add(CreateSectionHeading("YETKİNLİKLER"));
            bodyElements.Add(CreateParagraph(string.Join(", ", publishedVersion.Skills)));
        }

        var publicWorks = publishedVersion.SelectedWorks.Where(w => w.IsIncludedInPublic).ToList();
        if (publicWorks.Count > 0)
        {
            bodyElements.Add(CreateSectionHeading("SEÇİLİ ÇALIŞMALAR"));
            foreach (var work in publicWorks)
            {
                var titleLine = string.IsNullOrWhiteSpace(work.DateLabel)
                    ? work.Title
                    : $"{work.Title} ({work.DateLabel})";
                bodyElements.Add(CreateParagraph(titleLine, bold: true));
                if (!string.IsNullOrWhiteSpace(work.Summary))
                {
                    bodyElements.Add(CreateParagraph(work.Summary));
                }
            }
        }

        var documentXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(W + "document",
                new XAttribute(XNamespace.Xmlns + "w", W),
                new XElement(W + "body", bodyElements)));

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(archive, "[Content_Types].xml", ContentTypesXml);
            WriteZipEntry(archive, "_rels/.rels", RelsXml);
            WriteZipEntry(archive, "word/document.xml", documentXml.ToString(SaveOptions.DisableFormatting));
        }

        var safeSlug = string.IsNullOrWhiteSpace(publishedVersion.PublicSlug) ? "profil" : publishedVersion.PublicSlug;
        return new PublicCvFileResult(
            Content: ms.ToArray(),
            ContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            FileName: $"{safeSlug}-genel-cv-v{publishedVersion.VersionNumber}.docx");
    }

    private static XElement CreateSectionHeading(string title) =>
        new(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "240"), new XAttribute(W + "after", "80"))),
            new XElement(W + "r",
                new XElement(W + "rPr",
                    new XElement(W + "b"),
                    new XElement(W + "color", new XAttribute(W + "val", "132234")),
                    new XElement(W + "sz", new XAttribute(W + "val", "22"))),
                new XElement(W + "t", title)));

    private static XElement CreateParagraph(string text, bool bold = false, int fontSizeHalfPt = 20, string? colorHex = null)
    {
        var runProps = new List<XElement>
        {
            new(W + "sz", new XAttribute(W + "val", fontSizeHalfPt.ToString()))
        };

        if (bold)
        {
            runProps.Add(new XElement(W + "b"));
        }

        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            runProps.Add(new XElement(W + "color", new XAttribute(W + "val", colorHex)));
        }

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "after", "80"))),
            new XElement(W + "r",
                new XElement(W + "rPr", runProps),
                new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
    }

    private static void WriteZipEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private const string ContentTypesXml =
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""";

    private const string RelsXml =
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""";
}
