using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using BizTools.Modules.Bilans.Infrastructure.Exports;
using ClosedXML.Excel;
using Xunit;

namespace BizTools.Modules.Bilans.Tests;

public sealed class OfficialStatutoryFormsUnitTests
{
    [Theory]
    [InlineData(Jurisdiction.FBiH, StatementType.BalanceSheet, 113, false, "060", "149")]
    [InlineData(Jurisdiction.FBiH, StatementType.IncomeStatement, 145, false, null, null)]
    [InlineData(Jurisdiction.RS, StatementType.BalanceSheet, 137, true, "066", "169")]
    [InlineData(Jurisdiction.RS, StatementType.IncomeStatement, 124, false, null, null)]
    [InlineData(Jurisdiction.BrckoDistrikt, StatementType.BalanceSheet, 135, true, "065", "166")]
    [InlineData(Jurisdiction.BrckoDistrikt, StatementType.IncomeStatement, 108, false, null, null)]
    public void OfficialSchemas_HaveCompleteOfficialAopDefinitions(
        Jurisdiction jurisdiction,
        StatementType statementType,
        int expectedLineCount,
        bool expectedGrossAllowance,
        string? expectedAssetsAop,
        string? expectedLiabEqAop)
    {
        var schema = OfficialStatutorySchemas.GetSchema(jurisdiction, statementType);

        Assert.Equal(expectedLineCount, schema.Lines.Count);
        Assert.Equal(expectedGrossAllowance, schema.HasGrossAllowanceColumns);
        Assert.Equal(expectedAssetsAop, schema.TotalAssetsAop);
        Assert.Equal(expectedLiabEqAop, schema.TotalLiabilitiesAndEquityAop);
        Assert.Equal(schema.Lines.Count, schema.Lines.Select(l => l.AopCode).Distinct().Count());
    }

    [Fact]
    public void FillFiaTemplateXlsx_FillsOnlyUnlockedDetailCells_AndPreservesLockedFormulasAndHiddenBarcodeSheet()
    {
        // Kreiraj simulirani personalizovani FIA JIB.xlsx sa zaključanim formulama i skrivenim listom za barkod/JIB+
        using var templateMs = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var wsBs = wb.Worksheets.Add("BS");
            wsBs.Cell("A1").Value = "Pozicija";
            wsBs.Cell("B1").Value = "Oznaka za AOP";
            wsBs.Cell("C1").Value = "Tekuća godina";
            wsBs.Cell("D1").Value = "Prethodna godina";

            wsBs.Cell("A2").Value = "Gotovina i gotovinski ekvivalenti";
            wsBs.Cell("B2").Value = "057";
            wsBs.Cell("C2").Style.Protection.SetLocked(false);
            wsBs.Cell("D2").Style.Protection.SetLocked(false);

            wsBs.Cell("A3").Value = "UKUPNO IMOVINA";
            wsBs.Cell("B3").Value = "060";
            wsBs.Cell("C3").FormulaA1 = "=C2";
            wsBs.Cell("C3").Style.Protection.SetLocked(true);
            wsBs.Cell("D3").FormulaA1 = "=D2";
            wsBs.Cell("D3").Style.Protection.SetLocked(true);

            wsBs.Cell("A4").Value = "Udjeli članova d.o.o.";
            wsBs.Cell("B4").Value = "104";
            wsBs.Cell("C4").Style.Protection.SetLocked(false);
            wsBs.Cell("D4").Style.Protection.SetLocked(false);

            wsBs.Cell("A5").Value = "Obaveze prema dobavljačima";
            wsBs.Cell("B5").Value = "136";
            wsBs.Cell("C5").Style.Protection.SetLocked(false);
            wsBs.Cell("D5").Style.Protection.SetLocked(false);

            wsBs.Cell("A6").Value = "UKUPNO KAPITAL I OBAVEZE";
            wsBs.Cell("B6").Value = "149";
            wsBs.Cell("C6").FormulaA1 = "=C4+C5";
            wsBs.Cell("C6").Style.Protection.SetLocked(true);

            wsBs.Protect("fia_lock");

            // Skriveni FIA list sa kontrolnim barkodom i 22-cifrenim JIB+
            var wsHidden = wb.Worksheets.Add("FIA_Barkod");
            wsHidden.Cell("A1").Value = "4200123456789000123456";
            wsHidden.Visibility = XLWorksheetVisibility.VeryHidden;

            wb.SaveAs(templateMs);
        }

