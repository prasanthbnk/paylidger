namespace payledger.Models;

public class CreateOrderRequest
{
	public long AmountPaise { get; set; }
	public string Currency { get; set; } = "INR";
}