using System.Globalization;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Kamate.Domain;
using Microsoft.Extensions.Logging;

namespace BizTools.Modules.Kamate.Application.Services;

/// <summary>
/// Event Bus handleri Modula 2 (Kamatni list i Planer kredita) za in-app i e-mail obavještenja.
/// </summary>
public sealed class InterestCaseCalculatedNotificationHandler(
    INotificationWriter notifications,
    ILogger<InterestCaseCalculatedNotificationHandler> logger) : IDomainEventHandler<InterestCaseCalculatedEvent>
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    public async Task HandleAsync(InterestCaseCalculatedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        try
        {
            var amountFormatted = domainEvent.GrandTotalDue.ToString("#,##0.00", BsCulture);
            await notifications.NotifyTenantAsync(
                domainEvent.TenantId.Value,
                KamatePermissions.ModuleKey,
                $"Izvršen obračun kamatnog lista ({domainEvent.CaseNumber})",
                $"Obračun za predmet {domainEvent.CaseNumber} je završen. Ukupan dug za uplatu iznosi {amountFormatted} KM.",
                NotificationSeverity.Info,
                linkUrl: "/kamate/predmeti",
                sendEmail: true,
                ct: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za InterestCaseCalculatedEvent (CaseId={CaseId}).", domainEvent.CaseId);
        }
    }
}

public sealed class LoanPlanSavedNotificationHandler(
    INotificationWriter notifications,
    ILogger<LoanPlanSavedNotificationHandler> logger) : IDomainEventHandler<LoanPlanSavedEvent>
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    public async Task HandleAsync(LoanPlanSavedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        try
        {
            var principalFormatted = domainEvent.PrincipalAmount.ToString("#,##0.00", BsCulture);
            await notifications.NotifyTenantAsync(
                domainEvent.TenantId.Value,
                KamatePermissions.ModuleKey,
                $"Sačuvan kreditni plan: {domainEvent.PlanName}",
                $"Kreditni plan \"{domainEvent.PlanName}\" (glavnica {principalFormatted} KM) je ažuriran. Ako je označen kao aktivan, mjesečne obaveze su dostupne u budžetiranju modula Analiza bilansa.",
                NotificationSeverity.Success,
                linkUrl: "/kamate/krediti",
                sendEmail: false,
                ct: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za LoanPlanSavedEvent (LoanPlanId={LoanPlanId}).", domainEvent.LoanPlanId);
        }
    }
}
