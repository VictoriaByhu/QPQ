using System.Collections.Concurrent;

namespace Payments.Api;

public sealed record Payment(Guid Id, decimal Amount, string Currency, string? Description, string Status, DateTime CreatedAt);

/// <summary>Сховище платежів у пам'яті (заглушка для демонстрації авторизації).</summary>
public sealed class PaymentStore
{
    private readonly ConcurrentDictionary<Guid, Payment> _payments = new();

    public PaymentStore()
    {
        var seed = new Payment(Guid.Parse("00000000-0000-0000-0000-0000000000a1"), 25m, "USD", "Demo session boost", "Completed", DateTime.UtcNow);
        _payments[seed.Id] = seed;
    }

    public IReadOnlyList<Payment> List() => _payments.Values.OrderBy(p => p.CreatedAt).ToList();

    public Payment Process(decimal amount, string currency, string? description)
    {
        var payment = new Payment(Guid.NewGuid(), amount, currency.ToUpperInvariant(), description, "Completed", DateTime.UtcNow);
        _payments[payment.Id] = payment;
        return payment;
    }

    public Payment? Refund(Guid id)
    {
        if (!_payments.TryGetValue(id, out var payment)) return null;
        var refunded = payment with { Status = "Refunded" };
        _payments[id] = refunded;
        return refunded;
    }
}
