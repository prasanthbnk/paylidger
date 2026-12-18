namespace payledger.Models;

public class Order
{
    public Guid Id { get; set; }

    public long AmountPaise { get; set; }

    public string Currency { get; set; } = "INR";

    public OrderStatus Status { get; set; } = OrderStatus.Created;
    
    public string IdempotencyKey { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}