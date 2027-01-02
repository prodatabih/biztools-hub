using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BizTools.Modules.Bilans.Infrastructure.Exports;

public interface IOfficialStatutoryExporter
{
    (byte[] Bytes, string FileName, string ContentType) ExportOfficialXlsx(OfficialStatutoryPackageResult package, StatementType primaryType);
    (byte[] Bytes, string FileName, string ContentType) ExportOfficialPdf(OfficialStatutoryStatementResult statement);
    (byte[] Bytes, string FileName, string ContentType, int FilledCellsCount) FillFiaTemplateXlsx(
        OfficialStatutoryPackageResult package,
        Stream blankFiaTemplateStream,
        string originalFileName);
}

/// <summary>
/// Izvoz punih zvaničnih zakonskih finansijskih izvještaja za sve tri jurisdikcije u BiH:
/// - RS (APIF): direktno popunjavanje ugrađenog zvaničnog obrasca Finansijski_izvestaji_RS_sa_aneksom_2025_v4.xlsx (čuvajući sve formule i APIF_import!)
/// - FBiH (FIA): zvanični raspored XLSX/PDF po Sl. novinama FBiH 81/21 & 102/22 + pametno popunjavanje korisnikovog JIB.xlsx predloška sa fia.ba
/// - Brčko distrikt BiH (DFBD): zvanični raspored XLSX/PDF sa kolonama Bruto / Ispravka vrijednosti / Neto / Prethodna i potpisnim blokom.
/// </summary>
public sealed partial class OfficialStatutoryExporter : IOfficialStatutoryExporter
{
    private const string RsTemplateResourceSuffix = "Infrastructure.Exports.Templates.rs_2025_v4.xlsx";

