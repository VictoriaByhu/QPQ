using System.Collections.Concurrent;

namespace Auth.Api.Services;

public sealed record EmailMessage(string To, string Kind, string Subject, string Body, string? UserId, string? Token, DateTime SentAt);

public interface IEmailService
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// Mock email service для розробки: лист не відправляється, а пишеться в лог і в пам'ять (останні 100 листів).
/// У Development вміст скриньки доступний на GET /auth/dev/outbox — так Postman бере токени підтвердження email і скидання пароля.
/// </summary>
public sealed class MockEmailService(ILogger<MockEmailService> logger) : IEmailService
{
    private readonly ConcurrentQueue<EmailMessage> _outbox = new();

    public IReadOnlyList<EmailMessage> Outbox => _outbox.ToArray();

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        _outbox.Enqueue(message);
        while (_outbox.Count > 100) _outbox.TryDequeue(out _);

        // Токен у лог не потрапляє: це одноразовий секрет, у логах лишається лише факт відправки.
        logger.LogInformation("Mock email {Kind} -> {To}: {Subject}", message.Kind, message.To, message.Subject);
        return Task.CompletedTask;
    }
}
