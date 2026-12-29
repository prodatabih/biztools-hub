using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/tenants/{tenantId:guid}/accounts")]
public sealed class AccountsController(IChartOfAccountsService accountsService) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead)]
    public async Task<ActionResult<IReadOnlyList<CompanyAccountDto>>> List(
        Guid tenantId,
        [FromQuery] string? search = null,
        [FromQuery] int? classDigit = null,
        [FromQuery] string? codePrefix = null,
        [FromQuery] bool? isSynthetic = null,
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default) =>
        Ok(await accountsService.ListAsync(
            tenantId,
            new AccountFilter(search, classDigit, codePrefix, isSynthetic, includeInactive),
            ct));

    [HttpPost]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    public async Task<ActionResult<CompanyAccountDto>> Create(
        Guid tenantId,
        [FromBody] SaveCompanyAccountRequest request,
        CancellationToken ct = default) =>
        Ok(await accountsService.CreateAsync(tenantId, request, ct));

    [HttpPut("{accountId:guid}")]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    public async Task<ActionResult<CompanyAccountDto>> Update(
        Guid tenantId,
        Guid accountId,
        [FromBody] SaveCompanyAccountRequest request,
        CancellationToken ct = default) =>
        Ok(await accountsService.UpdateAsync(tenantId, accountId, request, ct));

    [HttpDelete("{accountId:guid}")]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    public async Task<IActionResult> Deactivate(
        Guid tenantId,
        Guid accountId,
        CancellationToken ct = default)
    {
        await accountsService.DeactivateAsync(tenantId, accountId, ct);
        return NoContent();
    }
}
