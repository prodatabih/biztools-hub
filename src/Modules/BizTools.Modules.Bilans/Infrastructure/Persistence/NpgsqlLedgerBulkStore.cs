using System.Data;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace BizTools.Modules.Bilans.Infrastructure.Persistence;

/// <summary>
/// Visokoperformansni PostgreSQL UNNEST bulk writer za višemilionske uvoze glavne knjige.
/// Potpuno je kompatibilan sa FORCE ROW LEVEL SECURITY i radi unutar atomske EF Core transakcije.
/// </summary>
public sealed class NpgsqlLedgerBulkStore(BilansDbContext db) : ILedgerBulkStore
{
    private const int BatchSize = 5000;

    private const string UnnestInsertSql = """
        INSERT INTO bilans.ledger_entries (
            "Id", "TenantId", "FiscalPeriodId", "AccountCode",
            "PostingDate", "DocumentDate", "DueDate", "DocumentNumber",
            "PartnerId", "CorePartnerId", "PartnerName", "Description",
            "Debit", "Credit", "RunningBalance",
            "CostCenter", "ProfitCenter", "ProjectCode", "ImportedAt"
        )
        SELECT * FROM unnest(
            @p_id, @p_tenant_id, @p_period_id, @p_account_code,
            @p_posting_date, @p_doc_date, @p_due_date, @p_doc_number,
            @p_partner_id, @p_core_partner_id, @p_partner_name, @p_description,
            @p_debit, @p_credit, @p_running_balance,
            @p_cost_center, @p_profit_center, @p_project_code, @p_imported_at
        );
        """;

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null)
            return await action(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await action(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task ReplaceAndBulkInsertAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        bool replaceExisting,
        IReadOnlyList<string> accountCodesToReplace,
        IReadOnlyList<LedgerEntry> entries,
        Action<int>? onBatchInserted = null,
        CancellationToken ct = default)
    {
        if (replaceExisting && accountCodesToReplace.Count > 0)
        {
            // 1 SQL DELETE upit (bez učitavanja 50.000+ redova u memoriju!)
            await db.LedgerEntries
                .Where(e => e.TenantId == tenantId &&
                            e.FiscalPeriodId == fiscalPeriodId &&
                            accountCodesToReplace.Contains(e.AccountCode))
                .ExecuteDeleteAsync(ct);
        }

        if (entries.Count == 0)
            return;

        if (!db.Database.IsNpgsql())
        {
            var prevDetect = db.ChangeTracker.AutoDetectChangesEnabled;
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                db.LedgerEntries.AddRange(entries);
                await db.SaveChangesAsync(ct);
                onBatchInserted?.Invoke(entries.Count);
            }
            finally
            {
                db.ChangeTracker.AutoDetectChangesEnabled = prevDetect;
            }
            return;
        }

        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await db.Database.OpenConnectionAsync(ct);

        var npgsqlTx = db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

        var inserted = 0;
        for (var offset = 0; offset < entries.Count; offset += BatchSize)
        {
            var count = Math.Min(BatchSize, entries.Count - offset);

            var ids = new Guid[count];
            var tenantIds = new Guid[count];
            var periodIds = new Guid[count];
            var accountCodes = new string[count];
            var postingDates = new DateOnly[count];
            var docDates = new DateOnly?[count];
            var dueDates = new DateOnly?[count];
            var docNumbers = new string[count];
            var partnerIds = new string?[count];
            var corePartnerIds = new Guid?[count];
            var partnerNames = new string?[count];
            var descriptions = new string[count];
            var debits = new decimal[count];
            var credits = new decimal[count];
            var runningBalances = new decimal[count];
            var costCenters = new string?[count];
            var profitCenters = new string?[count];
            var projectCodes = new string?[count];
            var importedAts = new DateTimeOffset[count];

            for (var i = 0; i < count; i++)
            {
                var e = entries[offset + i];
                ids[i] = e.Id;
                tenantIds[i] = e.TenantId;
                periodIds[i] = e.FiscalPeriodId;
                accountCodes[i] = e.AccountCode;
                postingDates[i] = e.PostingDate;
                docDates[i] = e.DocumentDate;
                dueDates[i] = e.DueDate;
                docNumbers[i] = e.DocumentNumber;
                partnerIds[i] = e.PartnerId;
                corePartnerIds[i] = e.CorePartnerId;
                partnerNames[i] = e.PartnerName;
                descriptions[i] = e.Description;
                debits[i] = e.Debit;
                credits[i] = e.Credit;
                runningBalances[i] = e.RunningBalance;
                costCenters[i] = e.CostCenter;
                profitCenters[i] = e.ProfitCenter;
                projectCodes[i] = e.ProjectCode;
                importedAts[i] = e.ImportedAt.ToUniversalTime();
            }

            await using var cmd = new NpgsqlCommand(UnnestInsertSql, conn, npgsqlTx);
            cmd.CommandTimeout = 180;
            cmd.Parameters.Add(new NpgsqlParameter<Guid[]>("p_id", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { TypedValue = ids });
            cmd.Parameters.Add(new NpgsqlParameter<Guid[]>("p_tenant_id", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { TypedValue = tenantIds });
            cmd.Parameters.Add(new NpgsqlParameter<Guid[]>("p_period_id", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { TypedValue = periodIds });
            cmd.Parameters.Add(new NpgsqlParameter<string[]>("p_account_code", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = accountCodes });
            cmd.Parameters.Add(new NpgsqlParameter<DateOnly[]>("p_posting_date", NpgsqlDbType.Array | NpgsqlDbType.Date) { TypedValue = postingDates });
            cmd.Parameters.Add(new NpgsqlParameter<DateOnly?[]>("p_doc_date", NpgsqlDbType.Array | NpgsqlDbType.Date) { TypedValue = docDates });
            cmd.Parameters.Add(new NpgsqlParameter<DateOnly?[]>("p_due_date", NpgsqlDbType.Array | NpgsqlDbType.Date) { TypedValue = dueDates });
            cmd.Parameters.Add(new NpgsqlParameter<string[]>("p_doc_number", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = docNumbers });
            cmd.Parameters.Add(new NpgsqlParameter<string?[]>("p_partner_id", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = partnerIds });
            cmd.Parameters.Add(new NpgsqlParameter<Guid?[]>("p_core_partner_id", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { TypedValue = corePartnerIds });
            cmd.Parameters.Add(new NpgsqlParameter<string?[]>("p_partner_name", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = partnerNames });
            cmd.Parameters.Add(new NpgsqlParameter<string[]>("p_description", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = descriptions });
            cmd.Parameters.Add(new NpgsqlParameter<decimal[]>("p_debit", NpgsqlDbType.Array | NpgsqlDbType.Numeric) { TypedValue = debits });
            cmd.Parameters.Add(new NpgsqlParameter<decimal[]>("p_credit", NpgsqlDbType.Array | NpgsqlDbType.Numeric) { TypedValue = credits });
            cmd.Parameters.Add(new NpgsqlParameter<decimal[]>("p_running_balance", NpgsqlDbType.Array | NpgsqlDbType.Numeric) { TypedValue = runningBalances });
            cmd.Parameters.Add(new NpgsqlParameter<string?[]>("p_cost_center", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = costCenters });
            cmd.Parameters.Add(new NpgsqlParameter<string?[]>("p_profit_center", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = profitCenters });
            cmd.Parameters.Add(new NpgsqlParameter<string?[]>("p_project_code", NpgsqlDbType.Array | NpgsqlDbType.Varchar) { TypedValue = projectCodes });
            cmd.Parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("p_imported_at", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { TypedValue = importedAts });

            await cmd.ExecuteNonQueryAsync(ct);

            inserted += count;
            onBatchInserted?.Invoke(inserted);
        }
    }
}
