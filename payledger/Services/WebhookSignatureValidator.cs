using System.Security.Cryptography;
using System.Text;
using payledger.Models;

namespace payledger.Services;

public class WebhookSignatureValidator
{
    public bool IsValid(
        PaymentWebhookRequest request,
        string providedSignature,
        string secret)
    {
        var payload =
            $"{request.EventId}|{request.EventType}|{request.GatewayPaymentId}|{request.AmountPaise}";

        using var hmac = new HMACSHA256(
            Encoding.UTF8.GetBytes(secret));

        var hash = hmac.ComputeHash(
            Encoding.UTF8.GetBytes(payload));

        var expectedSignature = Convert.ToHexString(hash)
            .ToLowerInvariant();

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedSignature),
            Encoding.UTF8.GetBytes(providedSignature));
    }
}