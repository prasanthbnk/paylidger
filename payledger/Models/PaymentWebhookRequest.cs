namespace payledger.Models;

public class PaymentWebhookRequest
{
    public string EventId { get; set; } = string.Empty;

    public string EventType { get; set; } = string.Empty;

    public string GatewayPaymentId { get; set; } = string.Empty;

    public long AmountPaise { get; set; }
}