        templateMs.Position = 0;

        var header = new OfficialStatutoryHeaderDto(
            Guid.NewGuid(), "Test FBiH d.o.o.", "4200123456789", "11223344", "46.90",
            "Zmaja od Bosne 1", "Sarajevo", "Novo Sarajevo", "1610000000000011",
            "Amir Direktor", "Lejla Računovođa", "CR-9876",
            Jurisdiction.FBiH, EntitySizeCategory.Small, "BAM",
            Guid.NewGuid(), "2026 (Godišnji)", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            null, "Početno stanje", "FIA FBiH", "Sl. novine FBiH 81/21 i 102/22");

        var bs = new OfficialStatutoryStatementResult(
            "FBIH_OFFICIAL_BS_2025", "BILANS STANJA", StatementType.BalanceSheet, Jurisdiction.FBiH, false, header,
            [
                new("057", "Gotovina", "20", "AKTIVA", OfficialLineKind.Detail, 2, 0m, 0m, 25000m, 10000m, 15000m, 150m, null, null, []),
                new("060", "UKUPNO IMOVINA", "", "AKTIVA", OfficialLineKind.Total, 0, 0m, 0m, 25000m, 10000m, 15000m, 150m, "001+035+036", null, []),
                new("104", "Udjeli članova d.o.o.", "302", "PASIVA", OfficialLineKind.Detail, 2, 0m, 0m, 20000m, 10000m, 10000m, 100m, null, null, []),
                new("136", "Dobavljači", "432", "PASIVA", OfficialLineKind.Detail, 2, 0m, 0m, 5000m, 0m, 5000m, null, null, null, []),
                new("149", "UKUPNO KAPITAL I OBAVEZE", "", "PASIVA", OfficialLineKind.Total, 0, 0m, 0m, 25000m, 10000m, 15000m, 150m, "123+148", null, []),
            ],
            25000m, 25000m, 0m, true, false, 0m, false, null, true, 0, [], [], DateTimeOffset.UtcNow);

        var bu = new OfficialStatutoryStatementResult(
            "FBIH_OFFICIAL_BU_2025", "BILANS USPJEHA", StatementType.IncomeStatement, Jurisdiction.FBiH, false, header,
            [], null, null, null, true, false, 0m, false, null, false, 0, [], [], DateTimeOffset.UtcNow);

        var exporter = new OfficialStatutoryExporter();
        var (bytes, fileName, _, filledCells) = exporter.FillFiaTemplateXlsx(new OfficialStatutoryPackageResult(bs, bu), templateMs, "4200123456789.xlsx");

        Assert.EndsWith("_POPUNJENO.xlsx", fileName);
        Assert.Equal(6, filledCells); // 3 detail rows × 2 columns (Tekuća + Prethodna)

        using var outWb = new XLWorkbook(new MemoryStream(bytes));
        var outBs = outWb.Worksheet("BS");
        Assert.Equal(25000m, outBs.Cell("C2").GetValue<decimal>());
        Assert.Equal(10000m, outBs.Cell("D2").GetValue<decimal>());
        Assert.Equal(20000m, outBs.Cell("C4").GetValue<decimal>());
        Assert.Equal(5000m, outBs.Cell("C5").GetValue<decimal>());

        // Zaključane formule NIKAD ne smiju biti pregažene!
        Assert.True(outBs.Cell("C3").HasFormula);
        Assert.Equal("C2", outBs.Cell("C3").FormulaA1);
        Assert.True(outBs.Cell("C6").HasFormula);
        Assert.Equal("C4+C5", outBs.Cell("C6").FormulaA1);

        // Skriveni FIA list i 22-cifreni JIB+ moraju ostati 100% netaknuti!
        var outHidden = outWb.Worksheet("FIA_Barkod");
        Assert.Equal(XLWorksheetVisibility.VeryHidden, outHidden.Visibility);
        Assert.Equal("4200123456789000123456", outHidden.Cell("A1").GetString());
    }
}

