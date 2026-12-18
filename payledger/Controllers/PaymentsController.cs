using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using payledger.Data;
using payledger.Models;
using payledger.Services;

namespace payledger.Controllers;

[ApiController]
[Route("orders/{orderId:guid}/payments")]
public class PaymentsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IPaymentGateway _paymentGateway;

    public PaymentsController(
        AppDbContext db,
        IPaymentGateway paymentGateway)
    {
        _db = db;
        _paymentGateway = paymentGateway;
    }

    [HttpPost]
    public async Task<IActionResult> CreatePayment(Guid orderId)
    {
        var order = await _db.Orders
            .FirstOrDefaultAsync(order => order.Id == orderId);

        if (order is null)
        {
            return NotFound(new
            {
                Error = "Order not found."
            });
        }

        if (order.Status == OrderStatus.Paid)
        {
            return Conflict(new
            {
                Error = "This order has already been paid."
            });
        }

        var gatewayResult = await _paymentGateway.CreatePaymentAsync(
            order.Id,
            order.AmountPaise,
            order.Currency);

        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            AmountPaise = order.AmountPaise,
            Status = "Pending",
            GatewayPaymentId = gatewayResult.GatewayPaymentId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.Payments.Add(payment);

        await _db.SaveChangesAsync();

        return Created(
            $"/orders/{order.Id}/payments/{payment.Id}",
            new
            {
                PaymentId = payment.Id,
                OrderId = payment.OrderId,
                AmountPaise = payment.AmountPaise,
                PaymentStatus = payment.Status,
                GatewayPaymentId = payment.GatewayPaymentId,
                CheckoutUrl = gatewayResult.CheckoutUrl,
                GatewayStatus = gatewayResult.Status,
                CreatedAt = payment.CreatedAt
            });
    }

    [HttpGet("{paymentId:guid}")]
    public async Task<IActionResult> GetPayment(
        Guid orderId,
        Guid paymentId)
    {
        var payment = await _db.Payments
            .FirstOrDefaultAsync(payment =>
                payment.Id == paymentId &&
                payment.OrderId == orderId);

        if (payment is null)
        {
            return NotFound(new
            {
                Error = "Payment not found."
            });
        }

        return Ok(payment);
    }
}