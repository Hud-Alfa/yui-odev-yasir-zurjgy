using System.Threading.Channels;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Email;

// Kodları bellekteki kuyruktan e-postayla gönderir. Teslim garanti değil: kuyruk dolarsa, sunucu hata
// verirse veya süreç durursa kod kaybolur, kullanıcı yenisini ister.
internal sealed partial class CodeEmailSender(
    IOptions<SmtpOptions> options, TimeProvider time, ILogger<CodeEmailSender> logger) : BackgroundService
{
    private const int Capacity = 100;

    private readonly Channel<(string To, VerificationPurpose Purpose, string Code, DateTimeOffset ExpiresAt)> _queue =
        Channel.CreateBounded<(string, VerificationPurpose, string, DateTimeOffset)>(
            new BoundedChannelOptions(Capacity) { SingleReader = true });

    // Beklemez ve hata fırlatmaz; kodu saklayan commit'ten sonra çağırın.
    // to kullanıcının saklı adresi olmalı (istekten gelen değil); expiresAt saklı değerdir, süresi dolan kod gitmez.
    public void Enqueue(string to, VerificationPurpose purpose, string code, DateTimeOffset expiresAt)
    {
        if (!_queue.Writer.TryWrite((to, purpose, code, expiresAt)))
        {
            LogQueueFull(logger);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (to, purpose, code, expiresAt) in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (expiresAt <= time.GetUtcNow())
            {
                LogExpired(logger);
                continue;
            }

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
                await SendAsync(to, purpose, code, timeout.Token);
            }
            // Sunucu yanıtları adresi alıntılayabilir; mesaj loglanmaz.
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                LogNotSent(logger, e.GetType().Name);
            }
        }
    }

    private async Task SendAsync(string to, VerificationPurpose purpose, string code, CancellationToken ct)
    {
        var (reason, warning) = purpose == VerificationPurpose.PinSetup
            // Bu kodu yalnızca parolayı bilen isteyebilir.
            ? ("set your PIN", "do not share it. Someone else may know your PaySync password.")
            : ("verify your email address", "ignore this email.");
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(options.Value.From));
        message.To.Add(new MailboxAddress("", to));
        message.Subject = $"PaySync: {reason}";
        message.Body = new TextPart("plain")
        {
            Text = $"""
                Use this code to {reason}: {code}

                It is valid for 10 minutes. If you did not ask for it, {warning}
                """,
        };

        using var client = new SmtpClient();
        // shortcut: SMTP girişi yok, TLS yalnızca sunucu desteklerse; gerçek posta sunucusundan önce ikisini ekleyin.
        await client.ConnectAsync(options.Value.Host, options.Value.Port, SecureSocketOptions.StartTlsWhenAvailable, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(quit: true, ct);
    }

    [LoggerMessage(LogLevel.Warning, "The email queue is full, so a code was not sent.")]
    private static partial void LogQueueFull(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "A code expired before it could be emailed.")]
    private static partial void LogExpired(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "A code could not be emailed ({ExceptionType}).")]
    private static partial void LogNotSent(ILogger logger, string exceptionType);
}
