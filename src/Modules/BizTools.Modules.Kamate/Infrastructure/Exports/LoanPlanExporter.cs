using System.Globalization;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;

namespace BizTools.Modules.Kamate.Infrastructure.Exports;

public sealed class LoanPlanExporter
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    static LoanPlanExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] ExportToExcel(LoanCalculationResult result)
    {
        using var wb = new XLWorkbook();

        // 1. Sažetak kredita
        var wsSum = wb.Worksheets.Add("Sažetak kredita");
        wsSum.Cell(1, 1).Value = $"PLANER KREDITA — {result.Name} ({result.BankName})";
        wsSum.Cell(1, 1).Style.Font.Bold = true;
        wsSum.Cell(1, 1).Style.Font.FontSize = 14;

        var rows = new (string Label, object Value, string? Format)[]
        {
            ("Banka / Ponuda", $"{result.BankName} — {result.Name}", null),
            ("Valuta", result.Currency, null),
            ("Datum isplate", result.DisbursementDate.ToString("dd.MM.yyyy"), null),
            ("Iznos kredita (glavnica)", result.PrincipalAmount, "#,##0.00"),
            ("Neto isplaćeno klijentu", result.NetDisbursedAmount, "#,##0.00"),
            ("Rok otplate (mjeseci)", $"{result.ActualMonths} (ugovoreno {result.TermMonths})", null),
            ("Tip otplate", result.RepaymentType == LoanRepaymentType.Annuity ? "Jednaki anuiteti" : "Jednake glavnice", null),
            ("Nominalna kamatna stopa (NKS %)", result.NominalAnnualRatePct, "0.00"),
            ("Izračunati EKS (%)", result.ComputedEksPct, "0.00"),
            ("EKS po ponudi banke (%)", result.BankQuotedEksPct.HasValue ? result.BankQuotedEksPct.Value : "—", result.BankQuotedEksPct.HasValue ? "0.00" : null),
            ("Prva redovna mjesečna rata", result.FirstRegularInstallment, "#,##0.00"),
            ("Naknada za obradu kredita", result.ProcessingFeeTotal, "#,##0.00"),
            ("Ukupne mjesečne naknade", result.TotalMonthlyFees, "#,##0.00"),
            ("Ukupno osiguranje", result.TotalInsuranceCosts, "#,##0.00"),
            ("Ukupne naknade i troškovi", result.TotalFeesAndCosts, "#,##0.00"),
            ("Ukupna kamata", result.TotalInterest, "#,##0.00"),
            ("UKUPAN TROŠAK KREDITA (kamata + troškovi)", result.TotalCreditCost, "#,##0.00"),
            ("UKUPNO ZA VRATITI", result.TotalAmountRepaid, "#,##0.00")
        };

        var r = 3;
        foreach (var (label, val, fmt) in rows)
        {
            wsSum.Cell(r, 1).Value = label;
            if (val is decimal d)
                wsSum.Cell(r, 2).Value = d;
            else
                wsSum.Cell(r, 2).Value = val.ToString();

            if (fmt is not null)
                wsSum.Cell(r, 2).Style.NumberFormat.Format = fmt;

            if (r >= 3 + rows.Length - 2)
            {
                wsSum.Cell(r, 1).Style.Font.Bold = true;
                wsSum.Cell(r, 2).Style.Font.Bold = true;
            }
            r++;
        }

        wsSum.Cell(r + 1, 1).Value = "Ocjena ponude:";
        wsSum.Cell(r + 1, 1).Style.Font.Bold = true;
        wsSum.Cell(r + 1, 2).Value = result.AssessmentSummary;
        wsSum.Columns().AdjustToContents();

        // 2. Otplatni plan
        var wsPlan = wb.Worksheets.Add("Otplatni plan");
        string[] headers = ["R.br.", "Datum", "Stopa %", "Početno stanje", "Rata", "Glavnica", "Kamata", "Naknade", "Osiguranje", "Vanredna uplata", "Ukupan odljev", "Preostali dug"];
        for (var i = 0; i < headers.Length; i++)
        {
            wsPlan.Cell(1, i + 1).Value = headers[i];
            wsPlan.Cell(1, i + 1).Style.Font.Bold = true;
            wsPlan.Cell(1, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#0d5a66");
            wsPlan.Cell(1, i + 1).Style.Font.FontColor = XLColor.White;
        }

        var pr = 2;
        foreach (var item in result.Schedule)
        {
            wsPlan.Cell(pr, 1).Value = item.MonthNumber;
            wsPlan.Cell(pr, 2).Value = item.PaymentDate.ToString("dd.MM.yyyy");
            wsPlan.Cell(pr, 3).Value = item.AnnualRatePct;
            wsPlan.Cell(pr, 4).Value = item.OpeningBalance;
            wsPlan.Cell(pr, 5).Value = item.RegularInstallment;
            wsPlan.Cell(pr, 6).Value = item.PrincipalPaid;
            wsPlan.Cell(pr, 7).Value = item.InterestPaid;
            wsPlan.Cell(pr, 8).Value = item.MonthlyFee + item.ExtraPaymentFee;
            wsPlan.Cell(pr, 9).Value = item.InsuranceCost;
            wsPlan.Cell(pr, 10).Value = item.ExtraPayment;
            wsPlan.Cell(pr, 11).Value = item.TotalCashOutflow;
            wsPlan.Cell(pr, 12).Value = item.EndingBalance;

            for (var c = 3; c <= 12; c++)
                wsPlan.Cell(pr, c).Style.NumberFormat.Format = "#,##0.00";
            pr++;
        }
        wsPlan.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportToPdf(LoanCalculationResult result)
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
                            c.Item().Text("OTPLATNI PLAN KREDITA I OBRAČUN EKS").Bold().FontSize(13).FontColor(accent);
                            c.Item().Text($"{result.BankName} · {result.Name}").FontSize(9.5f).SemiBold();
                        });
                        r.ConstantItem(180).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Isplata: {result.DisbursementDate:dd.MM.yyyy}").SemiBold();
                            c.Item().Text($"Rok: {result.ActualMonths} mj. · {result.Currency}").FontColor("#4c5f62");
                        });
                    });
                    col.Item().PaddingTop(6).LineHorizontal(1).LineColor(accent);
                });

                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Item().Background(surface2).Border(0.5f).BorderColor(rule).Padding(8).Row(r =>
                    {
                        AddKpi(r, "Glavnica", Fmt(result.PrincipalAmount, result.Currency));
                        AddKpi(r, "Neto isplata", Fmt(result.NetDisbursedAmount, result.Currency));
                        AddKpi(r, "NKS / EKS", $"{result.NominalAnnualRatePct:0.00} % / {result.ComputedEksPct:0.00} %", true, accent);
                        AddKpi(r, "Mjesečna rata", Fmt(result.FirstRegularInstallment, result.Currency));
                        AddKpi(r, "Ukupna kamata", Fmt(result.TotalInterest, result.Currency));
                        AddKpi(r, "Naknade i troškovi", Fmt(result.TotalFeesAndCosts, result.Currency));
                        AddKpi(r, "Ukupno za vratiti", Fmt(result.TotalAmountRepaid, result.Currency), true, accent);
                    });

                    col.Item().PaddingTop(6).Text(result.AssessmentSummary).FontSize(8.5f).FontColor("#4c5f62");

                    col.Item().PaddingTop(10).Text("Mjesečni plan otplate").SemiBold().FontSize(10);

                    col.Item().PaddingTop(4).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(28);
                            columns.ConstantColumn(58);
                            columns.ConstantColumn(44);
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                            columns.RelativeColumn();
                        });

                        table.Header(h =>
                        {
                            string[] headers = ["Mj.", "Datum", "Stopa", "Početno", "Rata", "Glavnica", "Kamata", "Troškovi", "Uk. odljev", "Preostalo"];
                            for (var i = 0; i < headers.Length; i++)
                            {
                                var cell = h.Cell().Background(accent).Padding(4);
                                var t = cell.Text(headers[i]).FontColor(Colors.White).SemiBold().FontSize(7.5f);
                                if (i != 1) t.AlignRight();
                            }
                        });

                        foreach (var row in result.Schedule)
                        {
                            var bg = row.IsGracePeriod ? surface2 : Colors.White.ToString();
                            AddCell(table, row.MonthNumber.ToString(), true, bg, rule);
                            AddCell(table, row.PaymentDate.ToString("dd.MM.yyyy"), false, bg, rule);
                            AddCell(table, $"{row.AnnualRatePct:0.##} %", true, bg, rule);
                            AddCell(table, FmtNum(row.OpeningBalance), true, bg, rule);
                            AddCell(table, FmtNum(row.RegularInstallment), true, bg, rule);
                            AddCell(table, FmtNum(row.PrincipalPaid + row.ExtraPayment), true, bg, rule);
                            AddCell(table, FmtNum(row.InterestPaid), true, bg, rule);
                            AddCell(table, FmtNum(row.MonthlyFee + row.InsuranceCost + row.ExtraPaymentFee), true, bg, rule);
                            AddCell(table, FmtNum(row.TotalCashOutflow), true, bg, rule);
                            AddCell(table, FmtNum(row.EndingBalance), true, bg, rule);
                        }
                    });
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"Generisano u BizTools OS · Planer kredita · {DateTime.Now:dd.MM.yyyy. HH:mm}").FontSize(7.5f).FontColor("#7c8c8e");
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
            var t = c.Item().Text(val).FontSize(highlight ? 9.5f : 8.8f).SemiBold();
            if (highlight) t.FontColor(accent);
        });
    }

    private static void AddCell(TableDescriptor table, string value, bool alignRight, string bg, string rule)
    {
        var cell = table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(rule).PaddingHorizontal(4).PaddingVertical(2.5f);
        var t = cell.Text(value).FontSize(7.8f);
        if (alignRight) t.AlignRight();
    }

    private static string FmtNum(decimal v) => v.ToString("#,##0.00", BsCulture);
    private static string Fmt(decimal v, string curr) => $"{FmtNum(v)} {curr}";
}
