using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Partners;
using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BizTools.Modules.Bilans.Tests;

public sealed class BilansPostgresWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"biztools_bilans_{Guid.NewGuid():N}"[..31];

    private string AdminMasterConn =>
        Environment.GetEnvironmentVariable("BIZTOOLS_TEST_ADMIN_CONN")
        ?? "Host=localhost;Port=5432;Database=postgres;Username=biztools_admin;Password=biztools_dev_password";

    private string BuildDbConn(string username, string password)
    {
        var b = new NpgsqlConnectionStringBuilder(AdminMasterConn)
        {
            Database = _dbName,
            Username = username,
            Password = password
        };
        return b.ConnectionString;
    }

    public async Task InitializeAsync()
    {
        var masterBuilder = new NpgsqlConnectionStringBuilder(AdminMasterConn)
        {
            Pooling = false,
            CommandTimeout = 60
        };
        await using var conn = new NpgsqlConnection(masterBuilder.ConnectionString);
        await conn.OpenAsync();
        await using (var roleCmd = conn.CreateCommand())
        {
            roleCmd.CommandTimeout = 60;
            roleCmd.CommandText = """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'biztools_app') THEN
                        CREATE ROLE biztools_app LOGIN PASSWORD 'biztools_app_password' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                    END IF;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN
                    NULL;
                END
                $$;
                """;
            await roleCmd.ExecuteNonQueryAsync();
        }
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""CREATE DATABASE "{_dbName}";""";
        await cmd.ExecuteNonQueryAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var appUser = Environment.GetEnvironmentVariable("BIZTOOLS_TEST_APP_USER") ?? "biztools_app";
        var appPwd = Environment.GetEnvironmentVariable("BIZTOOLS_TEST_APP_PASSWORD") ?? "biztools_app_password";
        var adminBuilder = new NpgsqlConnectionStringBuilder(AdminMasterConn);

        var defaultConn = BuildDbConn(appUser, appPwd);
        var migrationConn = BuildDbConn(adminBuilder.Username ?? "biztools_admin", adminBuilder.Password ?? "biztools_dev_password");

        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = defaultConn,
                ["ConnectionStrings:MigrationConnection"] = migrationConn,
                ["Seed:AdminEmail"] = "admin@biztools.ba",
                ["Seed:AdminPassword"] = "AdminTest123!",
                ["Startup:SkipMigrationAndSeed"] = "false",
                ["Ai:Provider"] = "Mock"
            });
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            var masterBuilder = new NpgsqlConnectionStringBuilder(AdminMasterConn)
            {
                Pooling = false,
                CommandTimeout = 60
            };
            await using var conn = new NpgsqlConnection(masterBuilder.ConnectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_dbName}' AND pid <> pg_backend_pid();
                DROP DATABASE IF EXISTS "{_dbName}";
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Ignoriši grešku pri čišćenju testne baze
        }
    }
}

public sealed class BilansModuleIntegrationTests(BilansPostgresWebApplicationFactory factory)
    : IClassFixture<BilansPostgresWebApplicationFactory>
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Bilans_Phases1To5_CoreSync_RlsIsolation_ModuleGuard_AndUnifiedMcp()
    {
        using var adminClient = CreateCookieClient();
        await LoginAdminAsync(adminClient);

        // Kreiraj dvije firme
        var tenantA = await CreateTenantAsync(adminClient, "BIL-A", "Firma Bilans Alfa d.o.o.", "4207200000001");
        var tenantB = await CreateTenantAsync(adminClient, "BIL-B", "Firma Bilans Beta d.o.o.", "4207200000002");

        // Kreiraj korisnika A (samo Firma A) i korisnika B (samo Firma B)
        await CreateUserAndAssignTenantAsync(adminClient, "bil.a@test.local", "Računovođa Alfa", "RacunA123!", tenantA);
        await CreateUserAndAssignTenantAsync(adminClient, "bil.b@test.local", "Računovođa Beta", "RacunB123!", tenantB);

        using var clientA = CreateCookieClient();
        await LoginAndChangePasswordAsync(clientA, "bil.a@test.local", "RacunA123!", "RacunA1234!");

        using var clientB = CreateCookieClient();
        await LoginAndChangePasswordAsync(clientB, "bil.b@test.local", "RacunB123!", "RacunB1234!");

        // ─── FAZA 1: Period, Bruto bilans, automatska sinhronizacija core.company_accounts, AOP izvještaji ───
        var periodResp = await clientA.PostAsJsonAsync("/api/v1/bilans/periods", new
        {
            tenantId = tenantA,
            year = 2025,
            month = 0
        });
        Assert.Equal(HttpStatusCode.Created, periodResp.StatusCode);
        var period = await periodResp.Content.ReadFromJsonAsync<FiscalPeriodDto>(JsonOpts);
        Assert.NotNull(period);

        // Uvoz uravnoteženog bruto bilansa (Aktiva 150.000 = Pasiva 150.000, uključujući analitički konto 211099)
        var tbResp = await clientA.PostAsJsonAsync("/api/v1/bilans/trial-balance/rows", new
        {
            tenantId = tenantA,
            fiscalPeriodId = period!.Id,
            fileName = "bruto-2025.csv",
            importMode = "Cumulative",
            rows = new object[]
            {
                new { accountCode = "0220", accountName = "Oprema", openDebit = 80000m, openCredit = 0m, periodDebit = 0m, periodCredit = 0m, closeDebit = 80000m, closeCredit = 0m },
                new { accountCode = "211099", accountName = "Kupci u zemlji — Analitika Alfa", openDebit = 0m, openCredit = 0m, periodDebit = 40000m, periodCredit = 10000m, closeDebit = 30000m, closeCredit = 0m },
                new { accountCode = "2050", accountName = "Žiro račun BAM", openDebit = 10000m, openCredit = 0m, periodDebit = 40000m, periodCredit = 10000m, closeDebit = 40000m, closeCredit = 0m },
                new { accountCode = "3000", accountName = "Osnovni kapital", openDebit = 0m, openCredit = 90000m, periodDebit = 0m, periodCredit = 0m, closeDebit = 0m, closeCredit = 90000m },
                new { accountCode = "4320", accountName = "Dobavljači u zemlji", openDebit = 0m, openCredit = 0m, periodDebit = 10000m, periodCredit = 30000m, closeDebit = 0m, closeCredit = 20000m },
                new { accountCode = "6010", accountName = "Prihodi od prodaje usluga", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 100000m, closeDebit = 0m, closeCredit = 100000m },
                new { accountCode = "5200", accountName = "Troškovi plata", openDebit = 0m, openCredit = 0m, periodDebit = 45000m, periodCredit = 0m, closeDebit = 45000m, closeCredit = 0m },
                new { accountCode = "5400", accountName = "Amortizacija", openDebit = 0m, openCredit = 0m, periodDebit = 15000m, periodCredit = 0m, closeDebit = 15000m, closeCredit = 0m }
            }
        });
        Assert.Equal(HttpStatusCode.Created, tbResp.StatusCode);
        var tbSummary = await tbResp.Content.ReadFromJsonAsync<TrialBalanceImportSummaryDto>(JsonOpts);
        Assert.NotNull(tbSummary);
        Assert.True(tbSummary!.IsBalanced);

        // Provjera da je analitički konto 211099 automatski registrovan u centralnom core.company_accounts!
        var coreAccResp = await clientA.GetAsync($"/api/v1/tenants/{tenantA}/accounts?search=211099");
        Assert.Equal(HttpStatusCode.OK, coreAccResp.StatusCode);
        var coreAccounts = await coreAccResp.Content.ReadFromJsonAsync<List<CompanyAccountDto>>(JsonOpts);
        Assert.NotNull(coreAccounts);
        Assert.Contains(coreAccounts!, a => a.Code == "211099");

        // Provjera da su zakonske AOP šeme (FBiH/RS/BD) seeded u bilans.report_schemas
        var schemasResp = await clientA.GetAsync("/api/v1/bilans/mappings/schemas");
        Assert.Equal(HttpStatusCode.OK, schemasResp.StatusCode);
        var schemas = await schemasResp.Content.ReadFromJsonAsync<List<ReportSchemaSummaryDto>>(JsonOpts);
        Assert.NotNull(schemas);
        Assert.Contains(schemas!, s => s.Jurisdiction == Core.Contracts.Common.Jurisdiction.FBiH && s.StatementType == Domain.StatementType.BalanceSheet);

        // Deterministički obračun Bilansa stanja i Bilansa uspjeha + Snapshot + PDF/XLSX izvoz
        var bsResp = await clientA.GetAsync($"/api/v1/bilans/reports/statement?tenantId={tenantA}&fiscalPeriodId={period.Id}&statementType=BalanceSheet");
        Assert.Equal(HttpStatusCode.OK, bsResp.StatusCode);
        var bs = await bsResp.Content.ReadFromJsonAsync<FinancialStatementResult>(JsonOpts);
        Assert.NotNull(bs);
        Assert.True(bs!.IsStatementBalanced);

        var snapResp = await clientA.PostAsJsonAsync("/api/v1/bilans/reports/snapshots", new
        {
            tenantId = tenantA,
            fiscalPeriodId = period.Id,
            statementType = "IncomeStatement"
        });
        Assert.Equal(HttpStatusCode.Created, snapResp.StatusCode);
        var snap = await snapResp.Content.ReadFromJsonAsync<ReportSnapshotDto>(JsonOpts);
        Assert.NotNull(snap);

        var pdfResp = await clientA.GetAsync($"/api/v1/bilans/reports/snapshots/{snap!.Id}/export/pdf");
        Assert.Equal(HttpStatusCode.OK, pdfResp.StatusCode);
        Assert.Equal("application/pdf", pdfResp.Content.Headers.ContentType?.MediaType);

        var xlsxResp = await clientA.GetAsync($"/api/v1/bilans/reports/snapshots/{snap.Id}/export/xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsxResp.StatusCode);
        Assert.True((await xlsxResp.Content.ReadAsByteArrayAsync()).Length > 500);

        // ─── FAZA 2: Centralni core.partners + Uparivanje kartice konta (CorePartnerId) + Aging + Politika ───
        var partnerResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/partners", new
        {
            code = "KUP-001",
            name = "Kupac Centar d.o.o.",
            taxIdJib = "4207888888881",
            isCustomer = true,
            isSupplier = false,
            isBank = false,
            isInstitution = false,
            city = "Sarajevo"
        });
        Assert.Equal(HttpStatusCode.Created, partnerResp.StatusCode);
        var corePartner = await partnerResp.Content.ReadFromJsonAsync<PartnerDetailDto>(JsonOpts);
        Assert.NotNull(corePartner);

        var ledgerResp = await clientA.PostAsJsonAsync("/api/v1/bilans/ledger/rows", new
        {
            tenantId = tenantA,
            fiscalPeriodId = period.Id,
            fileName = "kartica-211099.csv",
            replaceExisting = true,
            rows = new object[]
            {
                new
                {
                    accountCode = "211099",
                    postingDate = "2025-10-01",
                    documentDate = "2025-10-01",
                    dueDate = "2025-10-31",
                    documentNumber = "FAK-2025-001",
                    partnerId = "4207888888881",
                    partnerName = "Kupac Centar d.o.o.",
                    description = "Izlazna faktura",
                    debit = 40000m,
                    credit = 0m,
                    runningBalance = 40000m,
                    profitCenter = "PC-USLUGE"
                },
                new
                {
                    accountCode = "211099",
                    postingDate = "2025-11-15",
                    documentDate = "2025-11-15",
                    dueDate = (string?)null,
                    documentNumber = "IZV-115",
                    partnerId = "4207888888881",
                    partnerName = "Kupac Centar d.o.o.",
                    description = "Djelimična uplata",
                    debit = 0m,
                    credit = 10000m,
                    runningBalance = 30000m,
                    profitCenter = "PC-USLUGE"
                }
            }
        });
        Assert.Equal(HttpStatusCode.Created, ledgerResp.StatusCode);
        var ledgerSummary = await ledgerResp.Content.ReadFromJsonAsync<LedgerImportSummaryDto>(JsonOpts);
        Assert.NotNull(ledgerSummary);
        Assert.Equal(2, ledgerSummary!.ImportedCount);
        Assert.Equal(1, ledgerSummary.MatchedCorePartnersCount);

        var ledgerListResp = await clientA.GetAsync($"/api/v1/bilans/ledger?tenantId={tenantA}&fiscalPeriodId={period.Id}&accountCode=211099");
        Assert.Equal(HttpStatusCode.OK, ledgerListResp.StatusCode);
        var ledgerEntries = await ledgerListResp.Content.ReadFromJsonAsync<List<LedgerEntryDto>>(JsonOpts);
        Assert.NotNull(ledgerEntries);
        Assert.All(ledgerEntries!, e => Assert.Equal(corePartner!.Id, e.CorePartnerId));

        var agingResp = await clientA.GetAsync($"/api/v1/bilans/ledger/aging?tenantId={tenantA}&fiscalPeriodId={period.Id}&side=Receivables&asOfDate=2025-12-31");
        Assert.Equal(HttpStatusCode.OK, agingResp.StatusCode);
        var aging = await agingResp.Content.ReadFromJsonAsync<AgingSummaryDto>(JsonOpts);
        Assert.NotNull(aging);
        Assert.Equal(30000m, aging!.GrandTotal);

        // ─── FAZA 3 & FAZA 5: Ad-hoc analitika, BI Kontroling, Budžeti, What-If i Board Pack ───
        var pnlResp = await clientA.GetAsync($"/api/v1/bilans/controlling/management-pnl?tenantId={tenantA}&fiscalPeriodId={period.Id}");
        Assert.Equal(HttpStatusCode.OK, pnlResp.StatusCode);
        var pnl = await pnlResp.Content.ReadFromJsonAsync<ManagementPnlResultDto>(JsonOpts);
        Assert.NotNull(pnl);
        Assert.Equal(100000m, pnl!.Revenue);

        var kpiResp = await clientA.GetAsync($"/api/v1/bilans/controlling/executive-kpis?tenantId={tenantA}&fiscalPeriodId={period.Id}");
        Assert.Equal(HttpStatusCode.OK, kpiResp.StatusCode);

        var whatIfResp = await clientA.GetAsync($"/api/v1/bilans/budgets/what-if/simulate?tenantId={tenantA}&fiscalPeriodId={period.Id}&revenueChangePct=10");
        Assert.Equal(HttpStatusCode.OK, whatIfResp.StatusCode);

        var boardPdfResp = await clientA.GetAsync($"/api/v1/bilans/controlling/board-pack/pdf?tenantId={tenantA}&fiscalPeriodId={period.Id}");
        Assert.Equal(HttpStatusCode.OK, boardPdfResp.StatusCode);
        Assert.Equal("application/pdf", boardPdfResp.Content.Headers.ContentType?.MediaType);

        // ─── RLS IZOLACIJA NA SHEMI 'bilans': Korisnik B NE MOŽE vidjeti podatke Firme A (404) ───
        var crossPeriods = await clientB.GetAsync($"/api/v1/bilans/periods?tenantId={tenantA}");
        Assert.Equal(HttpStatusCode.NotFound, crossPeriods.StatusCode);

        var crossTb = await clientB.GetAsync($"/api/v1/bilans/trial-balance?tenantId={tenantA}&fiscalPeriodId={period.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossTb.StatusCode);

        var crossPnl = await clientB.GetAsync($"/api/v1/bilans/controlling/management-pnl?tenantId={tenantA}&fiscalPeriodId={period.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossPnl.StatusCode);

        // ─── JEDINSTVENI MCP SERVER (/mcp): Alati, Promptovi i Resursi Modula 1 ───
        var tokResp = await clientA.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Bilans MCP Test" });
        Assert.Equal(HttpStatusCode.OK, tokResp.StatusCode);
        var tokDoc = await tokResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var bearer = tokDoc.GetProperty("plaintextToken").GetString()!;

        using var mcpClient = factory.CreateClient();
        var toolsBody = await PostMcpAsync(mcpClient, bearer, 1, "tools/list");
        Assert.Contains("periodi", toolsBody);
        Assert.Contains("finansijski_izvjestaj", toolsBody);
        Assert.Contains("upravljacki_bilans_uspjeha", toolsBody);
        Assert.Contains("executive_kpi_semafori", toolsBody);
        Assert.Contains("kamate_predmeti", toolsBody); // Koegzistencija oba modula na istom /mcp!

        var promptsBody = await PostMcpAsync(mcpClient, bearer, 2, "prompts/list");
        Assert.Contains("mjesecni_cfo_izvjestaj", promptsBody);
        Assert.Contains("godisnje_biljeske", promptsBody);
        Assert.Contains("analiza_rizika_potrazivanja", promptsBody);

        var resTemplatesBody = await PostMcpAsync(mcpClient, bearer, 3, "resources/templates/list");
        Assert.Contains("firma://{firmaId}/politika/{godina}", resTemplatesBody);

        // ─── MODULE GUARD: Isključenje modula 'bilans' za Firmu A vraća 403 (module.disabled) ───
        var disableResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantA}/modules", new
        {
            moduleKey = "bilans",
            isEnabled = false,
            reason = "Test isključenja modula bilans"
        });
        Assert.Equal(HttpStatusCode.OK, disableResp.StatusCode);

        var blockedResp = await clientA.GetAsync($"/api/v1/bilans/periods?tenantId={tenantA}");
        Assert.Equal(HttpStatusCode.Forbidden, blockedResp.StatusCode);
        Assert.Contains("module.disabled", await blockedResp.Content.ReadAsStringAsync());

        // Provjera da modul 'kamate' i dalje radi nesmetano za Firmu A!
        var kamateStillOk = await clientA.GetAsync($"/api/v1/tenants/{tenantA}/kamate/cases");
        Assert.Equal(HttpStatusCode.OK, kamateStillOk.StatusCode);
    }

    private static async Task<string> PostMcpAsync(HttpClient mcpClient, string bearer, int id, string method)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = new { } }),
            Encoding.UTF8, "application/json");
        var resp = await mcpClient.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return await resp.Content.ReadAsStringAsync();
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
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        return doc.GetProperty("id").GetGuid();
    }

    private static async Task CreateUserAndAssignTenantAsync(
        HttpClient adminClient, string email, string fullName, string tempPwd, Guid tenantId)
    {
        var resp = await adminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email, fullName, temporaryPassword = tempPwd, roles = new[] { "Računovođa" }, maxTenantsAllowed = 3
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var userId = doc.GetProperty("id").GetGuid();

        var assign = await adminClient.PostAsJsonAsync($"/api/v1/admin/users/{userId}/tenants", new
        {
            tenantId, accessLevel = "Full"
        });
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
    }
}
