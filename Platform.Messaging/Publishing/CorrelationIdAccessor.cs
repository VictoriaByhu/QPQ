using Microsoft.AspNetCore.Http;

namespace Platform.Messaging.Publishing;

/// <summary>Звідки подія бере CorrelationId: його несе X-Correlation-Id запиту, що спричинив зміну (Лаб. 05).</summary>
public interface ICorrelationIdAccessor
{
    string? Current { get; }
}

public sealed class HttpCorrelationIdAccessor(IHttpContextAccessor accessor) : ICorrelationIdAccessor
{
    private const string HeaderName = "X-Correlation-Id";      // CorrelationIdMiddleware у Platform.ServiceDefaults

    public string? Current =>
        accessor.HttpContext?.Request.Headers.TryGetValue(HeaderName, out var value) == true && !string.IsNullOrWhiteSpace(value)
            ? value.ToString()
            : null;
}
