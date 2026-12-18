namespace payledger.Services;

public interface IPaymentGateway
{
    Task<GatewayPaymentResult> CreatePaymentAsync(
        Guid orderId,
        long amountPaise,
        string currency);
}

