using Microsoft.AspNetCore.Authorization;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Platform.Security;

namespace Payments.Api.Controllers;

/// <summary>
/// Заглушка платежів: дані зберігаються в пам'яті, реальної платіжної системи немає.
/// Усі endpoints потребують permission із каталогу <c>payments:*</c>, який у матриці ролей має ЛИШЕ admin —
/// платежі свідомо закриті для manager, user і guest.
/// </summary>
[ApiController]
[Route("api/payments")]
[Produces("application/json")]
public sealed class PaymentsController(PaymentStore store) : ControllerBase
{
    /// <summary>Список платежів.</summary>
    [HttpGet]
    [RequirePermission(Permissions.Payments.Read)]
    [Authorize(Policy = Permissions.Payments.Read)]
    public ActionResult<IReadOnlyList<Payment>> List() => Ok(store.List());

    /// <summary>Провести платіж (заглушка).</summary>
    [HttpPost("process")]
    [RequirePermission(Permissions.Payments.Process)]
    [Authorize(Policy = Permissions.Payments.Process)]
    public ActionResult<Payment> Process([FromBody] ProcessPaymentRequest request)
    {
        var payment = store.Process(request.Amount, request.Currency, request.Description);
        return CreatedAtAction(nameof(List), new { id = payment.Id }, payment);
    }

    /// <summary>Повернути платіж (заглушка).</summary>
    [HttpPost("refund")]
    [RequirePermission(Permissions.Payments.Refund)]
    [Authorize(Policy = Permissions.Payments.Refund)]
    public ActionResult<Payment> Refund([FromBody] RefundPaymentRequest request) =>
        store.Refund(request.PaymentId) is { } payment ? Ok(payment) : NotFound();
}

public sealed record ProcessPaymentRequest(
    [Range(0.01, 1_000_000)] decimal Amount,
    [Required, StringLength(3, MinimumLength = 3)] string Currency,
    string? Description);

public sealed record RefundPaymentRequest(Guid PaymentId);
