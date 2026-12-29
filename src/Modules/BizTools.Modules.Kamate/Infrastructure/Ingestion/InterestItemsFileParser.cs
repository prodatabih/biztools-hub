using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Core.Contracts.Common;

namespace BizTools.Modules.Kamate.Infrastructure.Ingestion;

/// <summary>
/// Parsira XLSX i CSV fajlove sa računima, uplatama i troškovima za kamatni list.
/// Kolone: Tip (RACUN/UPLATA/TROSAK), Broj dokumenta, Datum, Datum dospijeća, Iznos, Vezani račun, Opis.
/// </summary>
public sealed class InterestItemsFileParser
{
    public ParsedInterestImportResult Parse(string fileName, byte[] content)
    {
        if (content.Length == 0)
            throw DomainException.Validation("EMPTY_FILE", "Učitani fajl je prazan.");

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ParseXlsx(content),
            ".csv" or ".txt" => ParseCsv(content),
            _ => throw DomainException.Validation("UNSUPPORTED_FILE_FORMAT", "Podržani formati za uvoz stavki su XLSX i CSV.")
        };
    }

    private static ParsedInterestImportResult ParseXlsx(byte[] content)
    {
        var rows = new List<ParsedInterestImportRow>();
        var warnings = new List<string>();

        using var ms = new MemoryStream(content);
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheets.FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži nijedan radni list.");

        var used = ws.RangeUsed();
        if (used is null)
            return new ParsedInterestImportResult(rows, ["Radni list ne sadrži podatke."]);

        var firstRow = used.FirstRowUsed().RowNumber();
        var lastRow = used.LastRowUsed().RowNumber();

        for (var r = firstRow + 1; r <= lastRow; r++)
        {
            var rawType = ws.Cell(r, 1).GetString().Trim();
            var rawRef = ws.Cell(r, 2).GetString().Trim();
            var rawDate = ReadDateCell(ws.Cell(r, 3));
            var rawDue = ReadDateCell(ws.Cell(r, 4));
            var rawAmount = ReadDecimalCell(ws.Cell(r, 5));
            var rawLinked = ws.Cell(r, 6).GetString().Trim();
            var rawDesc = ws.Cell(r, 7).GetString().Trim();

            if (string.IsNullOrWhiteSpace(rawType) && string.IsNullOrWhiteSpace(rawRef) && rawAmount is null)
                continue;

            var normalizedType = NormalizeRowType(rawType);
            if (normalizedType is null)
            {
                warnings.Add($"Red {r}: nepoznat tip '{rawType}' (očekivano RACUN, UPLATA ili TROSAK) — preskočeno.");
                continue;
            }
            if (rawDate is null)
            {
                warnings.Add($"Red {r}: neispravan datum — preskočeno.");
                continue;
            }
            if (rawAmount is null || rawAmount <= 0m)
            {
                warnings.Add($"Red {r}: iznos mora biti veći od 0 — preskočeno.");
                continue;
            }

            rows.Add(new ParsedInterestImportRow(
                RowType: normalizedType,
                ReferenceNumber: string.IsNullOrWhiteSpace(rawRef) ? $"{normalizedType}-{r}" : rawRef,
                Date: rawDate.Value,
                DueDate: rawDue ?? rawDate.Value,
                Amount: rawAmount.Value,
                LinkedInvoiceNumber: string.IsNullOrWhiteSpace(rawLinked) ? null : rawLinked,
                Description: string.IsNullOrWhiteSpace(rawDesc) ? null : rawDesc));
        }

        return new ParsedInterestImportResult(rows, warnings);
    }

    private static ParsedInterestImportResult ParseCsv(byte[] content)
    {
        var rows = new List<ParsedInterestImportRow>();
        var warnings = new List<string>();

        var text = Encoding.UTF8.GetString(content);
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length <= 1)
            return new ParsedInterestImportResult(rows, ["CSV fajl nema stavki ispod zaglavlja."]);

        var delimiter = lines[0].Contains(';') ? ';' : ',';

        for (var i = 1; i < lines.Length; i++)
        {
            var cols = lines[i].Split(delimiter).Select(c => c.Trim().Trim('"')).ToArray();
            if (cols.Length < 5)
            {
                warnings.Add($"Red {i + 1}: premalo kolona (potrebno najmanje 5) — preskočeno.");
                continue;
            }

            var normalizedType = NormalizeRowType(cols[0]);
            var date = ParseDateString(cols[2]);
            var due = ParseDateString(cols[3]);
            var amount = ParseDecimalString(cols[4]);

            if (normalizedType is null || date is null || amount is null || amount <= 0m)
            {
                warnings.Add($"Red {i + 1}: neispravni podaci (tip, datum ili iznos) — preskočeno.");
                continue;
            }

            var linked = cols.Length > 5 && !string.IsNullOrWhiteSpace(cols[5]) ? cols[5] : null;
            var desc = cols.Length > 6 && !string.IsNullOrWhiteSpace(cols[6]) ? cols[6] : null;

            rows.Add(new ParsedInterestImportRow(
                RowType: normalizedType,
                ReferenceNumber: string.IsNullOrWhiteSpace(cols[1]) ? $"{normalizedType}-{i + 1}" : cols[1],
                Date: date.Value,
                DueDate: due ?? date.Value,
                Amount: amount.Value,
                LinkedInvoiceNumber: linked,
                Description: desc));
        }

        return new ParsedInterestImportResult(rows, warnings);
    }

    private static string? NormalizeRowType(string raw)
    {
        var u = raw.Trim().ToUpperInvariant()
            .Replace("Č", "C").Replace("Ć", "C").Replace("Š", "S").Replace("Ž", "Z").Replace("Đ", "D");
        return u switch
        {
            "RACUN" or "FAKTURA" or "INVOICE" or "R" or "ZADUZENJE" => "RACUN",
            "UPLATA" or "PLACANJE" or "PAYMENT" or "U" or "IZVOD" => "UPLATA",
            "TROSAK" or "EXPENSE" or "T" => "TROSAK",
            _ => null
        };
    }

    private static DateOnly? ReadDateCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.DateTime)
            return DateOnly.FromDateTime(cell.GetDateTime());
        return ParseDateString(cell.GetString());
    }

    private static decimal? ReadDecimalCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.Number)
            return Convert.ToDecimal(cell.GetDouble());
        return ParseDecimalString(cell.GetString());
    }

    private static DateOnly? ParseDateString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        string[] formats = ["dd.MM.yyyy", "d.M.yyyy", "dd.MM.yyyy.", "d.M.yyyy.", "yyyy-MM-dd", "dd/MM/yyyy", "dd.MM.yy"];
        foreach (var fmt in formats)
        {
            if (DateOnly.TryParseExact(s, fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d;
        }
        return DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fallback) ? fallback : null;
    }

    private static decimal? ParseDecimalString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim().Replace(" ", "").Replace("KM", "", StringComparison.OrdinalIgnoreCase).Replace("BAM", "", StringComparison.OrdinalIgnoreCase);
        // Bosanski format: 1.234,56 -> 1234.56
        if (s.Contains(',') && s.Contains('.'))
        {
            if (s.LastIndexOf(',') > s.LastIndexOf('.'))
                s = s.Replace(".", "").Replace(',', '.');
            else
                s = s.Replace(",", "");
        }
        else if (s.Contains(','))
        {
            s = s.Replace(',', '.');
        }
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var val) ? val : null;
    }
}