public sealed class OfficialStatutoryIntegrationTests : IClassFixture<BilansPostgresWebApplicationFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public OfficialStatutoryIntegrationTests(BilansPostgresWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    private async Task LoginAdminAsync()
    {
        var resp = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = "AdminTest123!",
            rememberMe = false
        });
        if (!resp.IsSuccessStatusCode)
        {
            resp = await _client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email = "admin@biztools.ba",
                password = "AdminNova123!",
                rememberMe = false
            });
        }
        resp.EnsureSuccessStatusCode();
        var me = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        if (me.GetProperty("mustChangePassword").GetBoolean())
        {
            var ch = await _client.PostAsJsonAsync("/api/v1/auth/change-password", new
            {
                currentPassword = "AdminTest123!",
                newPassword = "AdminNova123!"
            });
            ch.EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task OfficialStatements_AllThreeJurisdictions_ComputeBalanceAndExportOfficialFiles()
    {
        await LoginAdminAsync();

        // ─── 1. BRČKO DISTRIKT BiH (DFBD): Bruto/IV/Neto + Overdraft Reclassification + Unclosed 5/6 + Opening Compare ───
        var bdTenantId = await CreateTenantWithStatutoryHeaderAsync(
            code: $"BD{Guid.NewGuid():N}"[..10],
            name: "Posavina Trade d.o.o. Brčko",
            jib: "4600123456789",
            jurisdiction: "BrckoDistrikt",
            mb: "11002233",
            kd: "46.90",
            municipality: "Brčko distrikt BiH",
            director: "Marko Marković",
            accountant: "Ana Računovođa",
            license: "CR-BD-101",
            bankAccount: "5550001112223334");

        var bdPeriodId = await CreateFiscalPeriodAsync(bdTenantId, 2026, 0);

        await UploadTrialBalanceRowsAsync(bdTenantId, bdPeriodId, "bd_2026.csv",
        [
            new { accountCode = "021", accountName = "Građevinski objekti", openDebit = 100000m, openCredit = 0m, periodDebit = 0m, periodCredit = 0m, closeDebit = 100000m, closeCredit = 0m },
            new { accountCode = "029", accountName = "Ispravka vrijednosti objekata", openDebit = 0m, openCredit = 20000m, periodDebit = 0m, periodCredit = 5000m, closeDebit = 0m, closeCredit = 25000m },
            new { accountCode = "200", accountName = "Transakcijski račun (overdraft)", openDebit = 5000m, openCredit = 0m, periodDebit = 0m, periodCredit = 11998.51m, closeDebit = 0m, closeCredit = 6998.51m },
            new { accountCode = "211", accountName = "Kupci u zemlji", openDebit = 0m, openCredit = 0m, periodDebit = 41998.51m, periodCredit = 0m, closeDebit = 41998.51m, closeCredit = 0m },
            new { accountCode = "302", accountName = "Udjeli članova d.o.o.", openDebit = 0m, openCredit = 85000m, periodDebit = 0m, periodCredit = 0m, closeDebit = 0m, closeCredit = 85000m },
            new { accountCode = "432", accountName = "Dobavljači u zemlji", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 15000m, closeDebit = 0m, closeCredit = 15000m },
            new { accountCode = "601", accountName = "Prihodi od prodaje robe", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 50000m, closeDebit = 0m, closeCredit = 50000m },
            new { accountCode = "501", accountName = "Nabavna vrijednost prodate robe", openDebit = 0m, openCredit = 0m, periodDebit = 30000m, periodCredit = 0m, closeDebit = 30000m, closeCredit = 0m },
            new { accountCode = "520", accountName = "Troškovi bruto plata", openDebit = 0m, openCredit = 0m, periodDebit = 10000m, periodCredit = 0m, closeDebit = 10000m, closeCredit = 0m },
        ]);

        // Bez reklasifikacije overdraft-a: treba upozorenje NEGATIVE_CASH_OVERDRAFT, ali i dalje Aktiva == Pasiva!
        var bdBsRaw = await GetOfficialStatementAsync(bdTenantId, bdPeriodId, "BalanceSheet", reclassifyOverdraft: false);
        Assert.Equal("DFBD_OFFICIAL_BS_2025", bdBsRaw.SchemaCode);
        Assert.True(bdBsRaw.HasGrossAllowanceColumns);
        Assert.True(bdBsRaw.IsBalanced, $"Assets={bdBsRaw.TotalAssets}, LiabEq={bdBsRaw.TotalLiabilitiesAndEquity}, Diff={bdBsRaw.BalanceDifference}, UnclosedApplied={bdBsRaw.UnclosedResultApplied}, Unclosed={bdBsRaw.UnclosedNetResultAmount}, Unmapped={bdBsRaw.UnmappedAccountsCount}, Warnings={string.Join(",", bdBsRaw.Warnings.Select(w => w.Code))}");
        Assert.True(bdBsRaw.UnclosedResultApplied);
        Assert.Equal(10000m, bdBsRaw.UnclosedNetResultAmount);
        Assert.True(bdBsRaw.CompareFromOpeningBalance);
        Assert.Contains(bdBsRaw.Warnings, w => w.Code == "NEGATIVE_CASH_OVERDRAFT");
        Assert.Equal("11002233", bdBsRaw.Header.RegistrationNumberMb);
        Assert.Equal("CR-BD-101", bdBsRaw.Header.AccountantLicenseNumber);

        // Provjeri Bruto / Ispravka / Neto na AOP 008 (Nekretnine, postrojenja i oprema: Bruto 100.000, IV 25.000, Neto 75.000)
        var bdAop008 = bdBsRaw.Lines.Single(l => l.AopCode == "008");
        Assert.Equal(100000m, bdAop008.GrossAmount);
        Assert.Equal(25000m, bdAop008.AllowanceAmount);
        Assert.Equal(75000m, bdAop008.NetAmount);
        Assert.Equal(80000m, bdAop008.PriorAmount); // Početno stanje: 100.000 - 20.000 = 80.000

        // Sa reklasifikacijom overdraft-a: gotovina AOP 045 = 0, kratkoročni krediti AOP 144 = 6998.51, Aktiva == Pasiva!
        var bdBsReclass = await GetOfficialStatementAsync(bdTenantId, bdPeriodId, "BalanceSheet", reclassifyOverdraft: true);
        Assert.True(bdBsReclass.IsBalanced);
        Assert.True(bdBsReclass.OverdraftReclassified);
        Assert.Equal(6998.51m, bdBsReclass.OverdraftReclassifiedAmount);
        Assert.Equal(0m, bdBsReclass.Lines.Single(l => l.AopCode == "045").NetAmount);
        Assert.Equal(6998.51m, bdBsReclass.Lines.Single(l => l.AopCode == "144").NetAmount);

        // Zvanični DFBD XLSX & PDF export
        var bdXlsxResp = await _client.GetAsync($"/api/v1/bilans/reports/official/export/xlsx?tenantId={bdTenantId}&fiscalPeriodId={bdPeriodId}&statementType=BalanceSheet&reclassifyOverdraft=true");
        bdXlsxResp.EnsureSuccessStatusCode();
        var bdXlsxBytes = await bdXlsxResp.Content.ReadAsByteArrayAsync();
        using (var bdWb = new XLWorkbook(new MemoryStream(bdXlsxBytes)))
        {
            Assert.True(bdWb.Worksheets.Contains("Bilans stanja"));
            Assert.True(bdWb.Worksheets.Contains("Bilans uspjeha"));
            Assert.True(bdWb.Worksheets.Contains("Kontrole predaje"));
        }

        var bdPdfResp = await _client.GetAsync($"/api/v1/bilans/reports/official/export/pdf?tenantId={bdTenantId}&fiscalPeriodId={bdPeriodId}&statementType=BalanceSheet");
        bdPdfResp.EnsureSuccessStatusCode();
        var bdPdfBytes = await bdPdfResp.Content.ReadAsByteArrayAsync();
        Assert.True(bdPdfBytes.Length > 2000);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bdPdfBytes, 0, 4));

        // ─── 2. REPUBLIKA SRPSKA (APIF): Pravi ugrađeni rs_2025_v4.xlsx + očuvane formule + APIF_import ───
        var rsTenantId = await CreateTenantWithStatutoryHeaderAsync(
            code: $"RS{Guid.NewGuid():N}"[..10],
            name: "Krajina Promet d.o.o. Banja Luka",
            jib: "4400987654321",
            jurisdiction: "RS",
            mb: "11223344",
            kd: "46.90",
            municipality: "Banja Luka",
            director: "Petar Petrović",
            accountant: "Jelena Certifikovani",
            license: "CR-RS-555",
            bankAccount: "5510001122334455");

        var rsPeriodId = await CreateFiscalPeriodAsync(rsTenantId, 2026, 0);

        await UploadTrialBalanceRowsAsync(rsTenantId, rsPeriodId, "rs_2026.csv",
        [
            new { accountCode = "022", accountName = "Postrojenja i oprema", openDebit = 50000m, openCredit = 0m, periodDebit = 0m, periodCredit = 0m, closeDebit = 50000m, closeCredit = 0m },
            new { accountCode = "029", accountName = "Ispravka vrijednosti opreme", openDebit = 0m, openCredit = 10000m, periodDebit = 0m, periodCredit = 5000m, closeDebit = 0m, closeCredit = 15000m },
            new { accountCode = "201", accountName = "Kupci u zemlji", openDebit = 0m, openCredit = 0m, periodDebit = 30000m, periodCredit = 0m, closeDebit = 30000m, closeCredit = 0m },
            new { accountCode = "241", accountName = "Tekući računi (RS gotovina)", openDebit = 20000m, openCredit = 0m, periodDebit = 15000m, periodCredit = 0m, closeDebit = 35000m, closeCredit = 0m },
            new { accountCode = "302", accountName = "Udjeli d.o.o.", openDebit = 0m, openCredit = 60000m, periodDebit = 0m, periodCredit = 0m, closeDebit = 0m, closeCredit = 60000m },
            new { accountCode = "432", accountName = "Dobavljači u zemlji", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 20000m, closeDebit = 0m, closeCredit = 20000m },
            new { accountCode = "601", accountName = "Prihodi od prodaje robe", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 60000m, closeDebit = 0m, closeCredit = 60000m },
            new { accountCode = "501", accountName = "Nabavna vrijednost prodate robe", openDebit = 0m, openCredit = 0m, periodDebit = 40000m, periodCredit = 0m, closeDebit = 40000m, closeCredit = 0m },
        ]);

        var rsBs = await GetOfficialStatementAsync(rsTenantId, rsPeriodId, "BalanceSheet");
        Assert.Equal("RS_OFFICIAL_BS_2025", rsBs.SchemaCode);
        Assert.True(rsBs.IsBalanced);
        Assert.Equal(100000m, rsBs.TotalAssets);
        Assert.Equal(20000m, rsBs.Lines.Single(l => l.AopCode == "126").NetAmount);

        var rsXlsxResp = await _client.GetAsync($"/api/v1/bilans/reports/official/export/xlsx?tenantId={rsTenantId}&fiscalPeriodId={rsPeriodId}&statementType=BalanceSheet");
        rsXlsxResp.EnsureSuccessStatusCode();
        var rsXlsxBytes = await rsXlsxResp.Content.ReadAsByteArrayAsync();
        using (var rsWb = new XLWorkbook(new MemoryStream(rsXlsxBytes)))
        {
            Assert.True(rsWb.Worksheets.Contains("Биланс стања"));
            Assert.True(rsWb.Worksheets.Contains("Биланс успјеха"));
            Assert.True(rsWb.Worksheets.Contains("APIF_import"));

            var wsBs = rsWb.Worksheet("Биланс стања");
            Assert.Equal("Krajina Promet d.o.o. Banja Luka", wsBs.Cell("C4").GetString());
            var jibDigits = string.Concat("GHIJKLMNOPQRS".Select(c => wsBs.Cell($"{c}9").GetString()));
            Assert.Equal("4400987654321", jibDigits);
            Assert.True(wsBs.Cell("J25").HasFormula);
            Assert.True(wsBs.Cell("P99").HasFormula);
            Assert.True(wsBs.Cell("P168").HasFormula);
            Assert.Equal(35000m, wsBs.Cell("J89").GetValue<decimal>());

            var wsBu = rsWb.Worksheet("Биланс успјеха");
            Assert.True(wsBu.Cell("O22").HasFormula);
            Assert.Equal(60000m, wsBu.Cell("O25").GetValue<decimal>());
        }

        // ─── 3. FEDERACIJA BiH (FIA): 113 BS AOP + 145 BU AOP + Neto kursne razlike (662 vs 562) ───
        var fbihTenantId = await CreateTenantWithStatutoryHeaderAsync(
            code: $"FB{Guid.NewGuid():N}"[..10],
            name: "Bosna Digital d.o.o. Sarajevo",
            jib: "4200555666777",
            jurisdiction: "FBiH",
            mb: "12345678",
            kd: "62.01",
            municipality: "Centar Sarajevo",
            director: "Emir Direktor",
            accountant: "Selma Računovođa",
            license: "CR-FBIH-777",
            bankAccount: "1610001234567890");

        var fbihPeriodId = await CreateFiscalPeriodAsync(fbihTenantId, 2026, 0);

        await UploadTrialBalanceRowsAsync(fbihTenantId, fbihPeriodId, "fbih_2026.csv",
        [
            new { accountCode = "200", accountName = "Transakcijski račun", openDebit = 10000m, openCredit = 0m, periodDebit = 42000m, periodCredit = 0m, closeDebit = 52000m, closeCredit = 0m },
            new { accountCode = "302", accountName = "Udjeli članova d.o.o.", openDebit = 0m, openCredit = 10000m, periodDebit = 0m, periodCredit = 0m, closeDebit = 0m, closeCredit = 10000m },
            new { accountCode = "621", accountName = "Prihodi od usluga na domaćem tržištu", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 50000m, closeDebit = 0m, closeCredit = 50000m },
            new { accountCode = "520", accountName = "Bruto plaće", openDebit = 0m, openCredit = 0m, periodDebit = 10000m, periodCredit = 0m, closeDebit = 10000m, closeCredit = 0m },
            new { accountCode = "662", accountName = "Pozitivne kursne razlike", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 3000m, closeDebit = 0m, closeCredit = 3000m },
            new { accountCode = "562", accountName = "Negativne kursne razlike", openDebit = 0m, openCredit = 0m, periodDebit = 1000m, periodCredit = 0m, closeDebit = 1000m, closeCredit = 0m },
        ]);

        var fbihBu = await GetOfficialStatementAsync(fbihTenantId, fbihPeriodId, "IncomeStatement");
        Assert.Equal("FBIH_OFFICIAL_BU_2025", fbihBu.SchemaCode);
        Assert.Equal(145, fbihBu.Lines.Count);
        Assert.Equal(2000m, fbihBu.Lines.Single(l => l.AopCode == "249").NetAmount);
        Assert.Equal(0m, fbihBu.Lines.Single(l => l.AopCode == "306").NetAmount);
        Assert.Equal(42000m, fbihBu.Lines.Single(l => l.AopCode == "322").NetAmount);

        var fbihBs = await GetOfficialStatementAsync(fbihTenantId, fbihPeriodId, "BalanceSheet");
        Assert.Equal("FBIH_OFFICIAL_BS_2025", fbihBs.SchemaCode);
        Assert.Equal(113, fbihBs.Lines.Count);
        Assert.True(fbihBs.IsBalanced);
        Assert.Equal(52000m, fbihBs.TotalAssets);
        Assert.Equal(42000m, fbihBs.Lines.Single(l => l.AopCode == "117").NetAmount);
    }

    private async Task<Guid> CreateTenantWithStatutoryHeaderAsync(
        string code, string name, string jib, string jurisdiction,
        string mb, string kd, string municipality, string director,
        string accountant, string license, string bankAccount)
    {
        var resp = await _client.PostAsJsonAsync("/api/v1/tenants", new
        {
            code,
            name,
            taxIdJib = jib,
            jurisdiction,
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM",
            address = "Glavna 1",
            city = municipality,
            registrationNumberMb = mb,
            activityCodeKd = kd,
            municipality,
            directorName = director,
            accountantName = accountant,
            accountantLicenseNumber = license,
            bankAccountNumber = bankAccount
        });
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateFiscalPeriodAsync(Guid tenantId, int year, int month)
    {
        var resp = await _client.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year, month });
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private async Task UploadTrialBalanceRowsAsync(Guid tenantId, Guid periodId, string fileName, object[] rows)
    {
        var resp = await _client.PostAsJsonAsync("/api/v1/bilans/trial-balance/rows", new
        {
            tenantId,
            fiscalPeriodId = periodId,
            fileName,
            importMode = "Cumulative",
            rows
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
    }

    private async Task<OfficialStatutoryStatementResult> GetOfficialStatementAsync(
        Guid tenantId, Guid periodId, string statementType, bool? reclassifyOverdraft = null)
    {
        var url = $"/api/v1/bilans/reports/official?tenantId={tenantId}&fiscalPeriodId={periodId}&statementType={statementType}";
        if (reclassifyOverdraft.HasValue)
            url += $"&reclassifyOverdraft={(reclassifyOverdraft.Value ? "true" : "false")}";

        var resp = await _client.GetAsync(url);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<OfficialStatutoryStatementResult>(json, JsonOpts)!;
    }
}
