using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using payledger.Data;
using payledger.Models;

namespace payledger.Controllers;

[ApiController]
[Route("orders")]
public class OrdersController : ControllerBase
{
    private readonly AppDbContext _db;

    public OrdersController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPost]
    public async Task<IActionResult> CreateOrder(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] CreateOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return BadRequest(new
            {
                Error = "Idempotency-Key header is required."
            });
        }

        if (request.AmountPaise <= 0)
        {
            return BadRequest(new
            {
                Error = "AmountPaise must be greater than zero."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Currency))
        {
            return BadRequest(new
            {
                Error = "Currency is required."
            });
        }

        var currency = request.Currency.ToUpperInvariant();

        var existingOrder = await _db.Orders
            .FirstOrDefaultAsync(order =>
                order.IdempotencyKey == idempotencyKey);

        if (existingOrder is not null)
        {
            return CompareOrder(existingOrder, request.AmountPaise, currency);
        }

        var order = new Order
        {
            Id = Guid.NewGuid(),
            AmountPaise = request.AmountPaise,
            Currency = currency,
            Status = OrderStatus.Created,
            IdempotencyKey = idempotencyKey,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.Orders.Add(order);

        try
        {
            await _db.SaveChangesAsync();

            return Created($"/orders/{order.Id}", order);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException pgException &&
            pgException.SqlState == PostgresErrorCodes.UniqueViolation &&
            pgException.ConstraintName == "IX_Orders_IdempotencyKey")
        {
            var existingOrderAfterConflict = await _db.Orders
                .AsNoTracking()
                .FirstOrDefaultAsync(existing =>
                    existing.IdempotencyKey == idempotencyKey);

            if (existingOrderAfterConflict is null)
            {
                throw;
            }

            return CompareOrder(
                existingOrderAfterConflict,
                request.AmountPaise,
                currency);
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetOrder(Guid id)
    {
        var order = await _db.Orders
            .FirstOrDefaultAsync(order => order.Id == id);

        if (order is null)
        {
            return NotFound(new
            {
                Error = "Order not found."
            });
        }

        return Ok(order);
    }

    private IActionResult CompareOrder(
        Order existingOrder,
        long amountPaise,
        string currency)
    {
        if (existingOrder.AmountPaise != amountPaise ||
            !existingOrder.Currency.Equals(
                currency,
                StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new
            {
                Error =
                    "This Idempotency-Key was already used with different order details."
            });
        }

        return Ok(existingOrder);
    }
}