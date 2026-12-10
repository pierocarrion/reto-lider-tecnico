using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using NotificationService.Application;

namespace NotificationService.Infrastructure.Email;

public sealed class SmtpOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public bool UseStartTls { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "no-reply@eventplatform.local";
    public string To { get; set; } = "operaciones@eventplatform.local";
    public int TimeoutMs { get; set; } = 10000;
}

/// <summary>
/// Envío por SMTP con MailKit. En local apunta a Mailpit (bandeja en http://localhost:8025);
/// en AWS se reemplaza por Amazon SES vía SMTP sin tocar la capa de aplicación.
/// </summary>
internal sealed class SmtpEmailSender(SmtpOptions options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(options.From));
        mime.To.Add(MailboxAddress.Parse(options.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody, TextBody = message.TextBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = options.TimeoutMs };
        await client.ConnectAsync(options.Host, options.Port,
            options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);

        if (!string.IsNullOrEmpty(options.Username))
            await client.AuthenticateAsync(options.Username, options.Password, ct);

        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}
