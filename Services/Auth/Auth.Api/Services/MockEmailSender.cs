using System.Text;
using Auth.Api.Options;
using Microsoft.Extensions.Options;

namespace Auth.Api.Services;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>
/// Development stand-in for an SMTP sender: the email goes to the log and, as a .txt file, to the outbox directory
/// (<c>App_Data/mails</c>), where the verification or reset link can be copied from.
/// </summary>
public sealed class MockEmailSender(
    IOptions<EmailOptions> options,
    IWebHostEnvironment environment,
    ILogger<MockEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        logger.LogInformation("Mock email to {To}: {Subject}{NewLine}{Body}", to, subject, Environment.NewLine, body);

        if (!environment.IsDevelopment())
            return;

        var directory = Path.Combine(environment.ContentRootPath, options.Value.OutboxDirectory);
        Directory.CreateDirectory(directory);

        var safeTo = string.Concat(to.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));
        var file = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{safeTo}.txt");
        var content = new StringBuilder()
            .AppendLine($"To: {to}")
            .AppendLine($"Subject: {subject}")
            .AppendLine()
            .AppendLine(body)
            .ToString();

        await File.WriteAllTextAsync(file, content, ct);
        logger.LogInformation("Mock email saved to {File}", file);
    }
}
