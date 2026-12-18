using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using payledger.Data;
using payledger.Models;
using payledger.Services;

namespace payledger.Controllers;

[ApiController]
[Route("webhooks")]
public class WebhooksController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly WebhookSignatureValidator _signatureValidator;
    private readonly IConfiguration _configuration;

    public WebhooksController(
        AppDbContext db,
        WebhookSignatureValidator signatureValidator,
        IConfiguration configuration)
    {
        _db = db;
        _signatureValidator = signatureValidator;
        _configuration = configuration;
    }

    [HttpPost("payments")]
    public async Task<IActionResult> ReceivePaymentWebhook(
        [FromHeader(Name = "X-Webhook-Signature")]
        string? signature,
        [FromBody] PaymentWebhookRequest request)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return Unauthorized(new
            {
                Error = "X-Webhook-Signature header is required."
            });
        }

        var secret = _configuration["Webhook:Secret"];

        if (string.IsNullOrWhiteSpace(secret))
        {
            return StatusCode(500, new
            {
                Error = "Webhook secret is not configured."
            });
        }

        if (!_signatureValidator.IsValid(
                request,
                signature,
                secret))
        {
            return Unauthorized(new
            {
                Error = "Invalid webhook signature."
            });
        }

        if (string.IsNullOrWhiteSpace(request.EventId))
        {
            return BadRequest(new
            {
                Error = "EventId is required."
            });
        }

        if (string.IsNullOrWhiteSpace(request.EventType))
        {
            return BadRequest(new
            {
                Error = "EventType is required."
            });
        }

        if (string.IsNullOrWhiteSpace(request.GatewayPaymentId))
        {
            return BadRequest(new
            {
                Error = "GatewayPaymentId is required."
            });
        }

        var alreadyProcessed = await _db.WebhookEvents
            .FirstOrDefaultAsync(webhookEvent =>
                webhookEvent.EventId == request.EventId);

        if (alreadyProcessed is not null)
        {
            return Ok(new
            {
                Message = "Webhook event was already processed.",
                request.EventId
            });
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var payment = await _db.Payments
            .FromSqlInterpolated(
                $"""SELECT * FROM "Payments" WHERE "GatewayPaymentId" = {request.GatewayPaymentId} FOR UPDATE""")
            .FirstOrDefaultAsync();

        if (payment is null)
        {
            return NotFound(new
            {
                Error = "Payment not found."
            });
        }

        var processedWhileWaiting = await _db.WebhookEvents
    .AnyAsync(webhookEvent => webhookEvent.EventId == request.EventId);

        if (processedWhileWaiting)
        {
            return Ok(new
            {
                Message = "Webhook event was already processed.",
                request.EventId
            });
        }


        if (payment.AmountPaise != request.AmountPaise)
        {
            return BadRequest(new
            {
                Error = "Webhook amount does not match payment amount."
            });
        }

        if (payment.Status == "Captured" &&
    request.EventType.Equals(
        "payment.failed",
        StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new
            {
                Error = "A captured payment cannot be changed to failed."
            });
        }

        if (!request.EventType.Equals(
                "payment.captured",
                StringComparison.OrdinalIgnoreCase) &&
            !request.EventType.Equals(
                "payment.failed",
                StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                Error = "Unsupported event type."
            });
        }

        var webhookEvent = new WebhookEvent
        {
            Id = Guid.NewGuid(),
            EventId = request.EventId,
            EventType = request.EventType,
            GatewayPaymentId = request.GatewayPaymentId,
            ReceivedAt = DateTimeOffset.UtcNow
        };

        _db.WebhookEvents.Add(webhookEvent);

        if (request.EventType.Equals(
        "payment.captured",
        StringComparison.OrdinalIgnoreCase))
        {
            // Lock the order while deciding whether this is an extra capture.
            var order = await _db.Orders
                .FromSqlInterpolated(
                    $"""SELECT * FROM "Orders" WHERE "Id" = {payment.OrderId} FOR UPDATE""")
                .FirstAsync();

            bool wasAlreadyCaptured = payment.Status == "Captured";

            if (order.Status == OrderStatus.Paid && !wasAlreadyCaptured)
            {
                payment.RequiresReview = true;
            }

            payment.Status = "Captured";
            order.Status = OrderStatus.Paid;
        }
        else
        {
            payment.Status = "Failed";
        }

        webhookEvent.ProcessedAt = DateTimeOffset.UtcNow;

        
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return Ok(new
        {
            Message = "Webhook processed successfully.",
            request.EventId,
            PaymentStatus = payment.Status
        });
    }
}