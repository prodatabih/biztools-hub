using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BizTools.Core.Tests;

/// <summary>
/// Međumodulski integracijski i MCP testovi (Faza 4):
/// - Bilans (IOpenItemsProvider) → Kamate (preview, idempotentni uvoz, obračun, MCP paritet)
/// - Kamate (ILoanScheduleProvider) → Bilans (projekcija kreditnih obaveza, idempotentni uvoz u budžet, MCP paritet)
/// - Event Bus in-app obavještenja i podsjetnici
/// - Graceful degradation kada se jedan modul isključi za firmu.
/// </summary>
[Collection("PostgresCore")]
public sealed class CrossModuleIntegrationTests(PostgresCoreWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Bilans_To_Kamate_OpenItems_EndToEnd_Idempotency_Notifications_And_UnifiedMcp()
    {
        using var adminClient = CreateCookieClient();
        await LoginAdminAsync(adminClient);

        var suffix = Random.Shared.NextInt64(100000, 999999).ToString();
        var tenantId = await CreateTenantAsync(adminClient, $"XM1-{suffix}", $"Firma XMod Alfa {suffix} d.o.o.", $"4209110{suffix}");

        var userEmail = $"xmod1.{suffix}@test.local";
        await CreateUserAndAssignTenantAsync(adminClient, userEmail, "Računovođa XMod 1", "XmodTest123!", tenantId);

        using var client = CreateCookieClient();
        await LoginAndChangePasswordAsync(client, userEmail, "XmodTest123!", "XmodTest1234!");

        // 1. Centralni partner u core.partners (validan 13-cifreni JIB)
        var partnerJib = $"420999{suffix}1";
        var partnerResp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/partners", new
        {
            code = $"KUP-{suffix}",
            name = "Kupac Integracija d.o.o.",
            taxIdJib = partnerJib,
            vatNumber = (string?)null,
            isCustomer = true,
            isSupplier = false,
            isBank = false,
            isInstitution = false,
            address = "Titova 1",
            city = "Sarajevo",
            country = "BiH",
            email = "kupac@test.local",
            phone = (string?)null,
            defaultPaymentTermsDays = 30,
            externalErpCode = (string?)null,
            internalNotes = (string?)null
        });
        Assert.Equal(HttpStatusCode.Created, partnerResp.StatusCode);
        var partnerDoc = await partnerResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var partnerId = partnerDoc.GetProperty("id").GetGuid();

        // 2. BILANS: kreiraj fiskalni period i uvezi analitičku karticu kupca (211001)
        var periodResp = await client.PostAsJsonAsync("/api/v1/bilans/periods", new
        {
            tenantId,
            year = 2025,
            month = 11
        });
        Assert.Equal(HttpStatusCode.Created, periodResp.StatusCode);
        var periodId = (await periodResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var ledgerResp = await client.PostAsJsonAsync("/api/v1/bilans/ledger/rows", new
        {
            tenantId,
            fiscalPeriodId = periodId,
            fileName = "kartica_kupac_integracija.csv",
            replaceExisting = true,
            rows = new object[]
            {
                new
                {
                    accountCode = "211001",
                    postingDate = "2025-05-02",
                    documentDate = "2025-05-02",
                    dueDate = "2025-06-01",
                    documentNumber = "RN-2025-01",
                    partnerId = partnerJib,
                    partnerName = "Kupac Integracija d.o.o.",
                    description = "Faktura za isporučenu robu 01",
                    debit = 10000m,
                    credit = 0m,
                    runningBalance = 10000m
                },
                new
                {
                    accountCode = "211001",
                    postingDate = "2025-06-01",
                    documentDate = "2025-06-01",
                    dueDate = "2025-07-01",
                    documentNumber = "RN-2025-02",
                    partnerId = partnerJib,
                    partnerName = "Kupac Integracija d.o.o.",
                    description = "Faktura za isporučenu robu 02",
                    debit = 5000m,
                    credit = 0m,
                    runningBalance = 15000m
                },
                new
                {
                    accountCode = "211001",
                    postingDate = "2025-08-01",
                    documentDate = "2025-08-01",
                    dueDate = (string?)null,
                    documentNumber = "IZV-2025-08",
                    partnerId = partnerJib,
                    partnerName = "Kupac Integracija d.o.o.",
                    description = "Djelimična uplata po izvodu",
                    debit = 0m,
                    credit = 4000m,
                    runningBalance = 11000m
                }
            }
        });
        Assert.Equal(HttpStatusCode.Created, ledgerResp.StatusCode);

        // 3. KAMATE: provjeri da je Bilans izložen kao aktivan IOpenItemsProvider
        var providersResp = await client.GetAsync($"/api/v1/tenants/{tenantId}/kamate/cases/open-items-providers");
        Assert.Equal(HttpStatusCode.OK, providersResp.StatusCode);
        var providers = await providersResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Contains(providers.EnumerateArray(), p =>
            string.Equals(p.GetProperty("moduleKey").GetString(), "bilans", StringComparison.OrdinalIgnoreCase));

        // 4. Kreiraj kamatni list za tog partnera
        var caseResp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/kamate/cases", new
        {
            caseNumber = $"KL-XM-{suffix}",
            title = "Naplata iz Bilansa",
            partnerId,
            calculationDate = "2025-11-30",
            rateType = "StatutoryFBiH",
            method = "Proportional",
            dayCount = "ActualActual",
            allocationOrder = "PrincipalFirst",
            capInterestAtPrincipal = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, caseResp.StatusCode);
        var caseId = (await caseResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        // 5. Preview otvorenih stavki iz Bilansa (sve 3 stavke su nove)
        var previewResp = await client.GetAsync($"/api/v1/tenants/{tenantId}/kamate/cases/{caseId}/open-items/preview?sourceModule=bilans");
        Assert.Equal(HttpStatusCode.OK, previewResp.StatusCode);
        var previewRows = await previewResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Equal(3, previewRows.GetArrayLength());
        Assert.All(previewRows.EnumerateArray(), row => Assert.False(row.GetProperty("alreadyImported").GetBoolean()));

        // 6. Prvi uvoz stavki iz Bilansa u Kamate
        var import1Resp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/kamate/cases/{caseId}/open-items/import", new
        {
            sourceModule = "bilans"
        });
        Assert.Equal(HttpStatusCode.OK, import1Resp.StatusCode);
        var import1 = await import1Resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Equal(2, import1.GetProperty("invoicesAdded").GetInt32());
        Assert.Equal(1, import1.GetProperty("paymentsAdded").GetInt32());
        Assert.Equal(0, import1.GetProperty("skippedDuplicates").GetInt32());

        // 7. Provjera oznake već uvezeno + IDEMPOTENTNOST (drugi uvoz ne smije praviti duplikate)
        var preview2Resp = await client.GetAsync($"/api/v1/tenants/{tenantId}/kamate/cases/{caseId}/open-items/preview?sourceModule=bilans");
        Assert.Equal(HttpStatusCode.OK, preview2Resp.StatusCode);
        var preview2Rows = await preview2Resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.All(preview2Rows.EnumerateArray(), row => Assert.True(row.GetProperty("alreadyImported").GetBoolean()));

        var import2Resp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/kamate/cases/{caseId}/open-items/import", new
        {
            sourceModule = "bilans"
        });
        Assert.Equal(HttpStatusCode.OK, import2Resp.StatusCode);
        var import2 = await import2Resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Equal(0, import2.GetProperty("invoicesAdded").GetInt32());
        Assert.Equal(0, import2.GetProperty("paymentsAdded").GetInt32());
        Assert.Equal(3, import2.GetProperty("skippedDuplicates").GetInt32());

        // 8. Deterministički obračun kamatnog lista
        var calcResp = await client.GetAsync($"/api/v1/tenants/{tenantId}/kamate/cases/{caseId}/calculate");
        Assert.Equal(HttpStatusCode.OK, calcResp.StatusCode);
        var calc = await calcResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Equal(11000m, calc.GetProperty("remainingPrincipal").GetDecimal());
        Assert.True(calc.GetProperty("totalAccruedInterest").GetDecimal() > 0m, "Obračunata zatezna kamata mora biti veća od 0.");
        Assert.True(calc.GetProperty("grandTotalDue").GetDecimal() > 11000m);

        // 9. ISTI TOK KROZ JEDINSTVENI /mcp ENDPOINT (drugi kamatni list za istog partnera)
        var mcpCaseResp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/kamate/cases", new
        {
            caseNumber = $"KL-MCP-{suffix}",
            title = "Naplata preko MCP-a",
            partnerId,
            calculationDate = "2025-11-30",
            rateType = "StatutoryFBiH",
            method = "Proportional",
            dayCount = "ActualActual",
            allocationOrder = "PrincipalFirst",
            capInterestAtPrincipal = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, mcpCaseResp.StatusCode);
        var mcpCaseId = (await mcpCaseResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var tokResp = await client.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = $"XMod MCP {suffix}" });
        Assert.Equal(HttpStatusCode.OK, tokResp.StatusCode);
        var bearer = (await tokResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("plaintextToken").GetString()!;

        using var mcpClient = factory.CreateClient();
        var mcpProvidersBody = await CallMcpToolAsync(mcpClient, bearer, 10, "kamate_izvori_otvorenih_stavki", new { firmaId = tenantId });
        Assert.Contains("bilans", mcpProvidersBody);

        var mcpPreviewBody = await CallMcpToolAsync(mcpClient, bearer, 11, "kamate_pregled_otvorenih_stavki", new
        {
            firmaId = tenantId,
            predmetId = mcpCaseId,
            izvorniModul = "bilans"
        });
        Assert.Contains("RN-2025-01", mcpPreviewBody);
        Assert.Contains("alreadyImported", mcpPreviewBody);

        var mcpImport1Json = ParseMcpToolJson(await CallMcpToolAsync(mcpClient, bearer, 12, "kamate_uvezi_otvorene_stavke", new
        {
            firmaId = tenantId,
            predmetId = mcpCaseId,
            izvorniModul = "bilans"
        }));
        Assert.Equal(2, mcpImport1Json.GetProperty("invoicesAdded").GetInt32());
        Assert.Equal(1, mcpImport1Json.GetProperty("paymentsAdded").GetInt32());
        Assert.Equal(0, mcpImport1Json.GetProperty("skippedDuplicates").GetInt32());

        var mcpImport2Json = ParseMcpToolJson(await CallMcpToolAsync(mcpClient, bearer, 13, "kamate_uvezi_otvorene_stavke", new
        {
            firmaId = tenantId,
            predmetId = mcpCaseId,
            izvorniModul = "bilans"
        }));
        Assert.Equal(0, mcpImport2Json.GetProperty("invoicesAdded").GetInt32());
        Assert.Equal(0, mcpImport2Json.GetProperty("paymentsAdded").GetInt32());
        Assert.Equal(3, mcpImport2Json.GetProperty("skippedDuplicates").GetInt32());

        var mcpCalcJson = ParseMcpToolJson(await CallMcpToolAsync(mcpClient, bearer, 14, "kamate_obracun", new
        {
            firmaId = tenantId,
            predmetId = mcpCaseId
        }));
        Assert.Equal(11000m, mcpCalcJson.GetProperty("remainingPrincipal").GetDecimal());
        Assert.True(mcpCalcJson.GetProperty("totalAccruedInterest").GetDecimal() > 0m);

        // 10. EVENT BUS OBAVJEŠTENJA: korisnik je dobio in-app obavještenja iz oba modula
        var notifResp = await client.GetAsync("/api/v1/dashboard/notifications?unreadOnly=true&limit=50");
        Assert.Equal(HttpStatusCode.OK, notifResp.StatusCode);
        var notifs = await notifResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Contains(notifs.EnumerateArray(), n => string.Equals(n.GetProperty("moduleKey").GetString(), "bilans", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(notifs.EnumerateArray(), n => string.Equals(n.GetProperty("moduleKey").GetString(), "kamate", StringComparison.OrdinalIgnoreCase));

        var firstNotifId = notifs[0].GetProperty("id").GetGuid();
        var readResp = await client.PostAsync($"/api/v1/dashboard/notifications/{firstNotifId}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, readResp.StatusCode);
    }

    [Fact]
    public async Task Kamate_To_Bilans_LoanObligations_BudgetImport_Mcp_And_GracefulDegradation()
    {
        using var adminClient = CreateCookieClient();
        await LoginAdminAsync(adminClient);

        var suffix = Random.Shared.NextInt64(100000, 999999).ToString();
        var tenantId = await CreateTenantAsync(adminClient, $"XM2-{suffix}", $"Firma XMod Beta {suffix} d.o.o.", $"4209220{suffix}");

        var userEmail = $"xmod2.{suffix}@test.local";
        await CreateUserAndAssignTenantAsync(adminClient, userEmail, "Računovođa XMod 2", "XmodTest123!", tenantId);

        using var client = CreateCookieClient();
        await LoginAndChangePasswordAsync(client, userEmail, "XmodTest123!", "XmodTest1234!");

        // 1. KAMATE: kreiraj aktivan kreditni plan za 2026. godinu
        var loanResp = await client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/kamate/loans", new
        {
            name = "Investicioni kredit 2026",
            bankName = "Razvojna banka BiH",
            currency = "BAM",
            disbursementDate = "2026-01-01",
            firstPaymentDate = "2026-02-01",
            principalAmount = 120000m,
            termMonths = 24,
            nominalAnnualRatePct = 5.0m,
            repaymentType = "Annuity",
            monthlyAccountFee = 25m,
            isApprovedActive = true
        });
        Assert.Equal(HttpStatusCode.Created, loanResp.StatusCode);

        // 2. BILANS: pregled projektovanih kreditnih obaveza preko ILoanScheduleProvider
        var previewResp = await client.GetAsync($"/api/v1/bilans/budgets/loan-obligations?tenantId={tenantId}&fiscalYear=2026");
        Assert.Equal(HttpStatusCode.OK, previewResp.StatusCode);
        var preview = await previewResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.True(preview.GetProperty("hasActiveProvider").GetBoolean());
        Assert.Equal(1, preview.GetProperty("loans").GetArrayLength());
        var expectedInterest = preview.GetProperty("annualInterestTotal").GetDecimal();
        var expectedFees = preview.GetProperty("annualFeesTotal").GetDecimal();
        Assert.True(expectedInterest > 0m);
        Assert.True(expectedFees > 0m);
        Assert.True(preview.GetProperty("annualPrincipalTotal").GetDecimal() > 0m);

        // 3. Kreiraj nacrt verzije budžeta za 2026. i uvezi kreditne obaveze (FIN_EXPENSE)
        var budgetResp = await client.PostAsJsonAsync("/api/v1/bilans/budgets", new
        {
            tenantId,
            fiscalYear = 2026,
            name = "Budžet 2026 sa kreditima",
            versionType = "Budget"
        });
        Assert.Equal(HttpStatusCode.Created, budgetResp.StatusCode);
        var budgetId = (await budgetResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var importWithFeesResp = await client.PostAsync($"/api/v1/bilans/budgets/{budgetId}/import-loan-obligations?includeFees=true", null);
        Assert.Equal(HttpStatusCode.OK, importWithFeesResp.StatusCode);
        var budgetAfter1 = await importWithFeesResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var lines1 = budgetAfter1.GetProperty("lines");
        Assert.Equal(1, lines1.GetArrayLength());
        Assert.Equal("FIN_EXPENSE", lines1[0].GetProperty("targetCode").GetString());
        Assert.Equal(Math.Round(expectedInterest + expectedFees, 2, MidpointRounding.AwayFromZero), lines1[0].GetProperty("annualTotal").GetDecimal());

        // 4. IDEMPOTENTNOST: ponovni uvoz bez naknada ažurira postojeću liniju FIN_EXPENSE bez dupliranja
        var importNoFeesResp = await client.PostAsync($"/api/v1/bilans/budgets/{budgetId}/import-loan-obligations?includeFees=false", null);
        Assert.Equal(HttpStatusCode.OK, importNoFeesResp.StatusCode);
        var budgetAfter2 = await importNoFeesResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var lines2 = budgetAfter2.GetProperty("lines");
        Assert.Equal(1, lines2.GetArrayLength());
        Assert.Equal(Math.Round(expectedInterest, 2, MidpointRounding.AwayFromZero), lines2[0].GetProperty("annualTotal").GetDecimal());

        // 5. MCP PARITET: budzet_kreditne_obaveze i budzet_uvezi_kreditne_obaveze
        var tokResp = await client.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = $"XMod2 MCP {suffix}" });
        Assert.Equal(HttpStatusCode.OK, tokResp.StatusCode);
        var bearer = (await tokResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("plaintextToken").GetString()!;

        using var mcpClient = factory.CreateClient();
        var mcpLoanPreview = await CallMcpToolAsync(mcpClient, bearer, 20, "budzet_kreditne_obaveze", new
        {
            firmaId = tenantId,
            godina = 2026
        });
        Assert.Contains("Investicioni kredit 2026", mcpLoanPreview);

        var mcpLoanImport = await CallMcpToolAsync(mcpClient, bearer, 21, "budzet_uvezi_kreditne_obaveze", new
        {
            budgetVersionId = budgetId,
            ukljuciNaknade = true
        });
        Assert.Contains("FIN_EXPENSE", mcpLoanImport);

        // 6. GRACEFUL DEGRADATION (DoD Faze 4):
        // Isključi modul 'kamate' za firmu → Bilans nastavlja raditi bez greške (hasActiveProvider = false)
        var disableKamate = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantId}/modules", new
        {
            moduleKey = "kamate",
            isEnabled = false,
            reason = "Test nezavisnosti Bilansa bez modula Kamate"
        });
        Assert.Equal(HttpStatusCode.OK, disableKamate.StatusCode);

        var previewWhenDisabledResp = await client.GetAsync($"/api/v1/bilans/budgets/loan-obligations?tenantId={tenantId}&fiscalYear=2026");
        Assert.Equal(HttpStatusCode.OK, previewWhenDisabledResp.StatusCode);
        var previewWhenDisabled = await previewWhenDisabledResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.False(previewWhenDisabled.GetProperty("hasActiveProvider").GetBoolean());
        Assert.Equal(0, previewWhenDisabled.GetProperty("loans").GetArrayLength());

        // Ponovo uključi 'kamate' i isključi 'bilans' → Kamate nastavlja raditi bez greške (prazna lista provajdera)
        var enableKamate = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantId}/modules", new
        {
            moduleKey = "kamate",
            isEnabled = true,
            reason = "Ponovno uključenje modula Kamate"
        });
        Assert.Equal(HttpStatusCode.OK, enableKamate.StatusCode);

        var disableBilans = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantId}/modules", new
        {
            moduleKey = "bilans",
            isEnabled = false,
            reason = "Test nezavisnosti Kamata bez modula Bilans"
        });
        Assert.Equal(HttpStatusCode.OK, disableBilans.StatusCode);

        var providersWhenBilansDisabledResp = await client.GetAsync($"/api/v1/tenants/{tenantId}/kamate/cases/open-items-providers");
        Assert.Equal(HttpStatusCode.OK, providersWhenBilansDisabledResp.StatusCode);
        var providersWhenBilansDisabled = await providersWhenBilansDisabledResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        Assert.Equal(0, providersWhenBilansDisabled.GetArrayLength());

        var dashboardResp = await client.GetAsync($"/api/v1/dashboard?tenantId={tenantId}");
        Assert.Equal(HttpStatusCode.OK, dashboardResp.StatusCode);
    }

    private static async Task<string> CallMcpToolAsync(HttpClient mcpClient, string bearer, int id, string toolName, object arguments)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        req.Content = new StringContent(
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id,
                method = "tools/call",
                @params = new { name = toolName, arguments }
            }),
            Encoding.UTF8, "application/json");
        var resp = await mcpClient.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"isError\":true", body);
        return body;
    }

    private static JsonElement ParseMcpToolJson(string sseOrJsonBody)
    {
        var jsonLine = sseOrJsonBody
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal))
            is { } dataLine
                ? dataLine["data:".Length..].Trim()
                : sseOrJsonBody.Trim();

        using var envelope = JsonDocument.Parse(jsonLine);
        var text = envelope.RootElement
            .GetProperty("result")
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString()!;

        using var payload = JsonDocument.Parse(text);
        return payload.RootElement.Clone();
    }

    private HttpClient CreateCookieClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task LoginAdminAsync(HttpClient client) =>
        await LoginAndChangePasswordAsync(client, "admin@biztools.ba", "AdminTest123!", "AdminNova123!");

    private static async Task LoginAndChangePasswordAsync(HttpClient client, string email, string currentPwd, string newPwd)
    {
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = currentPwd, rememberMe = false });
        if (!resp.IsSuccessStatusCode)
            resp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = newPwd, rememberMe = false });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var me = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        if (me.GetProperty("mustChangePassword").GetBoolean())
        {
            var ch = await client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = currentPwd, newPassword = newPwd });
            Assert.Equal(HttpStatusCode.OK, ch.StatusCode);
        }
    }

    private static async Task<Guid> CreateTenantAsync(HttpClient adminClient, string code, string name, string jib)
    {
        var resp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code, name, taxIdJib = jib, jurisdiction = "FBiH", sizeCategory = "Small", isVatPayer = true, currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();
    }

    private static async Task CreateUserAndAssignTenantAsync(
        HttpClient adminClient, string email, string fullName, string tempPwd, Guid tenantId)
    {
        var resp = await adminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email, fullName, temporaryPassword = tempPwd, roles = new[] { "Računovođa" }, maxTenantsAllowed = 3
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var userId = (await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts)).GetProperty("id").GetGuid();

        var assign = await adminClient.PostAsJsonAsync($"/api/v1/admin/users/{userId}/tenants", new
        {
            tenantId, accessLevel = "Full"
        });
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
    }
}
