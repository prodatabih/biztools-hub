using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Domain;
using Microsoft.Extensions.Logging;

namespace BizTools.Modules.Bilans.Application.Services;

/// <summary>
/// Event Bus handleri Modula 1 (Analiza bilansa) za in-app i e-mail obavještenja i podsjetnike.
/// Nijedan handler ne smije prekinuti osnovnu poslovnu operaciju u slučaju greške obavještavanja.
/// </summary>
public sealed class TrialBalanceImportedNotificationHandler(
    INotificationWriter notifications,
    ControllingService controllingService,
    IEventBus eventBus,
    ILogger<TrialBalanceImportedNotificationHandler> logger) : IDomainEventHandler<TrialBalanceImportedEvent>
{
    public async Task HandleAsync(TrialBalanceImportedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        var tenantId = domainEvent.TenantId.Value;

        try
        {
            if (!domainEvent.IsBalanced)
            {
                await notifications.NotifyTenantAsync(
                    tenantId,
                    BilansPermissions.ModuleKey,
                    "Bruto bilans nije uravnotežen",
                    $"Uvezeni bruto bilans ({domainEvent.LineCount} stavki) ima odstupanje između dugovne i potražne strane. Provjerite knjiženja prije obračuna izvještaja.",
                    NotificationSeverity.Warning,
                    linkUrl: "/bilans/bruto-bilans",
                    sendEmail: true,
                    ct: cancellationToken);
            }
            else
            {
                await notifications.NotifyTenantAsync(
                    tenantId,
                    BilansPermissions.ModuleKey,
                    "Bruto bilans uvezen — podsjetnik na zaključavanje perioda",
                    $"Uspješno je uvezen uravnotežen bruto bilans ({domainEvent.LineCount} stavki). Nakon kontrole finansijskih izvještaja zaključajte fiskalni period.",
                    NotificationSeverity.Info,
                    linkUrl: "/bilans/periodi",
                    sendEmail: false,
                    ct: cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za TrialBalanceImportedEvent (Tenant={TenantId}).", tenantId);
        }

        // Provjeri da li uvoz otkriva otvorene kritične anomalije i po potrebi objavi AnomalyDetectedEvent
        try
        {
            var anomalies = await controllingService.GetRollingAnomaliesAsync(tenantId, domainEvent.FiscalPeriodId, 6, cancellationToken);
            var openAnomalies = anomalies
                .Where(a => string.Equals(a.ReviewStatus, "Open", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var criticalCount = openAnomalies.Count(a => string.Equals(a.Severity, "Critical", StringComparison.OrdinalIgnoreCase));
            var warningCount = openAnomalies.Count(a => string.Equals(a.Severity, "Warning", StringComparison.OrdinalIgnoreCase));

            if (criticalCount > 0)
            {
                await eventBus.PublishAsync(new AnomalyDetectedEvent(
                    tenantId,
                    domainEvent.FiscalPeriodId,
                    criticalCount,
                    warningCount,
                    DateTimeOffset.UtcNow), cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Preskočena automatska detekcija anomalija nakon uvoza bruto bilansa (Tenant={TenantId}).", tenantId);
        }
    }
}

public sealed class AnomalyDetectedNotificationHandler(
    INotificationWriter notifications,
    ILogger<AnomalyDetectedNotificationHandler> logger) : IDomainEventHandler<AnomalyDetectedEvent>
{
    public async Task HandleAsync(AnomalyDetectedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        try
        {
            var severity = domainEvent.CriticalCount > 0
                ? NotificationSeverity.Error
                : NotificationSeverity.Warning;

            await notifications.NotifyTenantAsync(
                domainEvent.TenantId.Value,
                BilansPermissions.ModuleKey,
                domainEvent.CriticalCount > 0
                    ? "Detektovana kritična anomalija u bilansu"
                    : "Detektovane anomalije u bilansu",
                $"U periodu je otkriveno {domainEvent.CriticalCount} kritičnih anomalija i {domainEvent.WarningCount} upozorenja. Otvorite BI i kontroling radi pregleda i ocjene.",
                severity,
                linkUrl: "/bilans/kontroling",
                sendEmail: domainEvent.CriticalCount > 0,
                ct: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za AnomalyDetectedEvent (Tenant={TenantId}).", domainEvent.TenantId);
        }
    }
}

public sealed class FiscalPeriodLockedNotificationHandler(
    INotificationWriter notifications,
    ILogger<FiscalPeriodLockedNotificationHandler> logger) : IDomainEventHandler<FiscalPeriodLockedEvent>
{
    public async Task HandleAsync(FiscalPeriodLockedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        try
        {
            await notifications.NotifyTenantAsync(
                domainEvent.TenantId.Value,
                BilansPermissions.ModuleKey,
                $"Fiskalni period {domainEvent.Month:D2}/{domainEvent.Year} je zaključan",
                $"Fiskalni period {domainEvent.Month:D2}/{domainEvent.Year} je zvanično zaključan. Dalje izmjene bruto bilansa i kartica zahtijevaju obrazloženo otključavanje.",
                NotificationSeverity.Success,
                linkUrl: "/bilans/periodi",
                sendEmail: false,
                ct: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za FiscalPeriodLockedEvent (Tenant={TenantId}).", domainEvent.TenantId);
        }
    }
}

public sealed class LedgerImportedNotificationHandler(
    INotificationWriter notifications,
    ILogger<LedgerImportedNotificationHandler> logger) : IDomainEventHandler<LedgerImportedEvent>
{
    public async Task HandleAsync(LedgerImportedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (!domainEvent.TenantId.HasValue)
            return;

        try
        {
            await notifications.NotifyTenantAsync(
                domainEvent.TenantId.Value,
                BilansPermissions.ModuleKey,
                "Uvezena glavna knjiga i analitičke kartice",
                $"Uvezeno je {domainEvent.EntryCount} stavki glavne knjige ({domainEvent.MatchedPartnersCount} povezanih partnera). Otvorene stavke su odmah dostupne i modulu Kamatni list.",
                NotificationSeverity.Info,
                linkUrl: "/bilans/kartice",
                sendEmail: false,
                ct: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjelo slanje obavještenja za LedgerImportedEvent (Tenant={TenantId}).", domainEvent.TenantId);
        }
    }
}

/// <summary>
/// Propagira ažurirani naziv konta iz centralnog Kontnog plana na aktivne bruto bilanse svih OTVORENIH perioda firme
/// (zaključani periodi ostaju neizmijenjeni radi revizijskog integriteta).
/// </summary>
public sealed class CompanyAccountNamePropagationHandler(
    Application.Abstractions.IBilansDbContext db,
    ILogger<CompanyAccountNamePropagationHandler> logger) : IDomainEventHandler<CompanyAccountNameUpdatedEvent>
{
    public async Task HandleAsync(CompanyAccountNameUpdatedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        try
        {
            var openPeriodIds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                db.FiscalPeriods
                    .Where(p => p.TenantId == domainEvent.TenantId && p.Status != FiscalPeriodStatus.Locked)
                    .Select(p => p.Id),
                cancellationToken);

            if (openPeriodIds.Count == 0)
                return;

            await Microsoft.EntityFrameworkCore.RelationalQueryableExtensions.ExecuteUpdateAsync(
                db.TrialBalanceLines
                    .Where(l => l.TenantId == domainEvent.TenantId &&
                                l.AccountCode == domainEvent.AccountCode &&
                                openPeriodIds.Contains(l.FiscalPeriodId)),
                s => s.SetProperty(l => l.AccountName, domainEvent.NewName),
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspjela propagacija naziva konta {Code} za firmu {TenantId}.", domainEvent.AccountCode, domainEvent.TenantId);
        }
    }
}
