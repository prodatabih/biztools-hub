using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Core.Contracts.Common;

namespace BizTools.Modules.Bilans.Infrastructure.Ingestion;

/// <summary>
/// Parser analitičkih kartica konta za XLSX i CSV fajlove (podržava dd.MM.yyyy, ISO datume, BH decimale,
/// automatsko prepoznavanje naziva konta, šifre/naziva/JIB-a partnera i zaglavlja u prvih 10 redova).
/// </summary>
public sealed partial class LedgerFileParser : ILedgerFileParser
{
    [GeneratedRegex(@"^(?<code>\d{2,20})\s*[-–—:/]\s*(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CombinedAccountRegex();

    [GeneratedRegex(@"^(?<code>[A-Za-z0-9._/-]{1,32})\s*[-–—]\s*(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CombinedPartnerRegex();

    private static readonly string[] AccountHeaderAliases =
    [
        "konto", "sifra konta", "broj konta", "accountcode", "account_code", "account code", "account", "br konta", "br. konta"
    ];

    public IReadOnlyList<ParsedLedgerRow> Parse(Stream fileStream, string fileName, string delimiter = ";", string decimalSeparator = ",")
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ParseXlsx(fileStream, decimalSeparator),
            ".csv" or ".txt" or ".tsv" => ParseCsv(fileStream, delimiter, decimalSeparator),
            _ => throw DomainException.Validation("UNSUPPORTED_LEDGER_FORMAT",
                "Podržani formati kartica konta su XLSX i CSV.")
        };
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseXlsx(Stream stream, string decimalSeparator)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži nijedan radni list.");

        var range = ws.RangeUsed();
        if (range is null) return [];

        var allRows = range.Rows().ToList();
        if (allRows.Count < 2) return [];

        // Pronađi red zaglavlja u prvih 10 redova (ako ERP izvoz ima naslovne redove iznad tabele)
        var headerRowIndex = FindHeaderRowIndex(
            allRows.Take(10).Select(r => r.Cells().Select(c => c.GetString()).ToList()).ToList());

        var idx = ResolveHeaders(allRows[headerRowIndex].Cells().Select(c => c.GetString()).ToList());
        var result = new List<ParsedLedgerRow>();

        for (var r = headerRowIndex + 1; r < allRows.Count; r++)
        {
            var cells = allRows[r].Cells().ToList();
            string GetStr(int i) => i >= 0 && i < cells.Count ? cells[i].GetFormattedString().Trim() : string.Empty;
            decimal GetDec(int i)
            {
                if (i < 0 || i >= cells.Count) return 0m;
                var cell = cells[i];
                if (cell.DataType == XLDataType.Number) return Math.Round((decimal)cell.GetDouble(), 2);
                return TrialBalanceFileParser.ParseDecimal(cell.GetFormattedString(), decimalSeparator);
            }
            DateOnly? GetDate(int i)
            {
                if (i < 0 || i >= cells.Count) return null;
                var cell = cells[i];
                if (cell.DataType == XLDataType.DateTime) return DateOnly.FromDateTime(cell.GetDateTime());
                return ParseFlexibleDate(cell.GetFormattedString());
            }

            var row = BuildRow(GetStr, GetDec, GetDate, idx);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseCsv(Stream stream, string delimiter, string decimalSeparator)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
        }
        if (lines.Count < 2) return [];

        var sep = string.IsNullOrEmpty(delimiter) ? ';' : delimiter[0];
        var sampleHeader = lines.Take(10).FirstOrDefault(l => l.Contains(';') || l.Contains('\t') || l.Contains(',')) ?? lines[0];
        if (!sampleHeader.Contains(sep))
        {
            if (sampleHeader.Contains(';')) sep = ';';
            else if (sampleHeader.Contains('\t')) sep = '\t';
            else if (sampleHeader.Contains(',')) sep = ',';
        }

        var headerRowIndex = FindHeaderRowIndex(
            lines.Take(10).Select(l => SplitLine(l, sep)).ToList());

        var idx = ResolveHeaders(SplitLine(lines[headerRowIndex], sep));
        var result = new List<ParsedLedgerRow>();

        for (var i = headerRowIndex + 1; i < lines.Count; i++)
        {
            var cols = SplitLine(lines[i], sep);
            string GetStr(int c) => c >= 0 && c < cols.Count ? cols[c].Trim() : string.Empty;
            decimal GetDec(int c) => c >= 0 && c < cols.Count ? TrialBalanceFileParser.ParseDecimal(cols[c], decimalSeparator) : 0m;
            DateOnly? GetDate(int c) => c >= 0 && c < cols.Count ? ParseFlexibleDate(cols[c]) : null;

            var row = BuildRow(GetStr, GetDec, GetDate, idx);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private static int FindHeaderRowIndex(List<List<string>> candidateRows)
    {
        for (var r = 0; r < candidateRows.Count; r++)
        {
            var headers = candidateRows[r];
            if (headers.Any(h => AccountHeaderAliases.Contains(Normalize(h))))
                return r;
        }
        return 0;
    }

    private sealed record ColIdx(
        int Account, int AccountName, int PostDate, int DocDate, int DueDate, int DocNum,
        int PartnerId, int PartnerName, int Desc, int Debit, int Credit, int Balance,
        int CostCenter, int ProfitCenter, int ProjectCode);

    private static ColIdx ResolveHeaders(List<string> headers)
    {
        int Find(HashSet<int>? exclude, string[] exactAliases, string[]? containsAliases = null, string[]? rejectContains = null)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                if (exclude is not null && exclude.Contains(i)) continue;
                var h = Normalize(headers[i]);
                if (exactAliases.Contains(h)) return i;
            }

            if (containsAliases is { Length: > 0 })
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    if (exclude is not null && exclude.Contains(i)) continue;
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
            containsAliases: ["sifra konta", "broj konta", "accountcode", "account_code"],
            rejectContains: ["naziv", "ime", "opis"]));

        if (acc < 0)
            throw DomainException.Validation("LEDGER_MISSING_ACCOUNT", "Kartica konta mora sadržavati kolonu 'Konto'.");

        var accName = Claim(Find(
            used,
            ["naziv konta", "ime konta", "opis konta", "konto naziv", "naziv racuna", "accountname", "account_name", "account name", "naziv konta/analitike"],
            containsAliases: ["naziv konta", "ime konta", "accountname", "account_name", "opis konta", "naziv racuna"]));

        var postDate = Claim(Find(
            used,
            ["datum knjizenja", "postingdate", "posting_date", "datum", "dat knjizenja", "dat. knjizenja"],
            containsAliases: ["datum knjizenja", "postingdate", "posting_date"]));
        if (postDate < 0)
            postDate = Claim(Find(used, [], containsAliases: ["datum"], rejectContains: ["valut", "dospijec", "dokument"]));

        var docDate = Claim(Find(
            used,
            ["datum dokumenta", "documentdate", "doc_date", "dat dokumenta", "dat. dokumenta", "datum racuna"],
            containsAliases: ["datum dokumenta", "documentdate", "doc_date", "datum racuna"]));

        var dueDate = Claim(Find(
            used,
            ["datum valute", "valuta", "duedate", "due_date", "dospijece", "datum dospijeca", "rok placanja"],
            containsAliases: ["datum valute", "duedate", "due_date", "dospijec", "valut"]));

        var docNum = Claim(Find(
            used,
            ["broj naloga", "nalog", "temeljnica", "dokument", "broj dokumenta", "docnumber", "doc_number", "br naloga", "br. naloga", "br dokumenta"],
            containsAliases: ["broj naloga", "temeljnica", "broj dokumenta", "docnumber", "doc_number", "nalog", "dokument"]));

        var partnerId = Claim(Find(
            used,
            [
                "partner id", "partner_id", "partnerid", "jib partnera", "jib", "id broj", "id_broj", "pib",
                "sifra partnera", "sifra komitenta", "sifra kupca", "sifra dobavljaca", "sifra analitike",
                "partner sifra", "komitent sifra", "analitika sifra", "sifra subjekta", "subjekt sifra",
                "sifra poslovnog partnera", "jib komitenta"
            ],
            containsAliases: ["jib", "pib", "id broj", "sifra partner", "sifra komitent", "sifra analitik", "sifra kupc", "sifra dobavljac", "partner_id", "partner id"]));

        var partnerName = Claim(Find(
            used,
            [
                "partner", "naziv partnera", "partner_name", "partnername", "komitent", "naziv komitenta",
                "kupac", "dobavljac", "kupac/dobavljac", "naziv kupca", "naziv dobavljaca",
                "analitika", "naziv analitike", "subjekt", "naziv subjekta", "poslovni partner", "ime partnera"
            ],
            containsAliases: ["partner", "komitent", "kupac", "dobavljac", "analitika", "subjekt"],
            rejectContains: ["sifra", "jib", "pib", "id"]));

        var desc = Claim(Find(
            used,
            ["opis", "opis knjizenja", "description", "napomena", "tekst", "svrha", "opis stavke"],
            containsAliases: ["opis", "description", "napomena", "tekst"]));

        var debit = Claim(Find(used, ["duguje", "debit", "dugovni", "iznos duguje", "promet duguje"], containsAliases: ["duguje", "debit"]));
        var credit = Claim(Find(used, ["potrazuje", "credit", "potrazni", "iznos potrazuje", "promet potrazuje"], containsAliases: ["potrazuje", "credit"]));
        var balance = Claim(Find(used, ["saldo", "balance", "runningbalance", "stanje"], containsAliases: ["saldo", "balance"]));

        var costCenter = Claim(Find(
            used,
            ["mjesto troska", "mesto troska", "mt", "troskovni centar", "cost_center", "costcenter", "org jedinica", "sektor"],
            containsAliases: ["mjesto troska", "mesto troska", "troskovni", "cost_center", "costcenter", "org jedinica"]));

        var profitCenter = Claim(Find(
            used,
            ["profitni centar", "pc", "poslovna jedinica", "pj", "poslovnica", "profit_center", "profitcenter"],
            containsAliases: ["profitni", "poslovna jedinica", "poslovnica", "profit_center", "profitcenter"]));

        var projectCode = Claim(Find(
            used,
            ["projekat", "project", "project_code", "sifra projekta"],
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

    private static ParsedLedgerRow? BuildRow(Func<int, string> getStr, Func<int, decimal> getDec, Func<int, DateOnly?> getDate, ColIdx idx)
    {
        var rawAcc = getStr(idx.Account);
        if (string.IsNullOrWhiteSpace(rawAcc) || rawAcc.StartsWith("UKUPNO", StringComparison.OrdinalIgnoreCase) || rawAcc.StartsWith("ZBI", StringComparison.OrdinalIgnoreCase))
            return null;

        var acc = rawAcc.Trim();
        var accName = idx.AccountName >= 0 ? CleanOpt(getStr(idx.AccountName)) : null;

        // Ako kolona Konto sadrži "2110 - Kupci u zemlji", automatski razdvoji šifru i naziv konta
        var accMatch = CombinedAccountRegex().Match(acc);
        if (accMatch.Success)
        {
            acc = accMatch.Groups["code"].Value.Trim();
            accName ??= CleanOpt(accMatch.Groups["name"].Value);
        }

        if (string.IsNullOrWhiteSpace(acc))
            return null;

        var postDate = getDate(idx.PostDate) ?? DateOnly.FromDateTime(DateTime.Today);
        var debit = getDec(idx.Debit);
        var credit = getDec(idx.Credit);
        var bal = idx.Balance >= 0 ? getDec(idx.Balance) : Math.Round(debit - credit, 2);

        var partnerId = idx.PartnerId >= 0 ? CleanPartnerToken(getStr(idx.PartnerId)) : null;
        var partnerName = idx.PartnerName >= 0 ? CleanPartnerToken(getStr(idx.PartnerName)) : null;

        // Ako je u koloni Partner spojeno npr. "1042 - BINGO d.o.o.", razdvoji šifru i naziv partnera
        if (partnerId is null && partnerName is not null)
        {
            var pm = CombinedPartnerRegex().Match(partnerName);
            if (pm.Success && pm.Groups["code"].Value.Any(char.IsDigit))
            {
                partnerId = CleanPartnerToken(pm.Groups["code"].Value);
                partnerName = CleanPartnerToken(pm.Groups["name"].Value) ?? partnerName;
            }
        }

        return new ParsedLedgerRow(
            acc,
            postDate,
            getDate(idx.DocDate),
            getDate(idx.DueDate),
            getStr(idx.DocNum),
            partnerId,
            partnerName,
            getStr(idx.Desc),
            debit,
            credit,
            bal,
            idx.CostCenter >= 0 ? CleanOpt(getStr(idx.CostCenter)) : null,
            idx.ProfitCenter >= 0 ? CleanOpt(getStr(idx.ProfitCenter)) : null,
            idx.ProjectCode >= 0 ? CleanOpt(getStr(idx.ProjectCode)) : null,
            accName);
    }

    private static string? CleanOpt(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? CleanPartnerToken(string s)
    {
        var t = s?.Trim();
        if (string.IsNullOrWhiteSpace(t)) return null;
        if (t is "-" or "—" or "–" or "0" or "00" or "000" or "N/A" or "n/a" or "null")
            return null;
        return t;
    }

    private static DateOnly? ParseFlexibleDate(string raw)
    {
        var s = raw?.Trim().TrimEnd('.') ?? string.Empty;
        if (string.IsNullOrEmpty(s)) return null;

        string[] formats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "dd.MM.yy", "d.M.yy"];
        if (DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;

        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return DateOnly.FromDateTime(dt);

        return null;
    }

    private static List<string> SplitLine(string line, char sep)
    {
        var cols = new List<string>();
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

    private static string Normalize(string input) =>
        input.Trim().ToLowerInvariant()
            .Replace("č", "c").Replace("ć", "c").Replace("š", "s").Replace("ž", "z").Replace("đ", "d");
}
