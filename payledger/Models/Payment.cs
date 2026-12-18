namespace payledger.Models;

public class Payment
{
	public Guid Id { get; set; }

	public Guid OrderId { get; set; }

	public long AmountPaise { get; set; }

	public string Status { get; set; } = "Pending";

	public string? GatewayPaymentId { get; set; }

    public bool RequiresReview { get; set; } = false;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}