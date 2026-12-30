using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Partners;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace BizTools.Modules.Kamate.Tests;

public sealed class KamatePostgresWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _adminBaseConn;
    private readonly string _testDbName = $"biztools_kamate_test_{Guid.NewGuid():N}"[..34];

    public string AdminConnectionString { get; }
    public string AppConnectionString { get; }

    public KamatePostgresWebApplicationFactory()
    {
        _adminBaseConn = Environment.GetEnvironmentVariable("BIZTOOLS_TEST_ADMIN_CONN")
            ?? "Host=localhost;Port=5432;Database=postgres;Username=biztools_admin;Password=biztools_dev_password";

        AdminConnectionString = new NpgsqlConnectionStringBuilder(_adminBaseConn) { Database = _testDbName }.ConnectionString;
        AppConnectionString = new NpgsqlConnectionStringBuilder(_adminBaseConn)
        {
            Database = _testDbName,
            Username = "biztools_app",
            Password = "biztools_app_password"
        }.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = AppConnectionString,
                ["ConnectionStrings:MigrationConnection"] = AdminConnectionString,
                ["Seed:AdminEmail"] = "admin@biztools.ba",
                ["Seed:AdminPassword"] = "AdminTest123!",
                ["Startup:SkipMigrationAndSeed"] = "false"
            });
        });
    }

    public async Task InitializeAsync()
    {
        var ddlConn = new NpgsqlConnectionStringBuilder(_adminBaseConn) { Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await using var conn = new NpgsqlConnection(ddlConn);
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

        await using (var dbCmd = conn.CreateCommand())
        {
            dbCmd.CommandTimeout = 60;
            dbCmd.CommandText = $"CREATE DATABASE \"{_testDbName}\" OWNER biztools_admin;";
            await dbCmd.ExecuteNonQueryAsync();
        }

        await using var targetConn = new NpgsqlConnection(AdminConnectionString);
        await targetConn.OpenAsync();
        await using var grantCmd = targetConn.CreateCommand();
        grantCmd.CommandText = $"""
            CREATE SCHEMA IF NOT EXISTS core;
            CREATE SCHEMA IF NOT EXISTS kamate;
            GRANT CONNECT ON DATABASE "{_testDbName}" TO biztools_app;
            GRANT USAGE ON SCHEMA core TO biztools_app;
            GRANT USAGE ON SCHEMA kamate TO biztools_app;
            """;
        await grantCmd.ExecuteNonQueryAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        try
        {
            await using var conn = new NpgsqlConnection(_adminBaseConn);
            await conn.OpenAsync();
            await using var termCmd = conn.CreateCommand();
            termCmd.CommandText = $"""
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = '{_testDbName}' AND pid <> pg_backend_pid();
                DROP DATABASE IF EXISTS "{_testDbName}";
                """;
            await termCmd.ExecuteNonQueryAsync();
        }
        catch { }
    }
}

