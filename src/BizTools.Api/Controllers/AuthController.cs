using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using System.Text;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    ICurrentUser currentUser,
    IEmailSender emailSender,
    IAuditWriter audit,
    IConfiguration configuration) : ControllerBase
{
    public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
    public sealed record RegisterRequest(string Email, string FullName, string Password);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record ForgotPasswordRequest(string Email);
    public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

    [HttpPost("login")]
    [AllowAnonymous]
    [NoMcp("Autentifikacija lozinkom i izdavanje sesije izvršava se isključivo u web aplikaciji.")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var user = await userManager.FindByEmailAsync(email);

        if (user is null || !user.IsActive)
            throw DomainException.Validation("auth.invalid_credentials", "Pogrešan e-mail ili lozinka.");

        var result = await signInManager.PasswordSignInAsync(user, request.Password, request.RememberMe, lockoutOnFailure: true);

        if (result.IsLockedOut)
            throw DomainException.Forbidden("auth.locked_out", "Nalog je privremeno zaključan zbog više neuspješnih pokušaja. Pokušajte ponovo za 15 minuta.");

        if (!result.Succeeded)
            throw DomainException.Validation("auth.invalid_credentials", "Pogrešan e-mail ili lozinka.");

        await audit.WriteAsync("core", "auth.login", "AppUser", user.Id.ToString(), $"Uspješna prijava korisnika '{user.Email}'.", ct: ct);

        return Ok(await BuildMeResponseAsync(user));
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [NoMcp("Samostalna registracija korisničkog naloga dostupna je isključivo na ekranu prijave.")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw DomainException.Validation("auth.invalid_email", "Unesite ispravnu e-mail adresu.");

        if (string.IsNullOrWhiteSpace(request.FullName))
            throw DomainException.Validation("auth.invalid_name", "Ime i prezime je obavezno.");

        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
            throw DomainException.Conflict("auth.email_exists", "Nalog sa ovom e-mail adresom već postoji.");

        var isDefaultAdmin = string.Equals(email, CoreDbSeeder.DefaultAdminEmail, StringComparison.OrdinalIgnoreCase);
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = request.FullName.Trim(),
            IsActive = true,
            MustChangePassword = false,
            IsLinkedToProfile = true,
            MaxTenantsAllowed = isDefaultAdmin ? 100 : 3,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
            throw DomainException.Validation("auth.register_failed", string.Join(" ", created.Errors.Select(e => e.Description)));

        var targetRole = isDefaultAdmin ? CoreDbSeeder.AdminRoleName : CoreDbSeeder.SelfServiceRoleName;
        await userManager.AddToRoleAsync(user, targetRole);
        await signInManager.SignInAsync(user, isPersistent: false);

        await audit.WriteAsync("core", "auth.register", "AppUser", user.Id.ToString(), $"Registrovan novi korisnik '{user.Email}' ({targetRole}).", ct: ct);

        return Ok(await BuildMeResponseAsync(user));
    }

    [HttpPost("logout")]
    [Authorize]
    [NoMcp("Odjava cookie sesije odnosi se isključivo na web pregledač.")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (currentUser.UserId.HasValue)
            await audit.WriteAsync("core", "auth.logout", "AppUser", currentUser.UserId.Value.ToString(), "Odjava korisnika.", ct: ct);

        await signInManager.SignOutAsync();
        return Ok(new { ok = true });
    }

    [HttpGet("me")]
    [Authorize]
    [NoMcp("Podaci o prijavljenoj web sesiji; autentifikovani AI klijenti koriste MCP alat ko_sam_ja.")]
    public async Task<IActionResult> Me()
    {
        if (currentUser.UserId is null)
            return Unauthorized();

        var user = await userManager.FindByIdAsync(currentUser.UserId.Value.ToString());
        if (user is null || !user.IsActive)
            return Unauthorized();

        return Ok(await BuildMeResponseAsync(user));
    }

    [HttpPost("change-password")]
    [Authorize]
    [NoMcp("Promjena lozinke zahtijeva interaktivnu potvrdu korisnika u web aplikaciji.")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is null)
            return Unauthorized();

        var user = await userManager.FindByIdAsync(currentUser.UserId.Value.ToString())
            ?? throw DomainException.NotFound("auth.user_not_found", "Korisnik nije pronađen.");

        var res = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!res.Succeeded)
            throw DomainException.Validation("auth.change_password_failed", string.Join(" ", res.Errors.Select(e => e.Description)));

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await userManager.UpdateAsync(user);
        }

        await signInManager.RefreshSignInAsync(user);
        await audit.WriteAsync("core", "auth.password_changed", "AppUser", user.Id.ToString(), "Korisnik je promijenio lozinku.", ct: ct);

        return Ok(await BuildMeResponseAsync(user));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [NoMcp("Zahtjev za reset lozinke šalje se putem javnog ekrana prijave i e-maila.")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var user = await userManager.FindByEmailAsync(email);
        if (user is not null && user.IsActive)
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var baseUrl = (configuration["PUBLIC_BASE_URL"] ?? "https://biztools.ba").TrimEnd('/');
            var resetLink = $"{baseUrl}/reset-lozinke?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(encodedToken)}";

            await emailSender.SendAsync(
                email,
                "BizTools OS — Reset lozinke",
                $"<p>Zatražili ste reset lozinke za BizTools OS nalog.</p><p><a href=\"{resetLink}\">Kliknite ovdje za postavljanje nove lozinke</a></p>",
                ct);
        }

        // Uvijek vraćamo isti generički odgovor da ne otkrivamo postojanje naloga
        return Ok(new { message = "Ako nalog sa unesenom e-mail adresom postoji, uputstvo za reset lozinke je poslano." });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [NoMcp("Postavljanje nove lozinke putem jednokratnog e-mail tokena dostupno je samo u web aplikaciji.")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            throw DomainException.Validation("auth.reset_failed", "Token za reset lozinke nije ispravan ili je istekao.");

        string decodedToken;
        try
        {
            decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
        }
        catch
        {
            throw DomainException.Validation("auth.reset_failed", "Token za reset lozinke nije ispravan ili je istekao.");
        }

        var res = await userManager.ResetPasswordAsync(user, decodedToken, request.NewPassword);
        if (!res.Succeeded)
            throw DomainException.Validation("auth.reset_failed", string.Join(" ", res.Errors.Select(e => e.Description)));

        user.MustChangePassword = false;
        await userManager.UpdateAsync(user);

        await audit.WriteAsync("core", "auth.password_reset", "AppUser", user.Id.ToString(), "Lozinka je resetovana putem e-mail tokena.", ct: ct);

        return Ok(new { ok = true });
    }

    private async Task<object> BuildMeResponseAsync(AppUser user)
    {
        var principal = await signInManager.CreateUserPrincipalAsync(user);
        var permissions = principal.FindAll(BizTools.Core.Domain.Security.CorePermissions.ClaimType)
            .Select(c => c.Value)
            .Distinct()
            .OrderBy(p => p)
            .ToList();
        var allowedTenants = principal.FindAll(BizTools.Core.Domain.Security.CorePermissions.AllowedTenantClaimType)
            .Select(c => c.Value)
            .Distinct()
            .ToList();

        return new
        {
            id = user.Id,
            email = user.Email,
            fullName = user.FullName,
            mustChangePassword = user.MustChangePassword,
            isLinkedToProfile = user.IsLinkedToProfile,
            maxTenantsAllowed = user.MaxTenantsAllowed,
            permissions,
            allowedTenantIds = allowedTenants
        };
    }
}
