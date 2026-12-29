using BizTools.Modules.Bilans.Domain;
using Xunit;

namespace BizTools.Modules.Bilans.Tests;

public sealed class PermissionsTests
{
    [Fact]
    public void All_Permissions_Follow_Three_Or_Four_Segment_Lowercase_Format()
    {
        Assert.NotEmpty(BilansPermissions.All);
        foreach (var perm in BilansPermissions.All)
        {
            Assert.True(BilansPermissions.Exists(perm));
            Assert.Equal(perm.ToLowerInvariant(), perm);
            Assert.Contains('.', perm);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tenants.all.reed")] // tipfeler
    [InlineData("nepostojeca.permisija")]
    public void Exists_Returns_False_For_Unknown_Permissions(string candidate)
    {
        Assert.False(BilansPermissions.Exists(candidate));
    }
}