public sealed class KamateModuleIntegrationTests(KamatePostgresWebApplicationFactory factory)
    : IClassFixture<KamatePostgresWebApplicationFactory>
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task PublicCalculators_WorkAnonymouslyUsingCoreRegulatoryRates()
    {
        using var client = factory.CreateClient();

        // 1. Javni kalkulator zatezne kamate (čita stope FBiH iz core.regulatory_rates)
        var interestResp = await client.PostAsJsonAsync("/api/v1/public/kamate/interest/calculate", new
        {
            calculationDate = "2025-04-10",
            rateType = "StatutoryFBiH",
            method = "Proportional",
            dayCount = "Actual365",
            allocationOrder = "PrincipalFirst",
            capInterestAtPrincipal = true,
            currency = "BAM",
            invoices = new[]
            {
                new { invoiceNumber = "RN-PUB-1", issueDate = "2025-01-01", dueDate = "2025-01-10", amount = 10000m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, interestResp.StatusCode);
        var interest = await interestResp.Content.ReadFromJsonAsync<InterestStatementResult>(JsonOpts);
        Assert.NotNull(interest);
        Assert.Equal(90, interest!.TotalOverdueDays);
        Assert.Equal(246.58m, interest.TotalAccruedInterest);

        // 1b. Javni PDF izvoz kamatnog lista za slobodan unos (bez prijave)
        var pdfResp = await client.PostAsJsonAsync("/api/v1/public/kamate/interest/export/pdf", new
        {
            creditorName = "Povjerilac d.o.o.",
            debtorName = "Dužnik d.o.o.",
            calculationDate = "2025-04-10",
            rateType = "StatutoryFBiH",
            method = "Proportional",
            dayCount = "Actual365",
            allocationOrder = "PrincipalFirst",
            capInterestAtPrincipal = true,
            currency = "BAM",
            invoices = new[]
            {
                new { invoiceNumber = "RN-PUB-1", issueDate = "2025-01-01", dueDate = "2025-01-10", amount = 10000m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, pdfResp.StatusCode);
        Assert.Equal("application/pdf", pdfResp.Content.Headers.ContentType?.MediaType);
        var pdfBytes = await pdfResp.Content.ReadAsByteArrayAsync();
        Assert.True(pdfBytes.Length > 1000, "PDF mora imati sadržaj.");
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));

        // 2. Javni kalkulator kredita i EKS-a
        var loanResp = await client.PostAsJsonAsync("/api/v1/public/kamate/loans/simulate", new
        {
            name = "Javna simulacija",
            bankName = "Banka",
            currency = "BAM",
            disbursementDate = "2026-01-01",
            firstPaymentDate = "2026-02-01",
            principalAmount = 50000m,
            termMonths = 60,
            nominalAnnualRatePct = 6.00m,
            repaymentType = "Annuity",
            processingFeePct = 1.00m,
            monthlyAccountFee = 5.00m
        });
        Assert.Equal(HttpStatusCode.OK, loanResp.StatusCode);
        var loan = await loanResp.Content.ReadFromJsonAsync<LoanCalculationResult>(JsonOpts);
        Assert.NotNull(loan);
        Assert.Equal(966.64m, loan!.FirstRegularInstallment);
        Assert.True(loan.ComputedEksPct > 6.5m);

        // 3. Javni obrnuti izračun iz EKS-a
        var reverseResp = await client.PostAsJsonAsync("/api/v1/public/kamate/loans/reverse-solve", new
        {
            mode = "FROM_EKS",
            targetValue = loan.ComputedEksPct,
            basePlan = new
            {
                name = "Obrnuti",
                bankName = "Banka",
                currency = "BAM",
                disbursementDate = "2026-01-01",
                firstPaymentDate = "2026-02-01",
                principalAmount = 50000m,
                termMonths = 60,
                nominalAnnualRatePct = 0m,
                repaymentType = "Annuity",
                processingFeePct = 1.00m,
                monthlyAccountFee = 5.00m
            }
        });
        Assert.Equal(HttpStatusCode.OK, reverseResp.StatusCode);
        var reversed = await reverseResp.Content.ReadFromJsonAsync<ReverseSolveResult>(JsonOpts);
        Assert.InRange(Math.Abs(reversed!.SolvedNominalAnnualRatePct - 6.00m), 0m, 0.05m);
    }

    [Fact]
    public async Task WorkspaceKamate_FullFlow_RlsIsolation_ModuleGuard_AndMcpTools()
    {
        using var adminClient = CreateCookieClient();
        await LoginAdminAsync(adminClient);

        // Kreiraj dvije firme
        var tenantA = await CreateTenantAsync(adminClient, "KAM-A", "Firma Kamate Alfa d.o.o.", "4207100000001");
        var tenantB = await CreateTenantAsync(adminClient, "KAM-B", "Firma Kamate Beta d.o.o.", "4207100000002");

        // Kreiraj korisnika A (samo Firma A) i korisnika B (samo Firma B)
        var userAId = await CreateUserAndAssignTenantAsync(adminClient, "kam.a@test.local", "Operater Alfa", "OperA123!", tenantA);
        var userBId = await CreateUserAndAssignTenantAsync(adminClient, "kam.b@test.local", "Operater Beta", "OperB123!", tenantB);
        Assert.NotEqual(Guid.Empty, userAId);
        Assert.NotEqual(Guid.Empty, userBId);

        using var clientA = CreateCookieClient();
        await LoginAndChangePasswordAsync(clientA, "kam.a@test.local", "OperA123!", "OperA1234!");

        using var clientB = CreateCookieClient();
        await LoginAndChangePasswordAsync(clientB, "kam.b@test.local", "OperB123!", "OperB1234!");

        // 1. Korisnik A kreira partnera u centralnom core.partners šifarniku
        var partnerResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/partners", new
        {
            code = "DUZ-01",
            name = "Dužnik Centralni d.o.o.",
            taxIdJib = "4207999999991",
            isCustomer = true,
            isSupplier = false,
            isBank = false,
            isInstitution = false,
            city = "Sarajevo"
        });
        Assert.Equal(HttpStatusCode.Created, partnerResp.StatusCode);
        var partner = await partnerResp.Content.ReadFromJsonAsync<PartnerDetailDto>(JsonOpts);
        Assert.NotNull(partner);

        // 2. Korisnik A kreira Kamatni list povezan na centralnog partnera (PartnerId)
        var caseResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/kamate/cases", new
        {
            caseNumber = "KL-2026-001",
            title = "Naplata otvorenih faktura",
            partnerId = partner!.Id,
            calculationDate = "2025-04-10",
            rateType = "StatutoryFBiH",
            method = "Proportional",
            dayCount = "Actual365",
            allocationOrder = "PrincipalFirst",
            capInterestAtPrincipal = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, caseResp.StatusCode);
        var createdCase = await caseResp.Content.ReadFromJsonAsync<InterestCaseDetailDto>(JsonOpts);
        Assert.NotNull(createdCase);
        Assert.Equal(partner.Id, createdCase!.PartnerId);
        Assert.Equal("Dužnik Centralni d.o.o.", createdCase.PartnerName);
        Assert.Equal("4207999999991", createdCase.PartnerJib);

        // 3. Dodavanje računa i provjera obračuna + PDF/XLSX izvoza + CSV uvoza + graceful degradation IOpenItemsProvider
        var invResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/kamate/cases/{createdCase.Id}/invoices", new
        {
            invoiceNumber = "RN-001",
            issueDate = "2025-01-01",
            dueDate = "2025-01-10",
            amount = 10000m
        });
        Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);

        var calc = await clientA.GetFromJsonAsync<InterestStatementResult>(
            $"/api/v1/tenants/{tenantA}/kamate/cases/{createdCase.Id}/calculate", JsonOpts);
        Assert.NotNull(calc);
        Assert.Equal(246.58m, calc!.TotalAccruedInterest);
        Assert.Equal("Firma Kamate Alfa d.o.o.", calc.CreditorName);

        // PDF i XLSX izvozi
        var pdfBytes = await clientA.GetByteArrayAsync($"/api/v1/tenants/{tenantA}/kamate/cases/{createdCase.Id}/export/pdf");
        Assert.True(pdfBytes.Length > 1000 && Encoding.ASCII.GetString(pdfBytes, 0, 5) == "%PDF-");

        var xlsxBytes = await clientA.GetByteArrayAsync($"/api/v1/tenants/{tenantA}/kamate/cases/{createdCase.Id}/export/xlsx");
        Assert.True(xlsxBytes.Length > 1000 && xlsxBytes[0] == (byte)'P' && xlsxBytes[1] == (byte)'K');

        // Faza 4: Bilans je registrovan kao IOpenItemsProvider i dostupan je kad je uključen za firmu
        var providers = await clientA.GetFromJsonAsync<List<OpenItemsProviderDescriptorDto>>(
            $"/api/v1/tenants/{tenantA}/kamate/cases/open-items-providers", JsonOpts);
        Assert.NotNull(providers);
        Assert.Contains(providers!, p => p.ModuleKey == "bilans");

        // 4. Planer kredita: kreiraj 2 ponude, uporedi i provjeri ILoanScheduleProvider
        var loan1Resp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/kamate/loans", new
        {
            name = "Ponuda A",
            bankName = "Banka Alfa",
            currency = "BAM",
            disbursementDate = "2026-01-01",
            firstPaymentDate = "2026-02-01",
            principalAmount = 100000m,
            termMonths = 60,
            nominalAnnualRatePct = 5.45m,
            processingFeePct = 1.00m,
            monthlyAccountFee = 6m,
            isApprovedActive = true
        });
        Assert.Equal(HttpStatusCode.Created, loan1Resp.StatusCode);

        var loan2Resp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/kamate/loans", new
        {
            name = "Ponuda B",
            bankName = "Banka Beta",
            currency = "BAM",
            disbursementDate = "2026-01-01",
            firstPaymentDate = "2026-02-01",
            principalAmount = 100000m,
            termMonths = 60,
            nominalAnnualRatePct = 5.80m,
            processingFeePct = 2.00m,
            monthlyAccountFee = 10m,
            isApprovedActive = false
        });
        Assert.Equal(HttpStatusCode.Created, loan2Resp.StatusCode);

        var cmpResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{tenantA}/kamate/loans/compare", new { planIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.OK, cmpResp.StatusCode);
        var cmp = await cmpResp.Content.ReadFromJsonAsync<LoanComparisonResultDto>(JsonOpts);
        Assert.NotNull(cmp);
        Assert.Equal("Ponuda A", cmp!.RecommendedByTotalCostName);

        // 5. RLS izolacija na shemi 'kamate': Korisnik B NE MOŽE vidjeti kamatni list ni kredit Firme A (404)
        var crossTenantCases = await clientB.GetAsync($"/api/v1/tenants/{tenantA}/kamate/cases");
        Assert.Equal(HttpStatusCode.NotFound, crossTenantCases.StatusCode);

        var crossTenantCaseDetail = await clientB.GetAsync($"/api/v1/tenants/{tenantA}/kamate/cases/{createdCase.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossTenantCaseDetail.StatusCode);

        var crossTenantLoans = await clientB.GetAsync($"/api/v1/tenants/{tenantA}/kamate/loans");
        Assert.Equal(HttpStatusCode.NotFound, crossTenantLoans.StatusCode);

        // 6. Jedinstveni MCP server automatski izlaže kamate_* i kredit_* alate
        var tokResp = await clientA.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Kamate MCP Test" });
        Assert.Equal(HttpStatusCode.OK, tokResp.StatusCode);
        var tokDoc = await tokResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        var bearer = tokDoc.GetProperty("plaintextToken").GetString()!;

        using var mcpClient = factory.CreateClient();
        using var listReq = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        listReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        listReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        listReq.Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } }), Encoding.UTF8, "application/json");
        var mcpListResp = await mcpClient.SendAsync(listReq);
        Assert.Equal(HttpStatusCode.OK, mcpListResp.StatusCode);
        var mcpListBody = await mcpListResp.Content.ReadAsStringAsync();
        Assert.Contains("kamate_predmeti", mcpListBody);
        Assert.Contains("kamate_obracun", mcpListBody);
        Assert.Contains("kredit_simulacija", mcpListBody);

        // 7. TenantModuleGuardMiddleware: isključenje modula 'kamate' za Firmu A blokira pristup sa 403 (module.disabled)
        var disableResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantA}/modules", new
        {
            moduleKey = "kamate",
            isEnabled = false,
            reason = "Test isključenja modula kamate"
        });
        Assert.Equal(HttpStatusCode.OK, disableResp.StatusCode);

        var blockedResp = await clientA.GetAsync($"/api/v1/tenants/{tenantA}/kamate/cases");
        Assert.Equal(HttpStatusCode.Forbidden, blockedResp.StatusCode);
        var blockedBody = await blockedResp.Content.ReadAsStringAsync();
        Assert.Contains("module.disabled", blockedBody);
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

    private static async Task<Guid> CreateUserAndAssignTenantAsync(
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
        return userId;
    }
}
