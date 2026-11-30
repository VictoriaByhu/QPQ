using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;
using Platform.Security.Authorization;

namespace Payments.Api.Controllers;

public sealed record PaymentDto(Guid Id, Guid UserId, decimal Amount, string Currency, string Status, string? Description, DateTime CreatedAt);

public sealed record ProcessPaymentRequest(
    [property: Required] Guid UserId,
    [property: Range(0.01, 100_000)] decimal Amount,
    [property: Required, StringLength(3, MinimumLength = 3)] string Currency,
    [property: MaxLength(200)] string? Description);

public sealed record RefundPaymentRequest([property: Required] Guid PaymentId, [property: MaxLength(200)] string? Reason);

/// <summary>
/// Demo payments service: stubs without a payment provider, kept in memory. Every endpoint is admin-only
/// (payments:* permissions); manager, user and guest get 403.
/// </summary>
[ApiController]
[Authorize]
[Route("payments")]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class PaymentsController(TimeProvider clock, ILogger<PaymentsController> logger) : ControllerBase
{
    private static readonly ConcurrentDictionary<Guid, PaymentDto> Store = new(new[]
    {
        new PaymentDto(Guid.Parse("0b8c6f6e-5f2d-4c55-9a51-6e3f2a1d0001"), DemoUsers.Ulya.Id, 150m, "UAH", "Completed",
            "Premium month", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc)),
        new PaymentDto(Guid.Parse("0b8c6f6e-5f2d-4c55-9a51-6e3f2a1d0002"), DemoUsers.Mark.Id, 300m, "UAH", "Completed",
            "Premium quarter", new DateTime(2026, 11, 5, 12, 30, 0, DateTimeKind.Utc))
    }.ToDictionary(p => p.Id));

    /// <summary>Lists payments (stub data).</summary>
    [HttpGet]
    [RequirePermission(Permissions.Payments.Read)]
    [ProducesResponseType<IReadOnlyList<PaymentDto>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<PaymentDto>> GetAll()
        => Store.Values.OrderByDescending(p => p.CreatedAt).ToList();

    /// <summary>"Processes" a payment: records it as completed, no provider is called.</summary>
    [HttpPost("process")]
    [RequirePermission(Permissions.Payments.Process)]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status201Created)]
    public ActionResult<PaymentDto> Process(ProcessPaymentRequest request)
    {
        var payment = new PaymentDto(Guid.NewGuid(), request.UserId, request.Amount, request.Currency.ToUpperInvariant(),
            "Completed", request.Description, clock.GetUtcNow().UtcDateTime);
        Store[payment.Id] = payment;
        logger.LogInformation("Payment {PaymentId} of {Amount} {Currency} processed by {Admin}",
            payment.Id, payment.Amount, payment.Currency, ForwardedUser.Find(HttpContext));
        return Created($"/payments/{payment.Id}", payment);
    }

    /// <summary>"Refunds" a completed payment.</summary>
    [HttpPost("refund")]
    [RequirePermission(Permissions.Payments.Refund)]
    [ProducesResponseType<PaymentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public ActionResult<PaymentDto> Refund(RefundPaymentRequest request)
    {
        if (!Store.TryGetValue(request.PaymentId, out var payment))
            return Problem(statusCode: 404, title: $"Payment {request.PaymentId} not found");
        if (payment.Status != "Completed")
            return Problem(statusCode: 409, title: $"Payment is {payment.Status}; only a completed payment can be refunded");

        var refunded = payment with { Status = "Refunded", Description = request.Reason ?? payment.Description };
        Store[payment.Id] = refunded;
        logger.LogInformation("Payment {PaymentId} refunded", payment.Id);
        return refunded;
    }
}
