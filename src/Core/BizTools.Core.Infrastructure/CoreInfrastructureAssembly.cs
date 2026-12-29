using System.Reflection;

namespace BizTools.Core.Infrastructure;

/// <summary>
/// Referentni marker za sklop BizTools.Core.Infrastructure.
/// </summary>
public static class CoreInfrastructureAssembly
{
    public static Assembly Assembly => typeof(CoreInfrastructureAssembly).Assembly;
}
