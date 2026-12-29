using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BizTools.Api.Mcp;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BizTools.Core.Tests;

/// <summary>
/// Integracioni MCP test sa generičkim korisnicima (citac, radnik, bez.chata) po docs/SKILL.md §4.9:
/// - cookie autentifikacija odbijena na /mcp (401)
/// - bez.chata (bez mcp.use) odbijen na /mcp
/// - citac vidi samo alate za čitanje i ne može pozvati alat za upis
/// - radnik vidi i alate za upis
/// - polja sa [NotForChat] se nikada ne šalju u odgovoru
/// - poziv se bilježi u core.mcp_call_logs
/// </summary>
[Collection("PostgresCore")]
public sealed class McpIntegrationTests(PostgresCoreWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task UnifiedMcpServer_EnforcesTokenOnlyAuthPermissionsNotForChatAndCallLogging()
    {
        // 1. Pripremi testne generičke korisnike (citac, radnik, bez.chata) i firmu
        var (tenantId, citacToken, radnikToken, bezChataToken) = await SeedMcpTestFixturesAsync();

        // 2. Cookie sesija je STROGO ZABRANJENA na /mcp (401)
        using var cookieClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var loginResp = await cookieClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "radnik@test.local",
            password = "TestUser123!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var cookieMcpResp = await SendMcpJsonRpcAsync(cookieClient, null, new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/list",
            @params = new { }
        });
        Assert.Equal(HttpStatusCode.Unauthorized, cookieMcpResp.StatusCode);

        // 3. Korisnik bez.chata (nema permisiju mcp.use) ne smije pristupiti /mcp
        using var rawClient = factory.CreateClient();
        var bezChataResp = await SendMcpJsonRpcAsync(rawClient, bezChataToken, new
        {
            jsonrpc = "2.0",
            id = 2,
            method = "tools/list",
            @params = new { }
        });
        Assert.True(
            bezChataResp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"Očekivano 401 ili 403 za korisnika bez mcp.use, dobijeno {bezChataResp.StatusCode}.");

        // 4. citac u tools/list vidi samo read alate (firme, partneri, ko_sam_ja), a NE vidi write alate (kreiraj_partnera)
        var citacToolsResp = await SendMcpJsonRpcAsync(rawClient, citacToken, new
        {
            jsonrpc = "2.0",
            id = 3,
            method = "tools/list",
            @params = new { }
        });
        Assert.Equal(HttpStatusCode.OK, citacToolsResp.StatusCode);
        var citacToolNames = ExtractToolNames(await citacToolsResp.Content.ReadAsStringAsync());
        Assert.Contains("ko_sam_ja", citacToolNames);
        Assert.Contains("firme", citacToolNames);
        Assert.Contains("partneri", citacToolNames);
        Assert.DoesNotContain("kreiraj_partnera", citacToolNames);
        Assert.DoesNotContain("kreiraj_firmu", citacToolNames);

        // 5. radnik u tools/list vidi i read i write alate
        var radnikToolsResp = await SendMcpJsonRpcAsync(rawClient, radnikToken, new
        {
            jsonrpc = "2.0",
            id = 4,
            method = "tools/list",
            @params = new { }
        });
        Assert.Equal(HttpStatusCode.OK, radnikToolsResp.StatusCode);
        var radnikToolNames = ExtractToolNames(await radnikToolsResp.Content.ReadAsStringAsync());
        Assert.Contains("partneri", radnikToolNames);
        Assert.Contains("kreiraj_partnera", radnikToolNames);

        // 6. citac NE može pozvati kreiraj_partnera čak ni kad zna njegovo ime
        var citacWriteResp = await SendMcpJsonRpcAsync(rawClient, citacToken, new
        {
            jsonrpc = "2.0",
            id = 5,
            method = "tools/call",
            @params = new
            {
                name = "kreiraj_partnera",
                arguments = new { firmaId = tenantId, sifra = "ZAB-1", naziv = "Zabranjeni Partner" }
            }
        });
        var citacWriteBody = await citacWriteResp.Content.ReadAsStringAsync();
        Assert.True(
            citacWriteResp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
            || citacWriteBody.Contains("\"error\"", StringComparison.OrdinalIgnoreCase)
            || citacWriteBody.Contains("\"isError\":true", StringComparison.OrdinalIgnoreCase),
            $"citac ne smije uspješno izvršiti alat za upis. Status={citacWriteResp.StatusCode}, Body={citacWriteBody}");

        // 7. citac zove firma_detalji — odgovor NE smije sadržavati [NotForChat] polje internalNotes
        var detailResp = await SendMcpJsonRpcAsync(rawClient, citacToken, new
        {
            jsonrpc = "2.0",
            id = 6,
            method = "tools/call",
            @params = new
            {
                name = "firma_detalji",
                arguments = new { firmaId = tenantId }
            }
        });
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detailBody = await detailResp.Content.ReadAsStringAsync();
        Assert.Contains("MCP-TEST", detailBody);
        Assert.DoesNotContain("STROGO_INTERNA_NAPOMENA_NOT_FOR_CHAT", detailBody);
        Assert.DoesNotContain("internalNotes", detailBody);

        // 8. Provjeri da je poziv zabilježen u core.mcp_call_logs
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();
        using (bypass.BeginBypass())
        {
            var logged = await db.McpCallLogs.AnyAsync(c => c.ToolName == "firma_detalji" && c.UserEmail == "citac@test.local");
            Assert.True(logged, "MCP poziv mora biti zabilježen u core.mcp_call_logs.");
        }
    }

    private async Task<(Guid TenantId, string CitacToken, string RadnikToken, string BezChataToken)> SeedMcpTestFixturesAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();

        using (bypass.BeginBypass())
        {
            var tenant = new Tenant
            {
                Code = "MCP-TEST",
                Name = "MCP Testna Firma d.o.o.",
                TaxIdJib = "4208888888881",
                Jurisdiction = Jurisdiction.FBiH,
                InternalNotes = "STROGO_INTERNA_NAPOMENA_NOT_FOR_CHAT"
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();

            var citac = await EnsureTestUserAsync(userManager, db, "citac@test.local", "Test Čitač", CoreDbSeeder.ViewerRoleName, tenant.Id,
                extraGrants: [CorePermissions.McpUse]);
            var radnik = await EnsureTestUserAsync(userManager, db, "radnik@test.local", "Test Radnik", CoreDbSeeder.AccountantRoleName, tenant.Id);
            var bezChata = await EnsureTestUserAsync(userManager, db, "bez.chata@test.local", "Bez Chata", CoreDbSeeder.AccountantRoleName, tenant.Id,
                revokes: [CorePermissions.McpUse]);

            var citacToken = await InsertTokenAsync(db, citac.Id, "Citac Token");
            var radnikToken = await InsertTokenAsync(db, radnik.Id, "Radnik Token");
            var bezChataToken = await InsertTokenAsync(db, bezChata.Id, "BezChata Token");

            return (tenant.Id, citacToken, radnikToken, bezChataToken);
        }
    }

    private static async Task<AppUser> EnsureTestUserAsync(
        UserManager<AppUser> userManager,
        CoreDbContext db,
        string email,
        string fullName,
        string role,
        Guid tenantId,
        string[]? extraGrants = null,
        string[]? revokes = null)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName,
                IsActive = true,
                MustChangePassword = false,
                IsLinkedToProfile = true
            };
            var res = await userManager.CreateAsync(user, "TestUser123!");
            Assert.True(res.Succeeded, string.Join(", ", res.Errors.Select(e => e.Description)));
            await userManager.AddToRoleAsync(user, role);
        }

        if (!await db.UserTenantAccesses.AnyAsync(a => a.UserId == user.Id && a.TenantId == tenantId))
        {
            db.UserTenantAccesses.Add(new UserTenantAccess
            {
                UserId = user.Id,
                TenantId = tenantId,
                AccessLevel = TenantAccessLevel.Full
            });
        }

        foreach (var g in extraGrants ?? [])
        {
            if (!await db.UserPermissionOverrides.AnyAsync(o => o.UserId == user.Id && o.Permission == g))
                db.UserPermissionOverrides.Add(new UserPermissionOverride { UserId = user.Id, Permission = g, IsGranted = true });
        }

        foreach (var r in revokes ?? [])
        {
            if (!await db.UserPermissionOverrides.AnyAsync(o => o.UserId == user.Id && o.Permission == r))
                db.UserPermissionOverrides.Add(new UserPermissionOverride { UserId = user.Id, Permission = r, IsGranted = false });
        }

        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<string> InsertTokenAsync(CoreDbContext db, Guid userId, string name)
    {
        var plaintext = $"bt_mcp_{Guid.NewGuid():N}{Guid.NewGuid():N}";
        var hash = BizTools.Core.Application.Services.McpTokenService.ComputeSha256Hex(plaintext);
        db.McpTokens.Add(new McpToken
        {
            UserId = userId,
            Name = name,
            TokenPrefix = plaintext[..15],
            TokenHash = hash,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(90)
        });
        await db.SaveChangesAsync();
        return plaintext;
    }

    private static async Task<HttpResponseMessage> SendMcpJsonRpcAsync(HttpClient client, string? bearerToken, object payload)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrEmpty(bearerToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        req.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json");
        return await client.SendAsync(req);
    }

    private static HashSet<string> ExtractToolNames(string rawResponse)
    {
        // Streamable HTTP može vratiti SSE ("data: {...}") ili čisti JSON
        var jsonPayload = rawResponse.TrimStart();
        if (jsonPayload.StartsWith("event:", StringComparison.OrdinalIgnoreCase) ||
            jsonPayload.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var dataLine = rawResponse
                .Split('\n')
                .Select(l => l.Trim())
                .LastOrDefault(l => l.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
            jsonPayload = dataLine is not null ? dataLine["data:".Length..].Trim() : "{}";
        }

        using var doc = JsonDocument.Parse(jsonPayload);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (doc.RootElement.TryGetProperty("result", out var res) &&
            res.TryGetProperty("tools", out var tools) &&
            tools.ValueKind == JsonValueKind.Array)
        {
            foreach (var tool in tools.EnumerateArray())
            {
                if (tool.TryGetProperty("name", out var n) && n.GetString() is string name)
                    names.Add(name);
            }
        }
        return names;
    }
}

