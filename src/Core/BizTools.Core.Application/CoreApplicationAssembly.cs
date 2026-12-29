using System.Reflection;

namespace BizTools.Core.Application;

/// <summary>
/// Referentni marker za sklop BizTools.Core.Application.
/// </summary>
public static class CoreApplicationAssembly
{
    public static Assembly Assembly => typeof(CoreApplicationAssembly).Assembly;
}
