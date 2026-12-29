using System.Net;
using System.Text.Json;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BizTools.Core.Tests;

public sealed class HealthEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/api/v1/health")]
    public async Task HealthEndpoint_ReturnsOkWithPlatformPayload(string route)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("biztools-platform", doc.RootElement.GetProperty("service").GetString());
    }
}

public sealed class CoreContractAttributesTests
{
    [Fact]
    public void RequiresModuleAttribute_NormalizesKeyToLowercase()
    {
        var attr = new RequiresModuleAttribute("  Kamate ");
        Assert.Equal("kamate", attr.ModuleKey);
    }

    [Fact]
    public void RequiresModuleAttribute_ThrowsOnBlankKey()
    {
        Assert.Throws<ArgumentException>(() => new RequiresModuleAttribute("   "));
    }

    [Fact]
    public void PermissionAttributes_BuildDeterministicPolicyNames()
    {
        var single = new HasPermissionAttribute("partners.assigned.read");
        Assert.Equal("Perm:partners.assigned.read", single.Policy);

        var any = new HasAnyPermissionAttribute("partners.assigned.read", "partners.all.read");
        Assert.Equal("AnyPerm:partners.assigned.read,partners.all.read", any.Policy);
    }
}
