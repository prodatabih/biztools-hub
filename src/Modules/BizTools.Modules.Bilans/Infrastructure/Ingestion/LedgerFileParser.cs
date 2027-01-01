using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Core.Contracts.Common;

namespace BizTools.Modules.Bilans.Infrastructure.Ingestion;

/// <summary>
/// Streaming SAX parser analitičkih kartica konta za višemilionske XLSX i CSV fajlove.
/// Koristi DocumentFormat.OpenXml.OpenXmlReader (niska potrošnja memorije, 30x–40x brže od ClosedXML DOM-a),
/// automatski prepoznaje zaglavlje u prvih 10 redova, nazive konta, šifre/nazive/JIB partnera i domaće datume/decimale.
/// </summary>
public sealed partial class LedgerFileParser : ILedgerFileParser
{
    [GeneratedRegex(@"^(?<code>\d{2,20})\s*[-–—:/]\s*(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CombinedAccountRegex();

    [GeneratedRegex(@"^(?<code>[A-Za-z0-9._/-]{1,32})\s*[-–—]\s*(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CombinedPartnerRegex();

    [GeneratedRegex(@"[\s_\-/.]+", RegexOptions.CultureInvariant)]
    private static partial Regex HeaderSeparatorRegex();

    private static readonly HashSet<uint> BuiltInDateNumFmtIds =
    [
        14, 15, 16, 17, 18, 19, 20, 21, 22,
        27, 28, 29, 30, 31, 32, 33, 34, 35, 36,
        45, 46, 47, 50, 51, 52, 53, 54, 55, 56, 57, 58
    ];

    private static readonly string[] AccountHeaderAliases =
    [
        "konto", "sifra konta", "broj konta", "accountcode", "account code", "account", "br konta"
    ];

    public IReadOnlyList<ParsedLedgerRow> Parse(Stream fileStream, string fileName, string delimiter = ";", string decimalSeparator = ",")
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ParseXlsxStreaming(fileStream, decimalSeparator),
            ".csv" or ".txt" or ".tsv" => ParseCsvStreaming(fileStream, delimiter, decimalSeparator),
            _ => throw DomainException.Validation("UNSUPPORTED_LEDGER_FORMAT",
                "Podržani formati kartica konta su XLSX i CSV.")
        };
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseXlsxStreaming(Stream stream, string decimalSeparator)
    {
        if (stream.CanSeek)
            stream.Position = 0;

        using var doc = SpreadsheetDocument.Open(stream, isEditable: false);
        var wbPart = doc.WorkbookPart
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži radnu svesku.");

        var firstSheet = wbPart.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži nijedan radni list.");

        var wsPart = wbPart.GetPartById(firstSheet.Id!.Value!) as WorksheetPart
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Radni list u Excel fajlu nije pronađen.");

        var sharedStrings = ReadSharedStrings(wbPart);
        var dateStyleIndices = ReadDateStyleIndices(wbPart);

        var result = new List<ParsedLedgerRow>(capacity: 4096);
        var headerProbeRows = new List<string[]>(capacity: 10);
        ColIdx? colIdx = null;

        using var reader = OpenXmlReader.Create(wsPart);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement)
                continue;

            var rowCells = ReadRowCells(reader, sharedStrings, dateStyleIndices);
            if (rowCells.Count == 0)
                continue;

            if (colIdx is null)
            {
                var asStrings = MaterializeDenseStrings(rowCells);
                if (LooksLikeHeaderRow(asStrings))
                {
                    colIdx = ResolveHeaders(asStrings);
                    headerProbeRows.Clear();
                    continue;
                }

                headerProbeRows.Add(asStrings);
                if (headerProbeRows.Count >= 10)
                {
                    // Ako prvih 10 redova nema prepoznato zaglavlje, probaj red 0 da baci jasnu validacijsku poruku
                    colIdx = ResolveHeaders(headerProbeRows[0]);
                    for (var i = 1; i < headerProbeRows.Count; i++)
                    {
                        var r = BuildRowFromStrings(headerProbeRows[i], decimalSeparator, colIdx);
                        if (r is not null) result.Add(r);
                    }
                    headerProbeRows.Clear();
                }
                continue;
            }

            var parsed = BuildRowFromXlsxCells(rowCells, decimalSeparator, colIdx);
            if (parsed is not null)
                result.Add(parsed);
        }

        // Fajl sa manje od 10 redova bez eksplicitno detektovanog zaglavlja u petlji
        if (colIdx is null && headerProbeRows.Count >= 2)
        {
            colIdx = ResolveHeaders(headerProbeRows[0]);
            for (var i = 1; i < headerProbeRows.Count; i++)
            {
                var r = BuildRowFromStrings(headerProbeRows[i], decimalSeparator, colIdx);
                if (r is not null) result.Add(r);
            }
        }

        return result;
    }

    private readonly record struct FastCell(string RawValue, bool IsNumeric, bool IsDateStyle);

    private static string[] ReadSharedStrings(WorkbookPart wbPart)
    {
        var sstPart = wbPart.SharedStringTablePart;
        if (sstPart is null)
            return [];

        var list = new List<string>(capacity: 4096);
        using var reader = OpenXmlReader.Create(sstPart);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(SharedStringItem) && reader.IsStartElement)
            {
                var item = (SharedStringItem)reader.LoadCurrentElement()!;
                list.Add(item.InnerText ?? string.Empty);
            }
        }
        return [.. list];
    }

    private static HashSet<uint> ReadDateStyleIndices(WorkbookPart wbPart)
    {
        var dateStyles = new HashSet<uint>();
        var styles = wbPart.WorkbookStylesPart?.Stylesheet;
        if (styles?.CellFormats is null)
            return dateStyles;

        var customDateIds = new HashSet<uint>();
        if (styles.NumberingFormats is not null)
        {
            foreach (var nf in styles.NumberingFormats.Elements<NumberingFormat>())
            {
                if (nf.NumberFormatId?.Value is uint id && IsDateFormatCode(nf.FormatCode?.Value))
                    customDateIds.Add(id);
            }
        }

        uint idx = 0;
        foreach (var cf in styles.CellFormats.Elements<CellFormat>())
        {
            var fmtId = cf.NumberFormatId?.Value ?? 0u;
            if (BuiltInDateNumFmtIds.Contains(fmtId) || customDateIds.Contains(fmtId))
                dateStyles.Add(idx);
            idx++;
        }

        return dateStyles;
    }

    private static bool IsDateFormatCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        var lower = code.ToLowerInvariant();
        if (lower.Contains('#') || lower.Contains("0.00") || lower.Contains("0,00") || lower.Contains('%'))
            return false;
        return lower.Contains("yy") || lower.Contains("dd") || (lower.Contains('d') && lower.Contains('m'));
    }

    private static Dictionary<int, FastCell> ReadRowCells(
        OpenXmlReader reader,
        string[] sharedStrings,
        HashSet<uint> dateStyleIndices)
    {
        var cells = new Dictionary<int, FastCell>(16);
        var fallbackCol = 0;

        if (!reader.ReadFirstChild())
            return cells;

        do
        {
            if (reader.ElementType != typeof(Cell) || !reader.IsStartElement)
                continue;

            var cell = (Cell)reader.LoadCurrentElement()!;
            var colIndex = cell.CellReference?.Value is string cellRef
                ? ParseColumnIndex(cellRef)
                : fallbackCol;
            fallbackCol = colIndex + 1;

            var styleIdx = cell.StyleIndex?.Value;
            var isDateStyle = styleIdx.HasValue && dateStyleIndices.Contains(styleIdx.Value);
            var dataType = cell.DataType?.Value;

            string val;
            bool isNumeric = false;

            if (dataType == CellValues.SharedString)
            {
                val = int.TryParse(cell.CellValue?.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ssIdx)
                      && ssIdx >= 0 && ssIdx < sharedStrings.Length
                    ? sharedStrings[ssIdx]
                    : string.Empty;
            }
            else if (dataType == CellValues.InlineString)
            {
                val = cell.InlineString?.InnerText ?? cell.InnerText ?? string.Empty;
            }
            else if (dataType == CellValues.String || dataType == CellValues.Error)
            {
                val = cell.CellValue?.Text ?? string.Empty;
            }
            else if (dataType == CellValues.Boolean)
            {
                val = cell.CellValue?.Text == "1" ? "true" : "false";
            }
            else
            {
                val = cell.CellValue?.Text ?? string.Empty;
                isNumeric = !string.IsNullOrEmpty(val);
            }

            cells[colIndex] = new FastCell(val, isNumeric, isDateStyle);
        }
        while (reader.ReadNextSibling());

        return cells;
    }

    private static int ParseColumnIndex(string cellRef)
    {
        var col = 0;
        for (var i = 0; i < cellRef.Length; i++)
        {
            var ch = cellRef[i];
            if (ch is >= 'A' and <= 'Z')
                col = col * 26 + (ch - 'A' + 1);
            else if (ch is >= 'a' and <= 'z')
                col = col * 26 + (ch - 'a' + 1);
            else
                break;
        }
        return Math.Max(0, col - 1);
    }

    private static string[] MaterializeDenseStrings(Dictionary<int, FastCell> cells)
    {
        if (cells.Count == 0) return [];
        var maxCol = 0;
        foreach (var k in cells.Keys)
            if (k > maxCol) maxCol = k;

        var arr = new string[maxCol + 1];
        for (var i = 0; i < arr.Length; i++)
            arr[i] = cells.TryGetValue(i, out var c) ? c.RawValue.Trim() : string.Empty;
        return arr;
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseCsvStreaming(Stream stream, string delimiter, string decimalSeparator)
    {
        if (stream.CanSeek)
            stream.Position = 0;

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);

        var probeLines = new List<string>(capacity: 10);
        while (probeLines.Count < 10 && reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                probeLines.Add(line);
        }
        if (probeLines.Count < 2)
            return [];

        var sep = string.IsNullOrEmpty(delimiter) ? ';' : delimiter[0];
        var sampleHeader = probeLines.FirstOrDefault(l => l.Contains(';') || l.Contains('\t') || l.Contains(',')) ?? probeLines[0];
        if (!sampleHeader.Contains(sep))
        {
            if (sampleHeader.Contains(';')) sep = ';';
            else if (sampleHeader.Contains('\t')) sep = '\t';
            else if (sampleHeader.Contains(',')) sep = ',';
        }

        var headerRowIndex = 0;
        for (var r = 0; r < probeLines.Count; r++)
        {
            if (LooksLikeHeaderRow(SplitLine(probeLines[r], sep)))
            {
                headerRowIndex = r;
                break;
            }
        }

        var idx = ResolveHeaders(SplitLine(probeLines[headerRowIndex], sep));
        var result = new List<ParsedLedgerRow>(capacity: 4096);

        for (var i = headerRowIndex + 1; i < probeLines.Count; i++)
        {
            var row = BuildRowFromStrings(SplitLine(probeLines[i], sep), decimalSeparator, idx);
            if (row is not null) result.Add(row);
        }

        while (reader.ReadLine() is { } nextLine)
        {
            if (string.IsNullOrWhiteSpace(nextLine)) continue;
            var row = BuildRowFromStrings(SplitLine(nextLine, sep), decimalSeparator, idx);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private static bool LooksLikeHeaderRow(IReadOnlyList<string> headers) =>
        headers.Any(h => AccountHeaderAliases.Contains(Normalize(h)));

    private sealed record ColIdx(
        int Account, int AccountName, int PostDate, int DocDate, int DueDate, int DocNum,
        int PartnerId, int PartnerName, int Desc, int Debit, int Credit, int Balance,
        int CostCenter, int ProfitCenter, int ProjectCode);

    private static ColIdx ResolveHeaders(IReadOnlyList<string> headers)
    {
        int Find(HashSet<int> exclude, string[] exactAliases, string[]? containsAliases = null, string[]? rejectContains = null)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                if (exclude.Contains(i)) continue;
                var h = Normalize(headers[i]);
                if (exactAliases.Contains(h)) return i;
            }

            if (containsAliases is { Length: > 0 })
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    if (exclude.Contains(i)) continue;
                    var h = Normalize(headers[i]);
                    if (rejectContains is not null && rejectContains.Any(r => h.Contains(r, StringComparison.Ordinal)))
                        continue;
                    if (containsAliases.Any(a => a.Length >= 4 && h.Contains(a, StringComparison.Ordinal)))
                        return i;
                }
            }
            return -1;
        }

        var used = new HashSet<int>();
        int Claim(int index)
        {
            if (index >= 0) used.Add(index);
            return index;
        }

        var acc = Claim(Find(
            used,
            AccountHeaderAliases,
            containsAliases: ["sifra konta", "broj konta", "accountcode", "account code"],
            rejectContains: ["naziv", "ime", "opis"]));

        if (acc < 0)
            throw DomainException.Validation("LEDGER_MISSING_ACCOUNT", "Kartica konta mora sadržavati kolonu 'Konto'.");

        var accName = Claim(Find(
            used,
            [
                "naziv konta", "nazivkonta", "ime konta", "opis konta", "konto naziv", "kontonaziv",
                "naziv racuna", "accountname", "account name", "naziv konta analitike"
            ],
            containsAliases: ["naziv konta", "nazivkonta", "ime konta", "accountname", "account name", "opis konta", "naziv racuna", "konto naziv", "kontonaziv"]));

        var postDate = Claim(Find(
            used,
            ["datum knjizenja", "postingdate", "posting date", "datum", "dat knjizenja"],
            containsAliases: ["datum knjizenja", "postingdate", "posting date"]));
        if (postDate < 0)
            postDate = Claim(Find(used, [], containsAliases: ["datum"], rejectContains: ["valut", "dospijec", "dokument"]));

        var docDate = Claim(Find(
            used,
            ["datum dokumenta", "documentdate", "doc date", "dat dokumenta", "datum racuna"],
            containsAliases: ["datum dokumenta", "documentdate", "doc date", "datum racuna"]));

        var dueDate = Claim(Find(
            used,
            ["datum valute", "valuta", "duedate", "due date", "dospijece", "datum dospijeca", "rok placanja"],
            containsAliases: ["datum valute", "duedate", "due date", "dospijec", "valut"]));

        var docNum = Claim(Find(
            used,
            ["broj naloga", "nalog", "temeljnica", "dokument", "broj dokumenta", "docnumber", "doc number", "br naloga", "br dokumenta"],
            containsAliases: ["broj naloga", "temeljnica", "broj dokumenta", "docnumber", "doc number", "nalog", "dokument"]));

        var partnerId = Claim(Find(
            used,
            [
                "partner id", "partnerid", "jib partnera", "jib", "id broj", "pib",
                "sifra partnera", "sifra komitenta", "sifra kupca", "sifra dobavljaca", "sifra analitike",
                "partner sifra", "komitent sifra", "analitika sifra", "sifra subjekta", "subjekt sifra",
                "sifra poslovnog partnera", "jib komitenta"
            ],
            containsAliases: ["jib", "pib", "id broj", "sifra partner", "sifra komitent", "sifra analitik", "sifra kupc", "sifra dobavljac", "partner id"]));

        var partnerName = Claim(Find(
            used,
            [
                "partner", "naziv partnera", "partner name", "partnername", "komitent", "naziv komitenta",
                "kupac", "dobavljac", "kupac dobavljac", "naziv kupca", "naziv dobavljaca",
                "analitika", "naziv analitike", "subjekt", "naziv subjekta", "poslovni partner", "ime partnera"
            ],
            containsAliases: ["partner", "komitent", "kupac", "dobavljac", "analitika", "subjekt"],
            rejectContains: ["sifra", "jib", "pib", "id"]));

        // Ako kolona za naziv konta još nije nađena, a postoji samostalna kolona "Naziv" odmah uz Konto (i nije partner), prepoznaj je kao Naziv konta!
        if (accName < 0)
        {
            var plainNaziv = Find(used, ["naziv", "ime racuna", "naziv stavke konta"]);
            if (plainNaziv >= 0 && Math.Abs(plainNaziv - acc) <= 2)
                accName = Claim(plainNaziv);
        }

        var desc = Claim(Find(
            used,
            ["opis", "opis knjizenja", "description", "napomena", "tekst", "svrha", "opis stavke"],
            containsAliases: ["opis", "description", "napomena", "tekst"]));

        var debit = Claim(Find(used, ["duguje", "debit", "dugovni", "iznos duguje", "promet duguje"], containsAliases: ["duguje", "debit"]));
        var credit = Claim(Find(used, ["potrazuje", "credit", "potrazni", "iznos potrazuje", "promet potrazuje"], containsAliases: ["potrazuje", "credit"]));
        var balance = Claim(Find(used, ["saldo", "balance", "runningbalance", "stanje"], containsAliases: ["saldo", "balance"]));

        var costCenter = Claim(Find(
            used,
            ["mjesto troska", "mesto troska", "mt", "troskovni centar", "cost center", "costcenter", "org jedinica", "sektor"],
            containsAliases: ["mjesto troska", "mesto troska", "troskovni", "cost center", "costcenter", "org jedinica"]));

        var profitCenter = Claim(Find(
            used,
            ["profitni centar", "pc", "poslovna jedinica", "pj", "poslovnica", "profit center", "profitcenter"],
            containsAliases: ["profitni", "poslovna jedinica", "poslovnica", "profit center", "profitcenter"]));

        var projectCode = Claim(Find(
            used,
            ["projekat", "project", "project code", "sifra projekta"],
            containsAliases: ["projekat", "project"]));

        return new ColIdx(
            Account: acc,
            AccountName: accName,
            PostDate: postDate,
            DocDate: docDate,
            DueDate: dueDate,
            DocNum: docNum,
            PartnerId: partnerId,
            PartnerName: partnerName,
            Desc: desc,
            Debit: debit,
            Credit: credit,
            Balance: balance,
            CostCenter: costCenter,
            ProfitCenter: profitCenter,
            ProjectCode: projectCode);
    }

    private static ParsedLedgerRow? BuildRowFromXlsxCells(Dictionary<int, FastCell> cells, string decimalSeparator, ColIdx idx)
    {
        string GetStr(int i) => i >= 0 && cells.TryGetValue(i, out var c) ? c.RawValue.Trim() : string.Empty;

        decimal GetDec(int i)
        {
            if (i < 0 || !cells.TryGetValue(i, out var c) || string.IsNullOrEmpty(c.RawValue))
                return 0m;
            if (c.IsNumeric && double.TryParse(c.RawValue, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d))
                return Math.Round((decimal)d, 2);
            return TrialBalanceFileParser.ParseDecimal(c.RawValue, decimalSeparator);
        }

        DateOnly? GetDate(int i)
        {
            if (i < 0 || !cells.TryGetValue(i, out var c) || string.IsNullOrEmpty(c.RawValue))
                return null;
            if ((c.IsDateStyle || c.IsNumeric) &&
                double.TryParse(c.RawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) &&
                serial is >= 20000 and <= 90000)
            {
                try { return DateOnly.FromDateTime(DateTime.FromOADate(serial)); }
                catch { }
            }
            return ParseFlexibleDate(c.RawValue);
        }

        return BuildRowCore(GetStr, GetDec, GetDate, idx);
    }

    private static ParsedLedgerRow? BuildRowFromStrings(IReadOnlyList<string> cols, string decimalSeparator, ColIdx idx)
    {
        string GetStr(int c) => c >= 0 && c < cols.Count ? cols[c].Trim() : string.Empty;
        decimal GetDec(int c) => c >= 0 && c < cols.Count ? TrialBalanceFileParser.ParseDecimal(cols[c], decimalSeparator) : 0m;
        DateOnly? GetDate(int c) => c >= 0 && c < cols.Count ? ParseFlexibleDate(cols[c]) : null;
        return BuildRowCore(GetStr, GetDec, GetDate, idx);
    }

    private static ParsedLedgerRow? BuildRowCore(Func<int, string> getStr, Func<int, decimal> getDec, Func<int, DateOnly?> getDate, ColIdx idx)
    {
        var rawAcc = getStr(idx.Account);
        if (string.IsNullOrWhiteSpace(rawAcc) ||
            rawAcc.StartsWith("UKUPNO", StringComparison.OrdinalIgnoreCase) ||
            rawAcc.StartsWith("ZBI", StringComparison.OrdinalIgnoreCase))
            return null;

        var acc = rawAcc.Trim();
        var accName = idx.AccountName >= 0 ? CleanOpt(getStr(idx.AccountName), 200) : null;

        var accMatch = CombinedAccountRegex().Match(acc);
        if (accMatch.Success)
        {
            acc = accMatch.Groups["code"].Value.Trim();
            accName ??= CleanOpt(accMatch.Groups["name"].Value, 200);
        }

        if (string.IsNullOrWhiteSpace(acc))
            return null;
        if (acc.Length > 32)
            acc = acc[..32];

        var postDate = getDate(idx.PostDate) ?? DateOnly.FromDateTime(DateTime.Today);
        var debit = getDec(idx.Debit);
        var credit = getDec(idx.Credit);
        var bal = idx.Balance >= 0 ? getDec(idx.Balance) : 0m;

        var partnerId = idx.PartnerId >= 0 ? CleanPartnerToken(getStr(idx.PartnerId), 64) : null;
        var partnerName = idx.PartnerName >= 0 ? CleanPartnerToken(getStr(idx.PartnerName), 200) : null;

        if (partnerId is null && partnerName is not null)
        {
            var pm = CombinedPartnerRegex().Match(partnerName);
            if (pm.Success && pm.Groups["code"].Value.Any(char.IsDigit))
            {
                partnerId = CleanPartnerToken(pm.Groups["code"].Value, 64);
                partnerName = CleanPartnerToken(pm.Groups["name"].Value, 200) ?? partnerName;
            }
        }

        return new ParsedLedgerRow(
            acc,
            postDate,
            getDate(idx.DocDate),
            getDate(idx.DueDate),
            Truncate(getStr(idx.DocNum), 80),
            partnerId,
            partnerName,
            Truncate(getStr(idx.Desc), 500),
            debit,
            credit,
            bal,
            idx.CostCenter >= 0 ? CleanOpt(getStr(idx.CostCenter), 64) : null,
            idx.ProfitCenter >= 0 ? CleanOpt(getStr(idx.ProfitCenter), 64) : null,
            idx.ProjectCode >= 0 ? CleanOpt(getStr(idx.ProjectCode), 64) : null,
            accName);
    }

    private static string Truncate(string s, int maxLen)
    {
        var t = s?.Trim() ?? string.Empty;
        return t.Length > maxLen ? t[..maxLen] : t;
    }

    private static string? CleanOpt(string s, int maxLen)
    {
        var t = s?.Trim();
        if (string.IsNullOrWhiteSpace(t)) return null;
        return t.Length > maxLen ? t[..maxLen] : t;
    }

    private static string? CleanPartnerToken(string s, int maxLen)
    {
        var t = s?.Trim();
        if (string.IsNullOrWhiteSpace(t)) return null;
        if (t is "-" or "—" or "–" or "0" or "00" or "000" or "N/A" or "n/a" or "null")
            return null;
        return t.Length > maxLen ? t[..maxLen] : t;
    }

    private static DateOnly? ParseFlexibleDate(string raw)
    {
        var s = raw?.Trim().TrimEnd('.') ?? string.Empty;
        if (string.IsNullOrEmpty(s)) return null;

        string[] formats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-ddTHH:mm:ss"];
        if (DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;

        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return DateOnly.FromDateTime(dt);

        return null;
    }

    private static List<string> SplitLine(string line, char sep)
    {
        var cols = new List<string>(16);
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"') inQuotes = !inQuotes;
            else if (c == sep && !inQuotes) { cols.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cols.Add(sb.ToString());
        return cols;
    }

    private static string Normalize(string input)
    {
        var s = input.Trim().ToLowerInvariant()
            .Replace("č", "c").Replace("ć", "c").Replace("š", "s").Replace("ž", "z").Replace("đ", "d");
        return HeaderSeparatorRegex().Replace(s, " ").Trim();
    }
}
