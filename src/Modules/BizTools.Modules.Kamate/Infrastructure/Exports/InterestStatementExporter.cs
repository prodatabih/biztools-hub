using System.Globalization;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;

namespace BizTools.Modules.Kamate.Infrastructure.Exports;

public sealed class InterestStatementExporter
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    static InterestStatementExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] ExportImportTemplateExcel()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Stavke");

        string[] headers = ["Tip (RACUN/UPLATA/TROSAK)", "Broj dokumenta", "Datum (dd.MM.yyyy)", "Datum dospijeća (za RACUN)", "Iznos", "Vezani račun (opciono)", "Opis"];
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
            ws.Cell(1, i + 1).Style.Font.Bold = true;
            ws.Cell(1, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#0d5a66");
            ws.Cell(1, i + 1).Style.Font.FontColor = XLColor.White;
        }

        // Primjeri redova
        ws.Cell(2, 1).Value = "RACUN";
        ws.Cell(2, 2).Value = "RN-2025-001";
        ws.Cell(2, 3).Value = "10.01.2025";
        ws.Cell(2, 4).Value = "25.01.2025";
        ws.Cell(2, 5).Value = 5000.00;
        ws.Cell(2, 6).Value = "";
        ws.Cell(2, 7).Value = "Isporuka robe po ugovoru";

        ws.Cell(3, 1).Value = "UPLATA";
        ws.Cell(3, 2).Value = "IZV-042";
        ws.Cell(3, 3).Value = "15.03.2025";
        ws.Cell(3, 4).Value = "";
        ws.Cell(3, 5).Value = 2000.00;
        ws.Cell(3, 6).Value = "RN-2025-001";
        ws.Cell(3, 7).Value = "Djelimična uplata";

        ws.Cell(4, 1).Value = "TROSAK";
        ws.Cell(4, 2).Value = "OP-01";
        ws.Cell(4, 3).Value = "01.04.2025";
        ws.Cell(4, 4).Value = "";
        ws.Cell(4, 5).Value = 50.00;
        ws.Cell(4, 6).Value = "";
        ws.Cell(4, 7).Value = "Trošak pismene opomene";

        ws.Column(5).Style.NumberFormat.Format = "#,##0.00";
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportToExcel(InterestStatementResult result)
    {
        using var wb = new XLWorkbook();

        // 1. Rekapitulacija i pregled po računima
        var wsSum = wb.Worksheets.Add("Rekapitulacija");
        wsSum.Cell(1, 1).Value = $"KAMATNI LIST — {result.CaseNumber} ({result.Title})";
        wsSum.Cell(1, 1).Style.Font.Bold = true;
        wsSum.Cell(1, 1).Style.Font.FontSize = 14;

        wsSum.Cell(3, 1).Value = "Povjerilac:";
        wsSum.Cell(3, 2).Value = $"{result.CreditorName} (JIB: {result.CreditorJib})";
        wsSum.Cell(4, 1).Value = "Dužnik:";
        wsSum.Cell(4, 2).Value = string.IsNullOrWhiteSpace(result.PartnerJib) ? result.PartnerName : $"{result.PartnerName} (JIB: {result.PartnerJib})";
        wsSum.Cell(5, 1).Value = "Datum obračuna:";
        wsSum.Cell(5, 2).Value = result.CalculationDate.ToString("dd.MM.yyyy");
        wsSum.Cell(6, 1).Value = "Režim kamate:";
        wsSum.Cell(6, 2).Value = FormatRateType(result.RateType, result.CustomAnnualRatePct);
        wsSum.Cell(7, 1).Value = "Metod / Redoslijed:";
        wsSum.Cell(7, 2).Value = $"{FormatMethod(result.Method)} · {FormatAllocation(result.AllocationOrder)}";

        var kpis = new (string Label, decimal Val)[]
        {
            ("Ukupno fakturisano (glavnica)", result.TotalInvoiced),
            ("Ukupno troškova", result.TotalExpenses),
            ("Ukupno uplaćeno", result.TotalPaid),
            ("Preostala glavnica", result.RemainingPrincipal),
            ("Ukupno obračunata kamata", result.TotalAccruedInterest),
            ("Plaćena kamata", result.PaidInterest),
            ("Preostala kamata", result.RemainingInterest),
            ("Preostali troškovi", result.RemainingExpenses),
            ("UKUPAN DUG NA DAN OBRAČUNA", result.GrandTotalDue)
        };

        var row = 9;
        foreach (var (label, val) in kpis)
        {
            wsSum.Cell(row, 1).Value = label;
            wsSum.Cell(row, 2).Value = val;
            wsSum.Cell(row, 2).Style.NumberFormat.Format = "#,##0.00";
            if (row == 9 + kpis.Length - 1)
            {
                wsSum.Cell(row, 1).Style.Font.Bold = true;
                wsSum.Cell(row, 2).Style.Font.Bold = true;
            }
            row++;
        }

        row += 2;
        string[] invHeaders = ["Broj računa", "Datum izdavanja", "Dospijeće", "Iznos", "Plaćena glavnica", "Preostala glavnica", "Dani kašnjenja", "Obračunata kamata", "Preostala kamata", "Status"];
        for (var i = 0; i < invHeaders.Length; i++)
        {
            wsSum.Cell(row, i + 1).Value = invHeaders[i];
            wsSum.Cell(row, i + 1).Style.Font.Bold = true;
            wsSum.Cell(row, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#0d5a66");
            wsSum.Cell(row, i + 1).Style.Font.FontColor = XLColor.White;
        }
        row++;

        foreach (var inv in result.InvoiceSummaries)
        {
            wsSum.Cell(row, 1).Value = inv.InvoiceNumber;
            wsSum.Cell(row, 2).Value = inv.IssueDate.ToString("dd.MM.yyyy");
            wsSum.Cell(row, 3).Value = inv.DueDate.ToString("dd.MM.yyyy");
            wsSum.Cell(row, 4).Value = inv.OriginalAmount;
            wsSum.Cell(row, 5).Value = inv.PaidPrincipal;
            wsSum.Cell(row, 6).Value = inv.RemainingPrincipal;
            wsSum.Cell(row, 7).Value = inv.DelayDays;
            wsSum.Cell(row, 8).Value = inv.AccruedInterest;
            wsSum.Cell(row, 9).Value = inv.RemainingInterest;
            wsSum.Cell(row, 10).Value = inv.Status;
            foreach (var c in new[] { 4, 5, 6, 8, 9 })
                wsSum.Cell(row, c).Style.NumberFormat.Format = "#,##0.00";
            row++;
        }
        wsSum.Columns().AdjustToContents();

        // 2. Hronološki obračun (Kamatni list)
        var wsLog = wb.Worksheets.Add("Kamatni list");
        string[] cols = ["R.br.", "Od", "Do", "Dani", "Dokument", "Opis", "Duguje", "Potražuje", "Osnovica", "Stopa %", "Kamata perioda", "Neplaćena kamata", "Ukupan saldo"];
        for (var i = 0; i < cols.Length; i++)
        {
            wsLog.Cell(1, i + 1).Value = cols[i];
            wsLog.Cell(1, i + 1).Style.Font.Bold = true;
            wsLog.Cell(1, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#0d5a66");
            wsLog.Cell(1, i + 1).Style.Font.FontColor = XLColor.White;
        }

        var lr = 2;
        foreach (var t in result.TimelineRows)
        {
            wsLog.Cell(lr, 1).Value = t.Sequence;
            wsLog.Cell(lr, 2).Value = t.PeriodFrom.ToString("dd.MM.yyyy");
            wsLog.Cell(lr, 3).Value = t.PeriodTo.ToString("dd.MM.yyyy");
            wsLog.Cell(lr, 4).Value = t.Days;
            wsLog.Cell(lr, 5).Value = t.DocumentNumber;
            wsLog.Cell(lr, 6).Value = t.Description;
            wsLog.Cell(lr, 7).Value = t.DebitAmount;
            wsLog.Cell(lr, 8).Value = t.CreditAmount;
            wsLog.Cell(lr, 9).Value = t.PrincipalBase;
            wsLog.Cell(lr, 10).Value = t.AnnualRatePct;
            wsLog.Cell(lr, 11).Value = t.PeriodInterest;
            wsLog.Cell(lr, 12).Value = t.CumulativeUnpaidInterest;
            wsLog.Cell(lr, 13).Value = t.TotalBalance;

            foreach (var c in new[] { 7, 8, 9, 10, 11, 12, 13 })
                wsLog.Cell(lr, c).Style.NumberFormat.Format = "#,##0.00";
            lr++;
        }
        wsLog.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportToPdf(InterestStatementResult result)
    {
        var accent = "#0d5a66";
        var rule = "#d8e1e2";
        var surface2 = "#edf2f2";

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#131d1f"));

                page.Header().Column(col =>
                {
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("KAMATNI LIST — OBRAČUN ZATEZNE / UGOVORNE KAMATE").Bold().FontSize(13).FontColor(accent);
                            c.Item().Text($"Predmet: {result.CaseNumber} · {result.Title}").FontSize(9.5f).SemiBold();
                        });
                        r.ConstantItem(170).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Datum obračuna: {result.CalculationDate:dd.MM.yyyy}").SemiBold();
                            c.Item().Text($"Valuta: {result.Currency}").FontColor("#4c5f62");
                        });
                    });

                    col.Item().PaddingTop(6).LineHorizontal(1).LineColor(accent);

                    col.Item().PaddingTop(6).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("POVJERILAC").FontSize(7.5f).FontColor("#4c5f62").SemiBold();
                            c.Item().Text(result.CreditorName).SemiBold();
                            c.Item().Text($"JIB: {result.CreditorJib}" + (string.IsNullOrWhiteSpace(result.CreditorAddress) ? "" : $" · {result.CreditorAddress}"));
                        });
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("DUŽNIK / PARTNER").FontSize(7.5f).FontColor("#4c5f62").SemiBold();
                            c.Item().Text(result.PartnerName).SemiBold();
                            c.Item().Text((string.IsNullOrWhiteSpace(result.PartnerJib) ? "" : $"JIB: {result.PartnerJib}") +
                                          (string.IsNullOrWhiteSpace(result.PartnerAddress) ? "" : $" · {result.PartnerAddress}"));
                        });
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("PARAMETRI OBRAČUNA").FontSize(7.5f).FontColor("#4c5f62").SemiBold();
                            c.Item().Text($"Stopa: {FormatRateType(result.RateType, result.CustomAnnualRatePct)}");
                            c.Item().Text($"Metod: {FormatMethod(result.Method)} · {FormatAllocation(result.AllocationOrder)}");
                        });
                    });
                });

                page.Content().PaddingTop(10).Column(col =>
                {
                    // Rekapitulacija
                    col.Item().Background(surface2).Border(0.5f).BorderColor(rule).Padding(8).Row(r =>
                    {
                        AddKpi(r, "Fakturisano", Fmt(result.TotalInvoiced, result.Currency));
                        AddKpi(r, "Uplaćeno", Fmt(result.TotalPaid, result.Currency));
                        AddKpi(r, "Preostala glavnica", Fmt(result.RemainingPrincipal, result.Currency));
                        AddKpi(r, "Obračunata kamata", Fmt(result.TotalAccruedInterest, result.Currency));
                        AddKpi(r, "Preostala kamata", Fmt(result.RemainingInterest, result.Currency));
                        AddKpi(r, "UKUPAN DUG", Fmt(result.GrandTotalDue, result.Currency), highlight: true, accent);
                    });

                    col.Item().PaddingTop(10).Text("Hronološki pregled obračuna kamate").SemiBold().FontSize(10);

                    col.Item().PaddingTop(4).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(26);
                            columns.ConstantColumn(56);
                            columns.ConstantColumn(56);
                            columns.ConstantColumn(30);
                            columns.ConstantColumn(72);
                            columns.RelativeColumn(2.2f);
                            columns.ConstantColumn(65);
                            columns.ConstantColumn(65);
                            columns.ConstantColumn(65);
                            columns.ConstantColumn(42);
                            columns.ConstantColumn(62);
                            columns.ConstantColumn(68);
                        });

                        table.Header(h =>
                        {
                            string[] headers = ["#", "Od", "Do", "Dani", "Dokument", "Opis", "Duguje", "Potražuje", "Osnovica", "Stopa", "Kamata", "Ukupno"];
                            for (var i = 0; i < headers.Length; i++)
                            {
                                var isNum = i is 0 or 3 or >= 6;
                                var cell = h.Cell().Background(accent).Padding(4);
                                var txt = cell.Text(headers[i]).FontColor(Colors.White).SemiBold().FontSize(7.5f);
                                if (isNum) txt.AlignRight();
                            }
                        });

                        foreach (var row in result.TimelineRows)
                        {
                            var bg = row.EventType is "RACUN" or "UPLATA" ? surface2 : Colors.White.ToString();
                            AddCell(table, row.Sequence.ToString(), true, bg, rule);
                            AddCell(table, row.PeriodFrom.ToString("dd.MM.yyyy"), false, bg, rule);
                            AddCell(table, row.PeriodTo.ToString("dd.MM.yyyy"), false, bg, rule);
                            AddCell(table, row.Days > 0 ? row.Days.ToString() : "—", true, bg, rule);
                            AddCell(table, row.DocumentNumber, false, bg, rule);
                            AddCell(table, row.Description, false, bg, rule);
                            AddCell(table, row.DebitAmount > 0 ? FmtNum(row.DebitAmount) : "—", true, bg, rule);
                            AddCell(table, row.CreditAmount > 0 ? FmtNum(row.CreditAmount) : "—", true, bg, rule);
                            AddCell(table, FmtNum(row.PrincipalBase), true, bg, rule);
                            AddCell(table, $"{row.AnnualRatePct:0.##} %", true, bg, rule);
                            AddCell(table, row.PeriodInterest > 0 ? FmtNum(row.PeriodInterest) : "—", true, bg, rule);
                            AddCell(table, FmtNum(row.TotalBalance), true, bg, rule);
                        }
                    });
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"Generisano u BizTools OS · Kamatni list · {DateTime.Now:dd.MM.yyyy. HH:mm}").FontSize(7.5f).FontColor("#7c8c8e");
                    r.ConstantItem(100).AlignRight().Text(x =>
                    {
                        x.Span("Strana ").FontSize(7.5f);
                        x.CurrentPageNumber().FontSize(7.5f);
                        x.Span(" / ").FontSize(7.5f);
                        x.TotalPages().FontSize(7.5f);
                    });
                });
            });
        });

        return doc.GeneratePdf();
    }

    private static void AddKpi(RowDescriptor r, string label, string val, bool highlight = false, string accent = "#0d5a66")
    {
        r.RelativeItem().Column(c =>
        {
            c.Item().Text(label).FontSize(7.5f).FontColor("#4c5f62");
            var t = c.Item().Text(val).FontSize(highlight ? 10 : 9).SemiBold();
            if (highlight) t.FontColor(accent);
        });
    }

    private static void AddCell(TableDescriptor table, string value, bool alignRight, string bg, string rule)
    {
        var cell = table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(rule).PaddingHorizontal(4).PaddingVertical(3);
        var t = cell.Text(value).FontSize(7.8f);
        if (alignRight) t.AlignRight();
    }

    private static string FmtNum(decimal v) => v.ToString("#,##0.00", BsCulture);
    private static string Fmt(decimal v, string curr) => $"{FmtNum(v)} {curr}";

    private static string FormatRateType(InterestRateType t, decimal? custom) => t switch
    {
        InterestRateType.StatutoryFBiH => "Zakonska zatezna kamata — FBiH",
        InterestRateType.StatutoryRS => "Zakonska zatezna kamata — RS",
        InterestRateType.StatutoryBrcko => "Zakonska zatezna kamata — Brčko distrikt",
        InterestRateType.ContractualFixed => $"Ugovorna fiksna stopa ({custom:0.##} %)",
        _ => t.ToString()
    };

    private static string FormatMethod(InterestCalculationMethod m) =>
        m == InterestCalculationMethod.Proportional ? "Proporcionalni" : "Konformni";

    private static string FormatAllocation(PaymentAllocationOrder o) => o switch
    {
        PaymentAllocationOrder.LegalZoo313 => "ZOO čl. 313 (troškovi → kamata → glavnica)",
        PaymentAllocationOrder.PrincipalFirst => "Prvo glavnica (FIFO)",
        PaymentAllocationOrder.LinkedInvoiceThenFifo => "Vezani račun → FIFO",
        _ => o.ToString()
    };
}
