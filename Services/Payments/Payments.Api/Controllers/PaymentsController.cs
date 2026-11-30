using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Payments.Api.Authorization;

namespace Payments.Api.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController : ControllerBase
{
    private static readonly ConcurrentDictionary<Guid, SwapPaymentRecord> Payments = new(
        new[]
        {
            KeyValuePair.Create(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                new SwapPaymentRecord(
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    "SWAP-1001",
                    "EscrowDeposit",
                    250.00m,
                    "Held"))
        });

    [HttpGet]
    [RequirePermission("payments:read")]
    public IActionResult GetAll() => Ok(Payments.Values);

    [HttpGet("{id:guid}")]
    [RequirePermission("payments:read")]
    public IActionResult GetById(Guid id) =>
        Payments.TryGetValue(id, out var payment) ? Ok(payment) : NotFound();

    [HttpPost]
    [RequirePermission("payments:write")]
    public IActionResult Create([FromBody] CreateSwapPaymentRequest request)
    {
        var payment = new SwapPaymentRecord(
            Guid.NewGuid(),
            request.SwapId,
            request.PaymentType,
            request.Amount,
            request.PaymentType == "EscrowDeposit" ? "Held" : "Completed");

        Payments[payment.Id] = payment;
        return CreatedAtAction(nameof(GetById), new { id = payment.Id }, payment);
    }

    [HttpPost("{id:guid}/refund")]
    [RequirePermission("payments:refund")]
    public IActionResult Refund(Guid id)
    {
        if (!Payments.TryGetValue(id, out var payment))
            return NotFound();

        var refunded = payment with { Status = "Refunded" };
        Payments[id] = refunded;
        return Ok(refunded);
    }
}

public record SwapPaymentRecord(Guid Id, string SwapId, string PaymentType, decimal Amount, string Status);
public record CreateSwapPaymentRequest(string SwapId, string PaymentType, decimal Amount);