    private static readonly NumberFormatInfo BosnianNumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberDecimalDigits = 2,
        NumberGroupSizes = [3],
        NumberNegativePattern = 1
    };

    static OfficialStatutoryExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public (byte[] Bytes, string FileName, string ContentType) ExportOfficialXlsx(
        OfficialStatutoryPackageResult package,
        StatementType primaryType)
    {
        var h = package.BalanceSheet.Header;
        var safeJib = SanitizeFileToken(h.TaxIdJib);
        var safePeriod = SanitizeFileToken(h.PeriodLabel);

        if (h.Jurisdiction == Jurisdiction.RS)
        {
            var bytes = ExportRsOfficialWorkbook(package);
            var fileName = $"RS_APIF_2025_{safeJib}_{safePeriod}.xlsx";
            return (bytes, fileName, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }

        var genericBytes = ExportFbihOrBdWorkbook(package, primaryType);
        var prefix = h.Jurisdiction == Jurisdiction.BrckoDistrikt ? "DFBD_Brcko" : "FIA_FBiH";
        var fname = $"{prefix}_Zvanicni_FI_{safeJib}_{safePeriod}.xlsx";
        return (genericBytes, fname, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static byte[] ExportRsOfficialWorkbook(OfficialStatutoryPackageResult package)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(RsTemplateResourceSuffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Ugrađeni RS APIF predložak ({RsTemplateResourceSuffix}) nije pronađen u assembly-u.");

        using var templateStream = asm.GetManifestResourceStream(resName)!;
        using var wb = new XLWorkbook(templateStream);

        var h = package.BalanceSheet.Header;

        // 1. Popuni zaglavlje na 'Биланс стања' (ostali listovi i APIF_import automatski preuzimaju formulama!)
        if (wb.TryGetWorksheet("Биланс стања", out var wsBs))
        {
            SetCellIfNoFormula(wsBs, "C4", h.TenantName);
            SetCellIfNoFormula(wsBs, "C6", string.IsNullOrWhiteSpace(h.City) ? (h.Municipality ?? "") : h.City);
            SetCellIfNoFormula(wsBs, "A7", h.Address ?? "");
            SetCellIfNoFormula(wsBs, "A9", h.BankAccountNumber ?? "");
            SetCellIfNoFormula(wsBs, "H19", h.PeriodEnd.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture));

            // 8-cifreni Matični broj u ćelije L5..S5
            WriteDigitsAcross(wsBs, 5, ['L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S'], h.RegistrationNumberMb);
            // 4-cifrena Šifra djelatnosti u ćelije P7..S7
            WriteDigitsAcross(wsBs, 7, ['P', 'Q', 'R', 'S'], h.ActivityCodeKd);
            // 13-cifreni JIB u ćelije G9..S9
            WriteDigitsAcross(wsBs, 9, ['G', 'H', 'I', 'J', 'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S'], h.TaxIdJib);

            // Popuni detaljne redove Bilansa stanja (nikad ne gazi postojeće formule!)
            foreach (var line in package.BalanceSheet.Lines)
            {
                if (!line.ExcelRow.HasValue) continue;
                var r = line.ExcelRow.Value;
                var isDetail = line.Kind is OfficialLineKind.Detail or OfficialLineKind.OffBalance;
                if (!isDetail) continue;

                if (string.Equals(line.Section, "AKTIVA", StringComparison.OrdinalIgnoreCase))
                {
                    SetDecimalIfNoFormula(wsBs, $"J{r}", line.GrossAmount);
                    SetDecimalIfNoFormula(wsBs, $"N{r}", line.AllowanceAmount);
                    // Neke ćelije kolone P u RS predlošku nemaju formulu =J-N; popuni neto ako nema formule
                    SetDecimalIfNoFormula(wsBs, $"P{r}", line.NetAmount);
                    if (line.PriorAmount.HasValue)
                        SetDecimalIfNoFormula(wsBs, $"R{r}", line.PriorAmount.Value);
                }
                else
                {
                    SetDecimalIfNoFormula(wsBs, $"P{r}", line.NetAmount);
                    if (line.PriorAmount.HasValue)
                        SetDecimalIfNoFormula(wsBs, $"R{r}", line.PriorAmount.Value);
                }
            }
        }

        // 2. Popuni 'Биланс успјеха' (zaglavlje se automatski povlači iz 'Биланс стања', dodaj samo datume perioda!)
        if (wb.TryGetWorksheet("Биланс успјеха", out var wsBu))
        {
            SetCellIfNoFormula(wsBu, "F16", h.PeriodStart.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture));
            SetCellIfNoFormula(wsBu, "L16", h.PeriodEnd.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture));

            foreach (var line in package.IncomeStatement.Lines)
            {
                if (!line.ExcelRow.HasValue) continue;
                if (line.Kind is not (OfficialLineKind.Detail or OfficialLineKind.Memo)) continue;

                var r = line.ExcelRow.Value;
                SetDecimalIfNoFormula(wsBu, $"O{r}", line.NetAmount);
                if (line.PriorAmount.HasValue)
                    SetDecimalIfNoFormula(wsBu, $"T{r}", line.PriorAmount.Value);
            }
        }

        // 3. Dodaj list 'Kontrole_BizTools' sa kontrolnim porukama prije predaje (ne dira APIF_import!)
        AddControlsSheet(wb, package.BalanceSheet, package.IncomeStatement, "Kontrole_BizTools");

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static byte[] ExportFbihOrBdWorkbook(OfficialStatutoryPackageResult package, StatementType primaryType)
    {
        using var wb = new XLWorkbook();

        if (primaryType == StatementType.IncomeStatement)
        {
            BuildStatementSheet(wb, package.IncomeStatement, "Bilans uspjeha");
            BuildStatementSheet(wb, package.BalanceSheet, "Bilans stanja");
        }
        else
        {
            BuildStatementSheet(wb, package.BalanceSheet, "Bilans stanja");
            BuildStatementSheet(wb, package.IncomeStatement, "Bilans uspjeha");
        }

        AddControlsSheet(wb, package.BalanceSheet, package.IncomeStatement, "Kontrole predaje");

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void BuildStatementSheet(XLWorkbook wb, OfficialStatutoryStatementResult stmt, string sheetName)
    {
        var ws = wb.Worksheets.Add(sheetName);
        var h = stmt.Header;
        var hasGross = stmt.HasGrossAllowanceColumns;
        var totalCols = hasGross ? 7 : 5;

        // Zvanično zaglavlje
        ws.Cell(1, 1).Value = h.AuthorityName.ToUpperInvariant();
        ws.Range(1, 1, 1, totalCols).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 11;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0f4c5c");

        ws.Cell(2, 1).Value = stmt.OfficialFormTitle;
        ws.Range(2, 1, 2, totalCols).Merge();
        ws.Cell(2, 1).Style.Font.Bold = true;
        ws.Cell(2, 1).Style.Font.FontSize = 13;

        ws.Cell(3, 1).Value = h.LegalBasis;
        ws.Range(3, 1, 3, totalCols).Merge();
        ws.Cell(3, 1).Style.Font.Italic = true;
        ws.Cell(3, 1).Style.Font.FontSize = 9;
        ws.Cell(3, 1).Style.Font.FontColor = XLColor.FromHtml("#52606d");

        // Podaci obveznika (redovi 5-9)
        WriteHeaderPair(ws, 5, 1, "Naziv pravnog lica:", h.TenantName, 4, "JIB:", h.TaxIdJib);
        WriteHeaderPair(ws, 6, 1, "Sjedište / Adresa:", JoinNonEmpty(", ", h.Address, h.City), 4, "Matični broj (MB):", h.RegistrationNumberMb ?? "—");
        WriteHeaderPair(ws, 7, 1, "Općina / Kanton / Distrikt:", h.Municipality ?? h.City ?? "—", 4, "Šifra djelatnosti (KD BiH):", h.ActivityCodeKd ?? "—");
        WriteHeaderPair(ws, 8, 1, "Transakcijski račun:", h.BankAccountNumber ?? "—", 4, "Izvještajni period:", $"{h.PeriodStart:dd.MM.yyyy.} – {h.PeriodEnd:dd.MM.yyyy.} ({h.PeriodLabel})");
        WriteHeaderPair(ws, 9, 1, "Valuta / Uporedni period:", $"{h.Currency} | {h.ComparePeriodLabel ?? "Nije odabran"}", 4, "Odgovorno lice / Računovođa:", JoinNonEmpty(" / ", h.DirectorName, h.AccountantName));

        var tableHeaderRow = 11;
        ws.Cell(tableHeaderRow, 1).Value = "Grupa konta";
        ws.Cell(tableHeaderRow, 2).Value = "POZICIJA";
        ws.Cell(tableHeaderRow, 3).Value = "AOP";
        if (hasGross)
        {
            ws.Cell(tableHeaderRow, 4).Value = "Bruto (tekuća)";
            ws.Cell(tableHeaderRow, 5).Value = "Ispravka vrijednosti";
            ws.Cell(tableHeaderRow, 6).Value = "Neto tekuća godina";
            ws.Cell(tableHeaderRow, 7).Value = $"Prethodna godina ({h.ComparePeriodLabel ?? "—"})";
        }
        else
        {
            ws.Cell(tableHeaderRow, 4).Value = $"Tekuća godina ({h.PeriodLabel})";
            ws.Cell(tableHeaderRow, 5).Value = $"Prethodna godina ({h.ComparePeriodLabel ?? "—"})";
        }

        var hdrRange = ws.Range(tableHeaderRow, 1, tableHeaderRow, totalCols);
        hdrRange.Style.Font.Bold = true;
        hdrRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#e2edef");
        hdrRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        hdrRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        hdrRange.Style.Alignment.WrapText = true;

        var rowByAop = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < stmt.Lines.Count; i++)
            rowByAop[stmt.Lines[i].AopCode] = tableHeaderRow + 1 + i;

        var rowIdx = tableHeaderRow + 1;
        foreach (var line in stmt.Lines)
        {
            ws.Cell(rowIdx, 1).Value = line.AccountGroupNote;
            ws.Cell(rowIdx, 2).Value = new string(' ', line.IndentLevel * 2) + line.Label;
            ws.Cell(rowIdx, 3).Value = line.AopCode;
            ws.Cell(rowIdx, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            if (hasGross)
            {
                var isAktiva = string.Equals(line.Section, "AKTIVA", StringComparison.OrdinalIgnoreCase);
                if (isAktiva)
                {
                    SetFormulaOrDecimal(ws.Cell(rowIdx, 4), line.FormulaExpression, "D", rowByAop, line.GrossAmount);
                    SetFormulaOrDecimal(ws.Cell(rowIdx, 5), line.FormulaExpression, "E", rowByAop, line.AllowanceAmount);
                    ws.Cell(rowIdx, 6).FormulaA1 = $"=D{rowIdx}-E{rowIdx}";
                }
                else
                {
                    ws.Cell(rowIdx, 4).Value = "";
                    ws.Cell(rowIdx, 5).Value = "";
                    SetFormulaOrDecimal(ws.Cell(rowIdx, 6), line.FormulaExpression, "F", rowByAop, line.NetAmount);
                }

                if (line.PriorAmount.HasValue)
                    SetFormulaOrDecimal(ws.Cell(rowIdx, 7), line.FormulaExpression, "G", rowByAop, line.PriorAmount.Value);
                else
                    ws.Cell(rowIdx, 7).Value = 0m;

                for (var c = 4; c <= 7; c++)
                    ws.Cell(rowIdx, c).Style.NumberFormat.Format = "#,##0.00";
            }
            else
            {
                SetFormulaOrDecimal(ws.Cell(rowIdx, 4), line.FormulaExpression, "D", rowByAop, line.NetAmount);
                if (line.PriorAmount.HasValue)
                    SetFormulaOrDecimal(ws.Cell(rowIdx, 5), line.FormulaExpression, "E", rowByAop, line.PriorAmount.Value);
                else
                    ws.Cell(rowIdx, 5).Value = 0m;

                ws.Cell(rowIdx, 4).Style.NumberFormat.Format = "#,##0.00";
                ws.Cell(rowIdx, 5).Style.NumberFormat.Format = "#,##0.00";
            }

            if (line.Kind == OfficialLineKind.Total)
            {
                var r = ws.Range(rowIdx, 1, rowIdx, totalCols);
                r.Style.Font.Bold = true;
                r.Style.Fill.BackgroundColor = XLColor.FromHtml("#eaf3f5");
                r.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                r.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            }
            else if (line.Kind == OfficialLineKind.Subtotal)
            {
                var r = ws.Range(rowIdx, 1, rowIdx, totalCols);
                r.Style.Font.Bold = true;
                r.Style.Fill.BackgroundColor = XLColor.FromHtml("#f7fafb");
            }

            rowIdx++;
        }

        // Potpisni blok
        rowIdx += 2;
        ws.Cell(rowIdx, 1).Value = "Sastavio (Certificirani računovođa):";
        ws.Cell(rowIdx, 2).Value = $"{h.AccountantName ?? "_______________________"}  (Broj licence: {h.AccountantLicenseNumber ?? "___________"})";
        ws.Cell(rowIdx, 4).Value = "Ovlašteno lice (Direktor):";
        ws.Cell(rowIdx, 5).Value = h.DirectorName ?? "_______________________";

        ws.Cell(rowIdx + 2, 1).Value = $"Datum: {DateTime.UtcNow:dd.MM.yyyy.}";
        ws.Cell(rowIdx + 2, 3).Value = "M.P.";
        ws.Cell(rowIdx + 2, 4).Value = "Potpis: _______________________";

        ws.Column(1).Width = 18;
        ws.Column(2).Width = 56;
        ws.Column(3).Width = 8;
        for (var c = 4; c <= totalCols; c++)
            ws.Column(c).Width = 18;

        ws.SheetView.FreezeRows(tableHeaderRow);
    }

    public (byte[] Bytes, string FileName, string ContentType) ExportOfficialPdf(OfficialStatutoryStatementResult stmt)
    {
        var h = stmt.Header;
        var hasGross = stmt.HasGrossAllowanceColumns;
        var safeJib = SanitizeFileToken(h.TaxIdJib);
        var safePeriod = SanitizeFileToken(h.PeriodLabel);
        var typeSlug = stmt.StatementType == StatementType.BalanceSheet ? "BilansStanja" : "BilansUspjeha";
        var jurSlug = h.Jurisdiction switch
        {
            Jurisdiction.RS => "RS_APIF",
            Jurisdiction.BrckoDistrikt => "DFBD_Brcko",
            _ => "FIA_FBiH"
        };

        var bytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(hasGross ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(22);
                page.DefaultTextStyle(t => t.FontSize(7.8f).FontColor("#1a202c"));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(left =>
                        {
                            left.Item().Text(h.AuthorityName.ToUpperInvariant()).Bold().FontSize(8.5f).FontColor("#0f4c5c");
                            left.Item().Text(stmt.OfficialFormTitle).Bold().FontSize(11.5f).FontColor("#102a43");
                            left.Item().Text(h.LegalBasis).Italic().FontSize(7f).FontColor("#627d98");
                        });
                        row.ConstantItem(140).AlignRight().Column(right =>
                        {
                            right.Item().Text($"Šema: {stmt.SchemaCode}").FontSize(7f).FontColor("#627d98");
                            right.Item().Text($"Valuta: {h.Currency}").Bold().FontSize(8f);
                            right.Item().Text($"Period: {h.PeriodStart:dd.MM.yyyy.} – {h.PeriodEnd:dd.MM.yyyy.}").FontSize(7.5f);
                        });
                    });

                    col.Item().PaddingTop(5).Border(0.6f).BorderColor("#cbd5e1").Background("#f8fafc").Padding(5).Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                        });
                        t.Cell().Text($"Naziv: {h.TenantName}").SemiBold().FontSize(7.5f);
                        t.Cell().Text($"JIB: {h.TaxIdJib}").SemiBold().FontSize(7.5f);
                        t.Cell().Text($"Matični broj (MB): {h.RegistrationNumberMb ?? "—"}").FontSize(7.5f);

                        t.Cell().Text($"Sjedište: {JoinNonEmpty(", ", h.Address, h.City)}").FontSize(7.5f);
                        t.Cell().Text($"Općina / Kanton: {h.Municipality ?? h.City ?? "—"}").FontSize(7.5f);
                        t.Cell().Text($"Šifra djelatnosti (KD BiH): {h.ActivityCodeKd ?? "—"}").FontSize(7.5f);

                        t.Cell().Text($"Žiro račun: {h.BankAccountNumber ?? "—"}").FontSize(7.5f);
                        t.Cell().Text($"Direktor: {h.DirectorName ?? "—"}").FontSize(7.5f);
                        t.Cell().Text($"Računovođa: {JoinNonEmpty(" / lic. ", h.AccountantName, h.AccountantLicenseNumber)}").FontSize(7.5f);
                    });
                });

                page.Content().PaddingTop(8).Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(58);
                            cols.RelativeColumn(4.5f);
                            cols.ConstantColumn(28);
                            if (hasGross)
                            {
                                cols.RelativeColumn(1.25f);
                                cols.RelativeColumn(1.25f);
                                cols.RelativeColumn(1.25f);
                                cols.RelativeColumn(1.25f);
                            }
                            else
                            {
                                cols.RelativeColumn(1.5f);
                                cols.RelativeColumn(1.5f);
                            }
                        });

                        table.Header(hdr =>
                        {
                            void HCell(string text, bool right = false)
                            {
                                var c = hdr.Cell().Background("#e2edef").BorderBottom(1).BorderColor("#0f4c5c").PaddingVertical(3).PaddingHorizontal(3);
                                if (right) c.AlignRight().Text(text).Bold().FontSize(7.2f);
                                else c.Text(text).Bold().FontSize(7.2f);
                            }
                            HCell("Grupa konta");
                            HCell("POZICIJA");
                            HCell("AOP");
                            if (hasGross)
                            {
                                HCell("Bruto", true);
                                HCell("Ispravka vr.", true);
                                HCell("Neto tekuća", true);
                                HCell(h.ComparePeriodLabel ?? "Prethodna", true);
                            }
                            else
                            {
                                HCell($"Tekuća ({h.PeriodLabel})", true);
                                HCell(h.ComparePeriodLabel ?? "Prethodna", true);
                            }
                        });

                        foreach (var line in stmt.Lines)
                        {
                            var isTotal = line.Kind == OfficialLineKind.Total;
                            var isSub = line.Kind == OfficialLineKind.Subtotal;
                            var bg = isTotal ? "#eaf3f5" : isSub ? "#f8fafc" : "#ffffff";
                            var border = isTotal ? 0.8f : 0.3f;
                            var borderColor = isTotal ? "#0f4c5c" : "#e2e8f0";

                            IContainer CellStyle(IContainer c) => c.Background(bg).BorderBottom(border).BorderColor(borderColor).PaddingVertical(2).PaddingHorizontal(3);

                            var accText = CellStyle(table.Cell()).Text(line.AccountGroupNote).FontSize(6.8f).FontColor("#475569");
                            var lblCell = CellStyle(table.Cell()).PaddingLeft(line.IndentLevel * 7).Text(line.Label);
                            if (isTotal || isSub) lblCell.Bold();

                            var aopCell = CellStyle(table.Cell()).AlignCenter().Text(line.AopCode);
                            if (isTotal || isSub) aopCell.Bold();

                            if (hasGross)
                            {
                                var isAktiva = string.Equals(line.Section, "AKTIVA", StringComparison.OrdinalIgnoreCase);
                                var gTxt = CellStyle(table.Cell()).AlignRight().Text(isAktiva ? FormatBs(line.GrossAmount) : "—");
                                var aTxt = CellStyle(table.Cell()).AlignRight().Text(isAktiva ? FormatBs(line.AllowanceAmount) : "—");
                                var nTxt = CellStyle(table.Cell()).AlignRight().Text(FormatBs(line.NetAmount));
                                var pTxt = CellStyle(table.Cell()).AlignRight().Text(line.PriorAmount.HasValue ? FormatBs(line.PriorAmount.Value) : "—");
                                if (isTotal || isSub) { gTxt.Bold(); aTxt.Bold(); nTxt.Bold(); pTxt.Bold(); }
                            }
                            else
                            {
                                var nTxt = CellStyle(table.Cell()).AlignRight().Text(FormatBs(line.NetAmount));
                                var pTxt = CellStyle(table.Cell()).AlignRight().Text(line.PriorAmount.HasValue ? FormatBs(line.PriorAmount.Value) : "—");
                                if (isTotal || isSub) { nTxt.Bold(); pTxt.Bold(); }
                            }
                        }
                    });

                    // Potpisni blok
                    col.Item().PaddingTop(14).ShowEntire().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("Certificirani računovođa:").Bold().FontSize(8f);
                            c.Item().PaddingTop(2).Text(h.AccountantName ?? "________________________________");
                            c.Item().Text($"Broj licence / certifikata: {h.AccountantLicenseNumber ?? "________________"}");
                            c.Item().PaddingTop(14).Text("Potpis: ________________________________");
                        });
                        row.ConstantItem(90).AlignCenter().AlignBottom().Text("M.P.").Bold().FontSize(9f);
                        row.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text("Ovlašteno lice (Direktor):").Bold().FontSize(8f);
                            c.Item().AlignRight().PaddingTop(2).Text(h.DirectorName ?? "________________________________");
                            c.Item().AlignRight().Text($"Mjesto i datum: {h.City ?? h.Municipality ?? "________"}, {DateTime.UtcNow:dd.MM.yyyy.}.");
                            c.Item().AlignRight().PaddingTop(14).Text("Potpis: ________________________________");
                        });
                    });

                    if (stmt.Warnings.Count > 0)
                    {
                        col.Item().PaddingTop(10).Border(0.5f).BorderColor("#f59e0b").Background("#fffbeb").Padding(6).Column(w =>
                        {
                            w.Item().Text("Kontrolne napomene prije zvanične predaje:").Bold().FontSize(8f).FontColor("#92400e");
                            foreach (var warn in stmt.Warnings)
                                w.Item().PaddingTop(2).Text($"• [{warn.Severity.ToUpperInvariant()}] {warn.Title}: {warn.Message}").FontSize(7.2f).FontColor("#78350f");
                        });
                    }
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("BizTools OS — Deterministički zakonski obračun | Stranica ").FontSize(7f).FontColor("#64748b");
                    x.CurrentPageNumber().FontSize(7f).FontColor("#64748b");
                    x.Span(" od ").FontSize(7f).FontColor("#64748b");
                    x.TotalPages().FontSize(7f).FontColor("#64748b");
                });
            });
        }).GeneratePdf();

        return (bytes, $"{jurSlug}_{typeSlug}_{safeJib}_{safePeriod}.pdf", "application/pdf");
    }

    public (byte[] Bytes, string FileName, string ContentType, int FilledCellsCount) FillFiaTemplateXlsx(
        OfficialStatutoryPackageResult package,
        Stream blankFiaTemplateStream,
        string originalFileName)
    {
        using var wb = new XLWorkbook(blankFiaTemplateStream);

        // Sastavi mapu AOP -> (Neto, Prethodna) iz oba izvještaja (BS: 001..151, BU: 201..345)
        var bsMap = package.BalanceSheet.Lines
            .Where(l => l.Kind is OfficialLineKind.Detail or OfficialLineKind.OffBalance)
            .ToDictionary(l => l.AopCode, l => (l.NetAmount, l.PriorAmount), StringComparer.OrdinalIgnoreCase);

        var buMap = package.IncomeStatement.Lines
            .Where(l => l.Kind is OfficialLineKind.Detail or OfficialLineKind.Memo)
            .ToDictionary(l => l.AopCode, l => (l.NetAmount, l.PriorAmount), StringComparer.OrdinalIgnoreCase);

        var filledCells = 0;

        foreach (var ws in wb.Worksheets)
        {
            if (ws.Visibility != XLWorksheetVisibility.Visible)
                continue;

            var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 12, 20);
            if (lastRow == 0) continue;

            // Pokušaj prepoznati kolonu sa AOP šiframa i kolone za Tekuću i Prethodnu godinu
            int? aopCol = null;
            int? curCol = null;
            int? priorCol = null;
            var sheetIsProtected = ws.Protection.IsProtected;

            // 1. Skeniraj zaglavlja (prvih 25 redova) za AOP / Tekuća / Prethodna
            for (var r = 1; r <= Math.Min(lastRow, 25); r++)
            {
                for (var c = 1; c <= lastCol; c++)
                {
                    var txt = ws.Cell(r, c).GetString().Trim().ToLowerInvariant();
                    if (txt.Length == 0) continue;

                    if (aopCol is null && (txt == "aop" || txt.Contains("oznaka za aop")))
                        aopCol = c;
                    if (curCol is null && (txt.Contains("tekuća") || txt.Contains("tekuca") || txt.Contains("iznos teku")))
                        curCol = c;
                    if (priorCol is null && (txt.Contains("prethodna") || txt.Contains("prethodne")))
                        priorCol = c;
                }
            }

            // 2. Ako zaglavlje nije imalo eksplicitan tekst, detektuj kolonu sa >= 10 trocifrenih AOP šifara
            if (aopCol is null)
            {
                for (var c = 1; c <= Math.Min(lastCol, 8); c++)
                {
                    var hits = 0;
                    for (var r = 1; r <= lastRow; r++)
                    {
                        var v = NormalizeAop(ws.Cell(r, c).GetString());
                        if (v is not null && (bsMap.ContainsKey(v) || buMap.ContainsKey(v)))
                            hits++;
                    }
                    if (hits >= 10)
                    {
                        aopCol = c;
                        break;
                    }
                }
            }

            if (aopCol is null) continue;

            // Ako kolone iznosa nisu pronađene iz teksta, uzmi prve 2 susjedne kolone desno od AOP (preskačući 'Napomena' ako postoji)
            if (curCol is null)
            {
                var candidate = aopCol.Value + 1;
                // Preskoči kolonu 'Napomena' ako je takav naslov u prvim redovima
                var isNoteCol = Enumerable.Range(1, Math.Min(lastRow, 25))
                    .Any(r => ws.Cell(r, candidate).GetString().ToLowerInvariant().Contains("napomena"));
                curCol = isNoteCol ? candidate + 1 : candidate;
            }
            priorCol ??= curCol.Value + 1;

            // 3. Popuni ISKLJUČIVO ćelije bez formule (i ako je list zaštićen, samo otključane ćelije!)
            for (var r = 1; r <= lastRow; r++)
            {
                var aop = NormalizeAop(ws.Cell(r, aopCol.Value).GetString());
                if (aop is null) continue;

                (decimal Net, decimal? Prior) vals;
                if (!bsMap.TryGetValue(aop, out vals) && !buMap.TryGetValue(aop, out vals))
                    continue;

                var cCur = ws.Cell(r, curCol.Value);
                if (!cCur.HasFormula && (!sheetIsProtected || !cCur.Style.Protection.Locked))
                {
                    cCur.Value = vals.Net;
                    filledCells++;
                }

                if (vals.Prior.HasValue && priorCol.Value <= lastCol + 2)
                {
                    var cPrev = ws.Cell(r, priorCol.Value);
                    if (!cPrev.HasFormula && (!sheetIsProtected || !cPrev.Style.Protection.Locked))
                    {
                        cPrev.Value = vals.Prior.Value;
                        filledCells++;
                    }
                }
            }
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var baseName = Path.GetFileNameWithoutExtension(string.IsNullOrWhiteSpace(originalFileName) ? "FIA_Obrazac" : originalFileName);
        return (ms.ToArray(), $"{SanitizeFileToken(baseName)}_POPUNJENO.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filledCells);
    }

    private static void AddControlsSheet(
        XLWorkbook wb,
        OfficialStatutoryStatementResult bs,
        OfficialStatutoryStatementResult bu,
        string sheetName)
    {
        if (wb.Worksheets.Any(w => w.Name.Equals(sheetName, StringComparison.OrdinalIgnoreCase)))
            wb.Worksheet(sheetName).Delete();

        var ws = wb.Worksheets.Add(sheetName);
        ws.Cell(1, 1).Value = "KONTROLE PRIJE ZVANIČNE PREDAJE — BIZTOOLS OS";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 12;

        ws.Cell(3, 1).Value = "Izvještaj";
        ws.Cell(3, 2).Value = "Nivo";
        ws.Cell(3, 3).Value = "Šifra";
        ws.Cell(3, 4).Value = "AOP";
        ws.Cell(3, 5).Value = "Opis provjere";
        ws.Range(3, 1, 3, 5).Style.Font.Bold = true;
        ws.Range(3, 1, 3, 5).Style.Fill.BackgroundColor = XLColor.FromHtml("#e2edef");

        var r = 4;
        foreach (var (src, list) in new[] { ("Bilans stanja", bs.Warnings), ("Bilans uspjeha", bu.Warnings) })
        {
            foreach (var w in list)
            {
                ws.Cell(r, 1).Value = src;
                ws.Cell(r, 2).Value = w.Severity.ToUpperInvariant();
                ws.Cell(r, 3).Value = w.Code;
                ws.Cell(r, 4).Value = w.AopCode ?? "—";
                ws.Cell(r, 5).Value = $"{w.Title} — {w.Message}";
                r++;
            }
        }

        if (r == 4)
        {
            ws.Cell(4, 1).Value = "SVE KONTROLE";
            ws.Cell(4, 2).Value = "OK";
            ws.Cell(4, 5).Value = "Nema otvorenih upozorenja. Bilans stanja je u ravnoteži i zaglavlje firme je popunjeno.";
        }

        ws.Columns(1, 5).AdjustToContents();
    }

    private static void WriteHeaderPair(IXLWorksheet ws, int row, int col1, string label1, string val1, int col2, string label2, string val2)
    {
        ws.Cell(row, col1).Value = label1;
        ws.Cell(row, col1).Style.Font.Bold = true;
        ws.Cell(row, col1 + 1).Value = val1;
        ws.Cell(row, col2).Value = label2;
        ws.Cell(row, col2).Style.Font.Bold = true;
        ws.Cell(row, col2 + 1).Value = val2;
    }

    private static void SetCellIfNoFormula(IXLWorksheet ws, string address, string value)
    {
        var cell = ws.Cell(address);
        if (!cell.HasFormula)
            cell.Value = value;
    }

    private static void SetDecimalIfNoFormula(IXLWorksheet ws, string address, decimal value)
    {
        var cell = ws.Cell(address);
        if (!cell.HasFormula)
            cell.Value = value;
    }

    private static void WriteDigitsAcross(IXLWorksheet ws, int row, char[] cols, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return;

        // Desno poravnanje ako je kraće ili s lijeva ako je tačne dužine
        var start = Math.Max(0, cols.Length - digits.Length);
        for (var i = 0; i < digits.Length && (start + i) < cols.Length; i++)
        {
            var addr = $"{cols[start + i]}{row}";
            var cell = ws.Cell(addr);
            if (!cell.HasFormula)
                cell.Value = digits[i].ToString();
        }
    }

    private static void SetFormulaOrDecimal(
        IXLCell cell,
        string? formulaExpression,
        string colLetter,
        IReadOnlyDictionary<string, int> rowByAop,
        decimal fallbackValue)
    {
        var fml = TryTranslateToExcelFormula(formulaExpression, colLetter, rowByAop);
        if (fml is not null)
            cell.FormulaA1 = fml;
        else
            cell.Value = fallbackValue;
    }

    [GeneratedRegex(@"SUM\(\s*(\d{3})\s*\.\.\s*(\d{3})\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex SumRangeRegex();

    [GeneratedRegex(@"^MAX0\(([^()]+)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Max0OuterRegex();

    [GeneratedRegex(@"^MIN0\(([^()]+)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Min0OuterRegex();

    [GeneratedRegex(@"\b(\d{3})\b")]
    private static partial Regex AopTokenRegex();

    private static string? TryTranslateToExcelFormula(
        string? expr,
        string col,
        IReadOnlyDictionary<string, int> rowByAop)
    {
        if (string.IsNullOrWhiteSpace(expr)) return null;
        var trimmed = expr.Trim();

        string ReplaceRefs(string s)
        {
            var step1 = SumRangeRegex().Replace(s, m =>
            {
                if (rowByAop.TryGetValue(m.Groups[1].Value, out var r1) && rowByAop.TryGetValue(m.Groups[2].Value, out var r2))
                    return $"SUM({col}{r1}:{col}{r2})";
                return "0";
            });
            return AopTokenRegex().Replace(step1, m =>
                rowByAop.TryGetValue(m.Groups[1].Value, out var r) ? $"{col}{r}" : "0");
        }

        var maxMatch = Max0OuterRegex().Match(trimmed);
        if (maxMatch.Success)
            return $"=MAX(0,{ReplaceRefs(maxMatch.Groups[1].Value)})";

        var minMatch = Min0OuterRegex().Match(trimmed);
        if (minMatch.Success)
            return $"=MAX(0,-({ReplaceRefs(minMatch.Groups[1].Value)}))";

        if (trimmed.Contains("MAX0", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("MIN0", StringComparison.OrdinalIgnoreCase))
            return null;

        return "=" + ReplaceRefs(trimmed);
    }

    private static string? NormalizeAop(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = raw.Trim();
        if (digits.Length == 3 && digits.All(char.IsDigit))
            return digits;
        if (digits.Length is 1 or 2 && digits.All(char.IsDigit))
            return digits.PadLeft(3, '0');
        return null;
    }

    private static string FormatBs(decimal value) => value.ToString("N2", BosnianNumberFormat);

    private static string JoinNonEmpty(string sep, params string?[] parts) =>
        string.Join(sep, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    private static string SanitizeFileToken(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "izvjestaj";
        var cleaned = new string(input.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "izvjestaj" : cleaned;
    }
}
