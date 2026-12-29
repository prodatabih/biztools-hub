using System.Reflection;

namespace BizTools.Core.Domain;

/// <summary>
/// Referentni marker za sklop BizTools.Core.Domain.
/// </summary>
public static class CoreDomainAssembly
{
    public static Assembly Assembly => typeof(CoreDomainAssembly).Assembly;
}
