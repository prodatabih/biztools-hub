namespace BizTools.Core.Contracts.Common;

/// <summary>
/// Domenski izuzetak koji DomainExceptionMiddleware prevodi u RFC 7807 ProblemDetails (4xx) sa porukom za korisnika.
/// </summary>
public sealed class DomainException(
    string code,
    string message,
    int statusCode = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;

    public static DomainException NotFound(string code, string message) => new(code, message, 404);
    public static DomainException Forbidden(string code, string message) => new(code, message, 403);
    public static DomainException Conflict(string code, string message) => new(code, message, 409);
    public static DomainException PreconditionFailed(string code, string message) => new(code, message, 412);
    public static DomainException Validation(string code, string message) => new(code, message, 400);
}

public enum Jurisdiction
{
    FBiH = 1,
    RS = 2,
    BrckoDistrikt = 3
}

public enum EntitySizeCategory
{
    Micro = 1,
    Small = 2,
    Medium = 3,
    Large = 4
}

public enum TenantAccessLevel
{
    ReadOnly = 1,
    Full = 2
}

public enum AccountNaturalSide
{
    Debit = 1,
    Credit = 2
}

public enum AccountCategory
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5,
    OffBalance = 6
}

public enum RegulatoryRateCategory
{
    StatutoryInterest = 1,
    Vat = 2,
    PayrollContribution = 3,
    IncomeTax = 4,
    Other = 99
}

public enum NotificationSeverity
{
    Info = 1,
    Success = 2,
    Warning = 3,
    Error = 4
}
