using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BizTools.Core.Tests;

[Collection("PostgresCore")]
public sealed class CorePlatformIntegrationTests(PostgresCoreWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task PostgresRls_StrictlyIsolatesTenantsPartnersAndAccountsBetweenTwoUsers()
    {
        // 1. Prijava kao administrator da kreiramo dvije odvojene firme i dva odvojena korisnika
        using var adminClient = CreateCookieClient();
        await LoginAndClearMustChangeAsync(adminClient, "admin@biztools.ba", "AdminTest123!", "AdminNova123!");

        var firmaA = await CreateTenantViaApiAsync(adminClient, "RLS-A", "Firma Alfa RLS d.o.o.", "4209000000001");
        var firmaB = await CreateTenantViaApiAsync(adminClient, "RLS-B", "Firma Beta RLS d.o.o.", "4209000000002");

        // Kreiraj korisnika A (samo Firma A) i korisnika B (samo Firma B)
        var userA = await CreateAndAssignUserAsync(adminClient, "radnik.a@test.local", "Radnik Alfa", "RadnikA123!", firmaA.Id, CoreDbSeeder.AccountantRoleName);
        var userB = await CreateAndAssignUserAsync(adminClient, "radnik.b@test.local", "Radnik Beta", "RadnikB123!", firmaB.Id, CoreDbSeeder.AccountantRoleName);

        using var clientA = CreateCookieClient();
        await LoginAndClearMustChangeAsync(clientA, userA.Email, "RadnikA123!", "RadnikA1234!");

        using var clientB = CreateCookieClient();
        await LoginAndClearMustChangeAsync(clientB, userB.Email, "RadnikB123!", "RadnikB1234!");

        // 2. Korisnik A kreira partnera i analitičko konto u Firmi A; Korisnik B u Firmi B
        var partnerAResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{firmaA.Id}/partners", new
        {
            code = "PA-1",
            name = "Kupac Samo Alfa d.o.o.",
            taxIdJib = "4209111111111",
            isCustomer = true,
            isSupplier = false,
            isBank = false,
            isInstitution = false,
            internalNotes = "Tajna interna bilješka Alfa"
        });
        Assert.Equal(HttpStatusCode.Created, partnerAResp.StatusCode);
        var partnerA = await partnerAResp.Content.ReadFromJsonAsync<PartnerDetailDto>(JsonOpts);
        Assert.NotNull(partnerA);

        var partnerBResp = await clientB.PostAsJsonAsync($"/api/v1/tenants/{firmaB.Id}/partners", new
        {
            code = "PB-1",
            name = "Kupac Samo Beta d.o.o.",
            taxIdJib = "4209222222222",
            isCustomer = true,
            isSupplier = false,
            isBank = false,
            isInstitution = false
        });
        Assert.Equal(HttpStatusCode.Created, partnerBResp.StatusCode);
        var partnerB = await partnerBResp.Content.ReadFromJsonAsync<PartnerDetailDto>(JsonOpts);
        Assert.NotNull(partnerB);

        var accBResp = await clientB.PostAsJsonAsync($"/api/v1/tenants/{firmaB.Id}/accounts", new
        {
            code = "21199",
            name = "Tajno analitičko konto Beta"
        });
        Assert.Equal(HttpStatusCode.OK, accBResp.StatusCode);

        // 3. Verifikacija RLS izolacije: Korisnik A vidi SAMO Firmu A i dobija 404 za sve podatke Firme B
        var tenantsForA = await clientA.GetFromJsonAsync<List<TenantSummaryDto>>("/api/v1/tenants", JsonOpts);
        Assert.NotNull(tenantsForA);
        Assert.Single(tenantsForA!);
        Assert.Equal(firmaA.Id, tenantsForA[0].Id);

        var getTenantB = await clientA.GetAsync($"/api/v1/tenants/{firmaB.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getTenantB.StatusCode);

        var listPartnersB = await clientA.GetAsync($"/api/v1/tenants/{firmaB.Id}/partners");
        Assert.Equal(HttpStatusCode.NotFound, listPartnersB.StatusCode);

        var getPartnerB = await clientA.GetAsync($"/api/v1/tenants/{firmaB.Id}/partners/{partnerB!.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getPartnerB.StatusCode);

        var listAccountsB = await clientA.GetAsync($"/api/v1/tenants/{firmaB.Id}/accounts");
        Assert.Equal(HttpStatusCode.NotFound, listAccountsB.StatusCode);

        // Univerzalna pretraga za korisnika A ne smije vratiti ni firmu ni partnera ni konto Firme B
        var searchB = await clientA.GetFromJsonAsync<List<JsonElement>>("/api/v1/search?q=Beta", JsonOpts);
        Assert.NotNull(searchB);
        Assert.Empty(searchB!);

        // 4. Provjera duplog JIB-a unutar iste firme -> 409 Conflict sa RFC 7807 code
        var dupJibResp = await clientA.PostAsJsonAsync($"/api/v1/tenants/{firmaA.Id}/partners", new
        {
            code = "PA-2",
            name = "Dupli JIB Partner",
            taxIdJib = "4209111111111",
            isCustomer = false,
            isSupplier = true,
            isBank = false,
            isInstitution = false
        });
        Assert.Equal(HttpStatusCode.Conflict, dupJibResp.StatusCode);
        var problemBody = await dupJibResp.Content.ReadAsStringAsync();
        Assert.Contains("partner.jib_exists", problemBody);
        Assert.Contains("correlationId", problemBody);
    }

    [Fact]
    public async Task NewTenant_InheritsStatutoryChartOfAccounts_AndSupportsModuleEntitlementsAndDashboard()
    {
        using var adminClient = CreateCookieClient();
        await EnsureAdminSignedInAsync(adminClient);

        var tenant = await CreateTenantViaApiAsync(adminClient, "COA-1", "Firma Kontni Plan d.o.o.", "4209333333331");

        // Automatski naslijeđen zakonski kontni okvir FBiH (Sloj 1)
        var accounts = await adminClient.GetFromJsonAsync<List<CompanyAccountDto>>(
            $"/api/v1/tenants/{tenant.Id}/accounts", JsonOpts);
        Assert.NotNull(accounts);
        Assert.True(accounts!.Count >= 50, "Nova firma mora automatski naslijediti zakonski kontni okvir.");
        Assert.Contains(accounts, a => a.Code == "211" && a.IsSynthetic && a.IsFromTemplate);
        Assert.Contains(accounts, a => a.Code == "432" && a.IsSynthetic && a.IsFromTemplate);

        // Dodavanje analitičkog konta (Sloj 2)
        var addAccResp = await adminClient.PostAsJsonAsync($"/api/v1/tenants/{tenant.Id}/accounts", new
        {
            code = "2110",
            name = "Kupci u zemlji — domaći pravni subjekti"
        });
        Assert.Equal(HttpStatusCode.OK, addAccResp.StatusCode);
        var analytic = await addAccResp.Content.ReadFromJsonAsync<CompanyAccountDto>(JsonOpts);
        Assert.NotNull(analytic);
        Assert.Equal("211", analytic!.ParentCode);
        Assert.False(analytic.IsSynthetic);

        // Aktivacija i deaktivacija modula po firmi + revizijski trag
        var enableResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}/modules", new
        {
            moduleKey = "kamate",
            isEnabled = true,
            reason = "Aktivacija za testiranje entitlement-a"
        });
        Assert.Equal(HttpStatusCode.OK, enableResp.StatusCode);

        var disableResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}/modules", new
        {
            moduleKey = "kamate",
            isEnabled = false,
            reason = "Deaktivacija za testiranje entitlement-a"
        });
        Assert.Equal(HttpStatusCode.OK, disableResp.StatusCode);
        var moduleList = await disableResp.Content.ReadFromJsonAsync<List<TenantModuleStatusDto>>(JsonOpts);
        Assert.Contains(moduleList!, m => m.ModuleKey == "kamate" && !m.IsEnabled);

        // Dashboard radi i vraća tačan broj konta i partnera
        var dashboard = await adminClient.GetFromJsonAsync<DashboardSummaryDto>(
            $"/api/v1/dashboard?tenantId={tenant.Id}", JsonOpts);
        Assert.NotNull(dashboard);
        Assert.Equal(tenant.Id, dashboard!.TenantId);
        Assert.True(dashboard.CompanyAccountsCount >= 51);

        // Audit log zabilježio promjene modula sa obrazloženjem
        var auditLogs = await adminClient.GetFromJsonAsync<List<AuditLogDto>>(
            $"/api/v1/audit/logs?tenantId={tenant.Id}&moduleKey=core", JsonOpts);
        Assert.NotNull(auditLogs);
        Assert.Contains(auditLogs!, l => l.Action == "tenant.module_disabled" && l.Reason == "Deaktivacija za testiranje entitlement-a");
    }

    [Fact]
    public async Task GlobalRegisters_AreSeededWithStatutoryRatesAndPublicHolidays()
    {
        using var client = factory.CreateClient();

        // Javni praznici za DateInput dostupni bez prijave
        var holidays = await client.GetFromJsonAsync<List<JsonElement>>("/api/v1/public/holidays?year=2026", JsonOpts);
        Assert.NotNull(holidays);
        Assert.True(holidays!.Count >= 8);

        // Regulatorne stope dostupne prijavljenom korisniku
        using var adminClient = CreateCookieClient();
        await EnsureAdminSignedInAsync(adminClient);

        var rates = await adminClient.GetFromJsonAsync<List<JsonElement>>("/api/v1/regulatory/rates", JsonOpts);
        Assert.NotNull(rates);
        Assert.True(rates!.Count >= 9); // FBiH/RS/BD zatezne kamate + PDV 17%
    }

    private HttpClient CreateCookieClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private async Task EnsureAdminSignedInAsync(HttpClient client)
    {
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = "AdminNova123!",
            rememberMe = false
        });
        if (resp.IsSuccessStatusCode) return;

        await LoginAndClearMustChangeAsync(client, "admin@biztools.ba", "AdminTest123!", "AdminNova123!");
    }

    private static async Task LoginAndClearMustChangeAsync(HttpClient client, string email, string currentPassword, string newPassword)
    {
        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = currentPassword,
            rememberMe = false
        });

        if (!loginResp.IsSuccessStatusCode)
        {
            loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email,
                password = newPassword,
                rememberMe = false
            });
        }

        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var me = await loginResp.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        if (me.GetProperty("mustChangePassword").GetBoolean())
        {
            var changeResp = await client.PostAsJsonAsync("/api/v1/auth/change-password", new
            {
                currentPassword,
                newPassword
            });
            Assert.Equal(HttpStatusCode.OK, changeResp.StatusCode);
        }
    }

    private static async Task<TenantDetailDto> CreateTenantViaApiAsync(HttpClient client, string code, string name, string jib)
    {
        var resp = await client.PostAsJsonAsync("/api/v1/tenants", new
        {
            code,
            name,
            taxIdJib = jib,
            jurisdiction = Jurisdiction.FBiH,
            sizeCategory = EntitySizeCategory.Small,
            isVatPayer = true,
            currency = "BAM",
            internalNotes = "Sistemska interna napomena (NotForChat)"
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Content.ReadFromJsonAsync<TenantDetailDto>(JsonOpts);
        Assert.NotNull(dto);
        return dto!;
    }

    private static async Task<AdminUserDto> CreateAndAssignUserAsync(
        HttpClient adminClient,
        string email,
        string fullName,
        string tempPassword,
        Guid tenantId,
        string role)
    {
        var createResp = await adminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email,
            fullName,
            temporaryPassword = tempPassword,
            roles = new[] { role },
            maxTenantsAllowed = 3
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOpts);
        Assert.NotNull(created);

        var assignResp = await adminClient.PostAsJsonAsync($"/api/v1/admin/users/{created!.Id}/tenants", new
        {
            tenantId,
            accessLevel = TenantAccessLevel.Full
        });
        Assert.Equal(HttpStatusCode.NoContent, assignResp.StatusCode);
        return created;
    }
}
