using System.ComponentModel;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Api;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using ModelContextProtocol.Server;

namespace BizTools.Modules.Bilans.Mcp;

[McpServerToolType]
[RequiresModule(BilansPermissions.ModuleKey)]
public sealed class McpImportJobTools(IMcpToolRunner runner, BilansImportJobService importJobs)
{
    [McpMirrors(typeof(ImportJobsController), nameof(ImportJobsController.GetStatus))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    [McpServerTool(Name = "status_uvoza", ReadOnly = true, Title = "Status posla uvoza")]
    [Description("Provjerava status i napredak pozadinskog posla uvoza glavne knjige ili bruto bilansa (Queued, Running, Completed, Failed). Kada je Completed, vraća kompletan sažetak uvoza (summary). Pozivaj ponovo nakon nekoliko sekundi ako je status Running ili Queued.")]
    public Task<string> StatusUvoza(
        [Description("Id posla uvoza (GUID) koji je vratio alat uvezi_ucitanu_karticu_konta ili uvezi_ucitani_bruto_bilans.")] Guid jobId,
        CancellationToken ct = default) =>
        runner.RunAsync("status_uvoza", new { jobId },
            () => importJobs.GetJobAsync(jobId, ct), ct);

    [McpMirrors(typeof(ImportJobsController), nameof(ImportJobsController.List))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    [McpServerTool(Name = "lista_uvoza_poslova", ReadOnly = true, Title = "Lista poslova uvoza")]
    [Description("Vraća listu nedavnih poslova uvoza glavne knjige i bruto bilansa za firmu (status, faza, broj obrađenih stavki i eventualne greške).")]
    public Task<string> ListaUvozaPoslova(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Maksimalan broj poslova (1–100, podrazumijevano 20).")] int limit = 20,
        CancellationToken ct = default) =>
        runner.RunAsync("lista_uvoza_poslova", new { firmaId, limit },
            () => importJobs.ListJobsAsync(firmaId, limit, ct), ct);
}
