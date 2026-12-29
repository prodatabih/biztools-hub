using BizTools.Core.Contracts.Platform;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace BizTools.Core.Infrastructure.Email;

/// <summary>
/// Centralni SMTP servis platforme (MailKit). Ako Smtp:Host nije konfigurisan u razvoju, bilježi u log bez pada.
/// </summary>
public sealed class SmtpEmailSenderService(
    IConfiguration configuration,
    ILogger<SmtpEmailSenderService> logger) : IEmailSender
{
    public async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
    {
        var host = configuration["Smtp:Host"]?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            logger.LogInformation("SMTP nije konfigurisan — preskačem slanje e-maila za {ToEmail} ({Subject}).", toEmail, subject);
            return;
        }

        var port = int.TryParse(configuration["Smtp:Port"], out var p) ? p : 587;
        var useSsl = bool.TryParse(configuration["Smtp:UseSsl"], out var ssl) && ssl;
        var username = configuration["Smtp:Username"];
        var password = configuration["Smtp:Password"];
        var fromEmail = configuration["Smtp:FromEmail"] ?? "noreply@biztools.ba";
        var fromName = configuration["Smtp:FromName"] ?? "BizTools OS";

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, fromEmail));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        var socketOption = useSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
        await client.ConnectAsync(host, port, socketOption, ct);

        if (!string.IsNullOrWhiteSpace(username))
            await client.AuthenticateAsync(username, password ?? string.Empty, ct);

        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}
