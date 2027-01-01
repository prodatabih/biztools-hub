namespace BizTools.Modules.Bilans.Domain;

public enum PolicyStatus
{
    Draft = 1,
    Approved = 2
}

public enum NotesStatus
{
    Draft = 1,
    Approved = 2
}

/// <summary>
/// Poslovna i računovodstvena politika klijenta, verzionisana po fiskalnoj godini.
/// </summary>
public sealed class AccountingPolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public int FiscalYear { get; set; }
    public int Version { get; set; } = 1;
    public string? FileName { get; set; }
    public string RawText { get; set; } = string.Empty;
    public string ExtractedRulesJson { get; set; } = "{}";
    public PolicyStatus Status { get; set; } = PolicyStatus.Draft;
    public Guid CreatedByUserId { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ApprovedAt { get; set; }
}

/// <summary>
/// Stavka analitičke kartice konta za aging, Top 10 partnera, direktni Cash Flow, ad-hoc analitiku
/// i povezivanje sa centralnim šifarnikom partnera (core.partners putem CorePartnerId).
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public string AccountCode { get; set; } = string.Empty;
    public DateOnly PostingDate { get; set; }
    public DateOnly? DocumentDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;

    /// <summary>Izvorna šifra/JIB partnera iz ERP fajla.</summary>
    public string? PartnerId { get; set; }

    /// <summary>Povezani UUID partnera u centralnom šifarniku core.partners (uparen preko IPartnerResolver).</summary>
    public Guid? CorePartnerId { get; set; }

    public string? PartnerName { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public decimal RunningBalance { get; set; }
    public string? CostCenter { get; set; }
    public string? ProfitCenter { get; set; }
    public string? ProjectCode { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Trajni status asinhronog posla uvoza (glavna knjiga / kartice konta ili bruto bilans) za višemilionske fajlove bez HTTP/MCP timeout-a.
/// </summary>
public sealed class ImportJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid FiscalPeriodId { get; set; }
    public Guid FileId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string JobType { get; set; } = "Ledger"; // Ledger | TrialBalance
    public string Status { get; set; } = "Queued"; // Queued | Running | Completed | Failed
    public string Stage { get; set; } = "U redu za obradu";
    public int ProgressPct { get; set; }
    public int TotalRows { get; set; }
    public int ProcessedRows { get; set; }
    public string OptionsJson { get; set; } = "{}";
    public string? ResultJson { get; set; }
    public string? ErrorMessage { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>
/// AI-asistirani nacrt i odobrena verzija Bilješki uz finansijske izvještaje.
/// </summary>
public sealed class FinancialNotesDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid FiscalPeriodId { get; set; }
    public FiscalPeriod FiscalPeriod { get; set; } = null!;
    public int Version { get; set; } = 1;
    public string MarkdownContent { get; set; } = string.Empty;
    public NotesStatus Status { get; set; } = NotesStatus.Draft;
    public Guid CreatedByUserId { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
