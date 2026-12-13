using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MyLifeHub.Application.Modules.Finance;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MyLifeHub.Infrastructure.Finance;

/// <summary>
/// FR-FIN-01, FR-FIN-03, FR-FIN-08 ve NFR-GUV-02:
/// CSV, Excel (.xlsx) ve metin katmanlı banka PDF ekstrelerini ayrıştırır, satır bazında doğrular ve kategori önerir.
/// </summary>
public sealed partial class StatementParserService : IStatementParserService
{
    private const long MaxFileSizeBytes = 20L * 1024 * 1024;
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly string[] DateFormats =
    [
        "dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "MM/dd/yyyy"
    ];

    public async Task<StatementPreviewResult> ParseAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        string accountName,
        CancellationToken cancellationToken = default)
    {
        var cleanAccount = string.IsNullOrWhiteSpace(accountName) ? "Varsayılan Hesap" : accountName.Trim();

        if (fileSizeBytes <= 0 || fileSizeBytes > MaxFileSizeBytes)
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, string.Empty, false, [], [],
                "Ekstre dosyası 0 ile 20 MB arasında olmalıdır (NFR-GUV-02).");
        }

        var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
        if (ext is not ".csv" and not ".xlsx" and not ".pdf")
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, string.Empty, false, [], [],
                "Yalnızca .csv, .xlsx veya metin katmanlı .pdf ekstre dosyaları desteklenir.");
        }

        using var ms = new MemoryStream();
        await fileStream.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();

        if (bytes.Length < 4)
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, string.Empty, false, [], [],
                "Geçersiz veya boş ekstre dosyası.");
        }

        // NFR-GUV-02: İmza kontrolü
        if (ext == ".pdf" && !(bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46))
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, string.Empty, false, [], [],
                "Dosya içeriği geçerli bir PDF imzası (%PDF) taşımıyor.");
        }

        if (ext == ".xlsx" && !(bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04))
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, string.Empty, false, [], [],
                "Dosya içeriği geçerli bir Excel (.xlsx) imzası taşımıyor.");
        }

        var fileHash = Convert.ToHexString(SHA256.HashData(bytes));
        var validRows = new List<ParsedStatementRowDto>();
        var invalidRows = new List<InvalidStatementRowDto>();

        try
        {
            switch (ext)
            {
                case ".csv":
                    ParseDelimitedRows(DecodeText(bytes), validRows, invalidRows);
                    break;
                case ".xlsx":
                    ParseXlsxRows(bytes, validRows, invalidRows);
                    break;
                case ".pdf":
                    ParsePdfRows(bytes, validRows, invalidRows);
                    break;
            }
        }
        catch (Exception)
        {
            return new StatementPreviewResult(false, fileName, cleanAccount, fileHash, false, [], [],
                "Ekstre dosyası okunamadı. Lütfen şablon formatını kontrol edin.");
        }

        return new StatementPreviewResult(true, Path.GetFileName(fileName), cleanAccount, fileHash, false, validRows, invalidRows);
    }

    public static string SuggestCategory(string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return "Diğer";

        var d = description.ToLower(new CultureInfo("tr-TR"));
        if (d.Contains("migros") || d.Contains("bim") || d.Contains("a101") || d.Contains("şok") || d.Contains("sok") || d.Contains("carrefour") || d.Contains("market"))
            return "Market";
        if (d.Contains("udemy") || d.Contains("coursera") || d.Contains("üniversite") || d.Contains("universite") || d.Contains("kitap") || d.Contains("kurs") || d.Contains("eğitim") || d.Contains("egitim") || d.Contains("okul"))
            return "Eğitim";
        if (d.Contains("shell") || d.Contains("opet") || d.Contains("petrol") || d.Contains("uber") || d.Contains("bitaksi") || d.Contains("ego") || d.Contains("iett") || d.Contains("thy") || d.Contains("pegasus") || d.Contains("ulaşım") || d.Contains("ulasim") || d.Contains("otobüs"))
            return "Ulaşım";
        if (d.Contains("netflix") || d.Contains("spotify") || d.Contains("youtube") || d.Contains("icloud") || d.Contains("google one") || d.Contains("bulut") || d.Contains("üyelik") || d.Contains("uyelik") || d.Contains("video") || d.Contains("amazon prime"))
            return "Üyelikler";
        if (d.Contains("eczane") || d.Contains("hastane") || d.Contains("klinik") || d.Contains("sağlık") || d.Contains("saglik"))
            return "Sağlık";
        if (d.Contains("elektrik") || d.Contains("doğalgaz") || d.Contains("dogalgaz") || d.Contains("su fatur") || d.Contains("turkcell") || d.Contains("vodafone") || d.Contains("türk telekom") || d.Contains("fatura"))
            return "Faturalar";
        if (d.Contains("restoran") || d.Contains("kahve") || d.Contains("kafe") || d.Contains("starbucks") || d.Contains("yemek"))
            return "Yeme-İçme";

        return "Diğer";
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        var utf8 = new UTF8Encoding(false, true);
        try
        {
            return utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding("iso-8859-9").GetString(bytes);
        }
    }

    private static void ParseDelimitedRows(string text, List<ParsedStatementRowDto> valid, List<InvalidStatementRowDto> invalid)
    {
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        char? detectedDelimiter = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(rawLine)) continue;

            var rowNum = i + 1;
            detectedDelimiter ??= DetectDelimiter(rawLine);
            var cols = SplitCsvLine(rawLine, detectedDelimiter.Value);

            if (rowNum == 1 && IsHeaderRow(cols))
            {
                continue;
            }

            ValidateAndAddColumns(rowNum, rawLine, cols, valid, invalid);
        }
    }

    private static void ParseXlsxRows(byte[] bytes, List<ParsedStatementRowDto> valid, List<InvalidStatementRowDto> invalid)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

        var sharedStrings = new List<string>();
        var ssEntry = archive.GetEntry("xl/sharedStrings.xml");
        if (ssEntry is not null)
        {
            using var ssStream = ssEntry.Open();
            var ssDoc = XDocument.Load(ssStream);
            foreach (var si in ssDoc.Descendants(MainNs + "si"))
            {
                sharedStrings.Add(string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value)));
            }
        }

        var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml")
            ?? archive.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)
                                                 && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Excel içinde çalışma sayfası bulunamadı.");

        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        var rows = sheetDoc.Descendants(MainNs + "row").ToList();

        foreach (var row in rows)
        {
            var rowAttr = row.Attribute("r")?.Value;
            var rowNum = int.TryParse(rowAttr, out var parsedRowNum) ? parsedRowNum : (rows.IndexOf(row) + 1);

            var cols = ReadXlsxRowCells(row, sharedStrings);
            if (cols.All(string.IsNullOrWhiteSpace)) continue;
            if (rowNum == 1 && IsHeaderRow(cols)) continue;

            var rawDisplay = string.Join(" | ", cols);
            ValidateAndAddColumns(rowNum, rawDisplay, cols, valid, invalid);
        }
    }

    private static List<string> ReadXlsxRowCells(XElement row, List<string> sharedStrings)
    {
        var cellValues = new SortedDictionary<int, string>();
        var fallbackIndex = 0;

        foreach (var cell in row.Elements(MainNs + "c"))
        {
            var cellRef = cell.Attribute("r")?.Value;
            var colIndex = string.IsNullOrWhiteSpace(cellRef) ? fallbackIndex : ParseColumnIndex(cellRef);
            fallbackIndex = colIndex + 1;

            var type = cell.Attribute("t")?.Value;
            string val = string.Empty;

            if (type == "s")
            {
                var idxText = cell.Element(MainNs + "v")?.Value;
                if (int.TryParse(idxText, out var idx) && idx >= 0 && idx < sharedStrings.Count)
                    val = sharedStrings[idx];
            }
            else if (type == "inlineStr")
            {
                val = string.Concat(cell.Descendants(MainNs + "t").Select(t => t.Value));
            }
            else
            {
                val = cell.Element(MainNs + "v")?.Value ?? string.Empty;
            }

            cellValues[colIndex] = val.Trim();
        }

        if (cellValues.Count == 0) return [];
        var maxIdx = cellValues.Keys.Max();
        var result = new List<string>(maxIdx + 1);
        for (var i = 0; i <= maxIdx; i++)
        {
            result.Add(cellValues.TryGetValue(i, out var v) ? v : string.Empty);
        }
        return result;
    }

    private static int ParseColumnIndex(string cellRef)
    {
        var idx = 0;
        foreach (var ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            idx = idx * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(0, idx - 1);
    }

    private static void ParsePdfRows(byte[] bytes, List<ParsedStatementRowDto> valid, List<InvalidStatementRowDto> invalid)
    {
        using var doc = PdfDocument.Open(bytes);
        var lineNumber = 0;

        foreach (var page in doc.GetPages())
        {
            var words = page.GetWords().ToList();
            var lines = GroupWordsIntoLines(words);

            foreach (var line in lines)
            {
                lineNumber++;
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                // Banka PDF ekstre satır deseni: <Tarih> <Açıklama> <Tutar> [<ParaBirimi>] [İade]
                var match = PdfBankLineRegex().Match(trimmed);
                if (!match.Success)
                {
                    // Başlık/altbilgi/toplam satırlarını yok say; açıkça tarihle başlamaya çalışıp bozuk olan satırları bildir
                    if (LooksLikeCorruptDatedRow(trimmed))
                    {
                        invalid.Add(new InvalidStatementRowDto(lineNumber, trimmed, "PDF satırındaki tarih veya tutar biçimi geçersiz."));
                    }
                    continue;
                }

                var dateStr = match.Groups["date"].Value.Trim();
                var desc = match.Groups["desc"].Value.Trim();
                var amountStr = match.Groups["amount"].Value.Trim();
                var currency = NormalizeCurrency(match.Groups["currency"].Value);
                var kindHint = match.Groups["kind"].Value;

                if (!TryParseDate(dateStr, out var txDate))
                {
                    invalid.Add(new InvalidStatementRowDto(lineNumber, trimmed, $"Geçersiz işlem tarihi: '{dateStr}'"));
                    continue;
                }

                if (!TryParseAmount(amountStr, out var rawAmount))
                {
                    invalid.Add(new InvalidStatementRowDto(lineNumber, trimmed, $"Geçersiz tutar: '{amountStr}'"));
                    continue;
                }

                var isRefund = rawAmount < 0 && !trimmed.Contains("Harcama", StringComparison.OrdinalIgnoreCase)
                    ? kindHint.Contains("iade", StringComparison.OrdinalIgnoreCase) || desc.Contains("iade", StringComparison.OrdinalIgnoreCase)
                    : kindHint.Contains("iade", StringComparison.OrdinalIgnoreCase)
                      || desc.Contains("iade", StringComparison.OrdinalIgnoreCase)
                      || trimmed.Contains("+", StringComparison.Ordinal);

                // Banka PDF'inde harcamalar genelde "-450,00 TL" veya "450,00 TL", iadeler "+200,00 TL" veya "(İade)" yazılır
                if (amountStr.StartsWith('+') || trimmed.Contains("İade", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("Iade", StringComparison.OrdinalIgnoreCase))
                {
                    isRefund = true;
                }
                else if (amountStr.StartsWith('-'))
                {
                    isRefund = false;
                }

                var absAmount = Math.Abs(rawAmount);
                if (absAmount <= 0)
                {
                    invalid.Add(new InvalidStatementRowDto(lineNumber, trimmed, "Tutar sıfırdan büyük olmalıdır."));
                    continue;
                }

                var category = SuggestCategory(desc);
                var fingerprint = ComputeFingerprint(txDate, desc, absAmount, currency, isRefund);
                valid.Add(new ParsedStatementRowDto(lineNumber, txDate, desc, absAmount, currency, category, isRefund, fingerprint));
            }
        }
    }

    private static List<string> GroupWordsIntoLines(List<Word> words)
    {
        var lines = new List<(double BaselineY, List<Word> Words)>();
        foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var y = word.BoundingBox.Bottom;
            var existing = lines.FirstOrDefault(l => Math.Abs(l.BaselineY - y) <= 3.5);
            if (existing.Words is not null)
                existing.Words.Add(word);
            else
                lines.Add((y, [word]));
        }

        return lines
            .OrderByDescending(l => l.BaselineY)
            .Select(l => string.Join(' ', l.Words.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)))
            .ToList();
    }

    private static bool LooksLikeCorruptDatedRow(string line)
    {
        return Regex.IsMatch(line, @"^\d{1,2}[./-]\d{1,2}[./-]\d{2,4}\b")
            || Regex.IsMatch(line, @"^\d{4}[./-]\d{1,2}[./-]\d{1,2}\b");
    }

    private static void ValidateAndAddColumns(
        int rowNumber,
        string rawLine,
        List<string> cols,
        List<ParsedStatementRowDto> valid,
        List<InvalidStatementRowDto> invalid)
    {
        if (cols.Count < 3)
        {
            invalid.Add(new InvalidStatementRowDto(rowNumber, rawLine, "Eksik sütun: En az Tarih, Açıklama ve Tutar bekleniyor."));
            return;
        }

        var dateRaw = cols[0].Trim();
        var desc = cols[1].Trim();
        var amountRaw = cols[2].Trim();
        var currencyRaw = cols.Count >= 4 ? cols[3].Trim() : "TRY";
        var typeOrCategoryRaw = cols.Count >= 5 ? cols[4].Trim() : string.Empty;

        if (!TryParseDate(dateRaw, out var txDate))
        {
            invalid.Add(new InvalidStatementRowDto(rowNumber, rawLine, $"Geçersiz tarih değeri: '{dateRaw}'"));
            return;
        }

        if (string.IsNullOrWhiteSpace(desc))
        {
            invalid.Add(new InvalidStatementRowDto(rowNumber, rawLine, "İşlem açıklaması boş olamaz."));
            return;
        }

        if (!TryParseAmount(amountRaw, out var parsedAmount) || parsedAmount == 0)
        {
            invalid.Add(new InvalidStatementRowDto(rowNumber, rawLine, $"Geçersiz tutar değeri: '{amountRaw}'"));
            return;
        }

        var currency = NormalizeCurrency(currencyRaw);
        var isRefund = parsedAmount < 0
            || typeOrCategoryRaw.Contains("iade", StringComparison.OrdinalIgnoreCase)
            || desc.Contains("iade", StringComparison.OrdinalIgnoreCase);

        var absAmount = Math.Abs(parsedAmount);
        var category = SuggestCategory(desc);
        var fingerprint = ComputeFingerprint(txDate, desc, absAmount, currency, isRefund);

        valid.Add(new ParsedStatementRowDto(rowNumber, txDate, desc, absAmount, currency, category, isRefund, fingerprint));
    }

    private static bool TryParseDate(string input, out DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            date = default;
            return false;
        }

        if (DateOnly.TryParseExact(input.Trim(), DateFormats, new CultureInfo("tr-TR"), DateTimeStyles.None, out date))
            return true;

        // Excel seri tarih numarası (ör. 46349 -> 2026-11-23)
        if (double.TryParse(input.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var serial) && serial is >= 20000 and <= 80000)
        {
            var dt = DateTime.FromOADate(serial);
            date = DateOnly.FromDateTime(dt);
            return true;
        }

        return false;
    }

    private static bool TryParseAmount(string input, out decimal amount)
    {
        amount = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var cleaned = input.Trim()
            .Replace("₺", string.Empty)
            .Replace("TL", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("TRY", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("USD", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$", string.Empty)
            .Replace("€", string.Empty)
            .Trim();

        // Türkçe sayı biçimi (1.234,56) vs nokta ondalık (1234.56)
        if (cleaned.Contains(',') && cleaned.Contains('.'))
        {
            if (cleaned.LastIndexOf(',') > cleaned.LastIndexOf('.'))
                cleaned = cleaned.Replace(".", string.Empty).Replace(',', '.');
            else
                cleaned = cleaned.Replace(",", string.Empty);
        }
        else if (cleaned.Contains(','))
        {
            cleaned = cleaned.Replace(',', '.');
        }

        return decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static string NormalizeCurrency(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "TRY";
        var up = raw.Trim().ToUpperInvariant();
        return up switch
        {
            "TL" or "₺" or "TRY" => "TRY",
            "$" or "USD" => "USD",
            "€" or "EUR" => "EUR",
            _ => up.Length > 10 ? "TRY" : up
        };
    }

    private static char DetectDelimiter(string line)
    {
        var semi = line.Count(c => c == ';');
        var comma = line.Count(c => c == ',');
        var tab = line.Count(c => c == '\t');
        if (semi >= comma && semi >= tab && semi > 0) return ';';
        if (tab >= comma && tab > 0) return '\t';
        return ',';
    }

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == delimiter && !inQuotes)
            {
                list.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }

        list.Add(sb.ToString().Trim());
        return list;
    }

    private static bool IsHeaderRow(List<string> cols)
    {
        if (cols.Count == 0) return false;
        var first = cols[0].ToLower(new CultureInfo("tr-TR"));
        return first.Contains("tarih") || first.Contains("date");
    }

    public static string ComputeFingerprint(DateOnly date, string description, decimal amount, string currency, bool isRefund)
    {
        var raw = $"{date:yyyy-MM-dd}|{description.Trim().ToUpperInvariant()}|{amount:0.00}|{currency.ToUpperInvariant()}|{(isRefund ? 'R' : 'E')}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    [GeneratedRegex(@"^(?<date>\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\d{4}-\d{2}-\d{2})\s+(?<desc>.+?)\s+(?<amount>[+\-]?\d[\d.,]*)\s*(?<currency>TL|TRY|USD|EUR|₺|\$|€)?(?:\s+(?<kind>İade|Iade|Harcama))?$", RegexOptions.IgnoreCase)]
    private static partial Regex PdfBankLineRegex();
}