public sealed class McpOutputUnitTests
{
    private sealed record SampleSecretDto(
        string Name,
        string DetailUrl,
        [property: NotForChat] string SecretNote);

    [Fact]
    public void McpOutput_StripsNotForChatProperties_AndEnforcesRowLimit()
    {
        var single = new SampleSecretDto("Čelik d.o.o.", "/partneri/1", "POVERLJIVO_123");
        var (singleJson, _) = McpOutput.FormatResult(single);

        Assert.Contains("Čelik d.o.o.", singleJson);
        Assert.Contains("detailUrl", singleJson);
        Assert.DoesNotContain("POVERLJIVO_123", singleJson);
        Assert.DoesNotContain("secretNote", singleJson);

        // Lista > 500 redova mora biti skraćena na 500 i bez *Url polja
        var many = Enumerable.Range(1, 550)
            .Select(i => new SampleSecretDto($"Partner {i}", $"/partneri/{i}", $"Tajna {i}"))
            .ToList();
        var (listJson, rows) = McpOutput.FormatResult(many);

        Assert.Equal(McpOutput.MaxRowsPerList, rows);
        Assert.Contains("suzi filter", listJson);
        Assert.DoesNotContain("detailUrl", listJson);
        Assert.DoesNotContain("Tajna", listJson);
    }
}
