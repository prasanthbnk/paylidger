namespace payledger.Services;

public class FakePaymentGateway : IPaymentGateway
{
    public Task<GatewayPaymentResult> CreatePaymentAsync(
        Guid orderId,
        long amountPaise,
        string currency)
    {
        var gatewayPaymentId = $"fake_pay_{Guid.NewGuid():N}";

        var result = new GatewayPaymentResult
        {
            GatewayPaymentId = gatewayPaymentId,
            CheckoutUrl = $"https://fake-gateway.local/checkout/{gatewayPaymentId}",
            Status = "Created"
        };

        return Task.FromResult(result);
    }
}