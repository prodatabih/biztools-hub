using System.ComponentModel;
using BizTools.Api.Controllers;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using ModelContextProtocol.Server;

namespace BizTools.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpChatFileTools(
    IMcpToolRunner runner,
    IPlatformFileInbox fileInbox,
    IHttpContextAccessor httpContextAccessor,
    IConfiguration configuration)
{
    [McpMirrors(typeof(ChatFilesController), nameof(ChatFilesController.List))]
    [McpServerTool(Name = "moji_ucitani_fajlovi", ReadOnly = true, Title = "Lista učitanih fajlova za uvoz")]
    [Description("Vraća listu fajlova (Excel .xlsx, CSV, XML, PDF) koje je korisnik učitao u BizTools sandučić (u zadnja 24h) radi uvoza glavne knjige, kartice konta ili bruto bilansa.")]
    public Task<string> MojiUcitaniFajlovi(
        [Description("Opcioni ID firme (GUID) za filtriranje.")] Guid? firmaId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("moji_ucitani_fajlovi", new { firmaId },
            () => fileInbox.ListMyFilesAsync(firmaId, null, ct), ct);

    [McpMirrors(typeof(ChatFilesController), nameof(ChatFilesController.CreateUploadLink))]
    [McpServerTool(Name = "kreiraj_link_za_ucitavanje_fajla", ReadOnly = false, Title = "Kreiraj jednokratni link za učitavanje fajla")]
    [Description("Kreira siguran jednokratni web link (važi 60 minuta, do 100 MB; vraća i lokalno BiH vrijeme expiresAtLocal i expiresInMinutes) putem kojeg korisnik iz vanjskog chata (Gemini, ChatGPT, Claude) jednim klikom učita Excel (.xlsx), CSV ili XML fajl na BizTools server. Koristi OBAVEZNO kada korisnik želi uvesti Excel fajl a fajl još nije u listi moji_ucitani_fajlovi — NIKADA ne pokušavaj čitati .xlsx u Pythonu niti ručno prepisivati stotine redova!")]
    public Task<string> KreirajLinkZaUcitavanjeFajla(
        [Description("Opcioni ID firme (GUID) za koju se fajl učitava.")] Guid? firmaId = null,
        [Description("Kratak opis namjene (npr. 'Glavna knjiga 2025' ili 'Bruto bilans 2025').")] string? namjena = null,
        CancellationToken ct = default)
    {
        var baseUrl = ChatFilesController.ResolvePublicBaseUrl(httpContextAccessor.HttpContext, configuration);
        return runner.RunAsync("kreiraj_link_za_ucitavanje_fajla", new { firmaId, namjena },
            () => fileInbox.CreateUploadLinkAsync(firmaId, namjena, baseUrl, ct), ct);
    }

    [McpMirrors(typeof(ChatFilesController), nameof(ChatFilesController.Delete))]
    [McpServerTool(Name = "obrisi_ucitani_fajl", ReadOnly = false, Destructive = true, Title = "Obriši učitani fajl iz sandučića")]
    [Description("Trajno briše privremeno učitani fajl iz korisničkog sandučića.")]
    public Task<string> ObrisiUcitaniFajl(
        [Description("ID učitanog fajla (GUID).")] Guid fajlId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_ucitani_fajl", new { fajlId }, async () =>
        {
            await fileInbox.DeleteAsync(fajlId, ct);
            return new { ok = true, fajlId };
        }, ct);
}
