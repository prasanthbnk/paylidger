namespace payledger.Models;

public enum OrderStatus
{
    Created = 1,
    PaymentPending = 2,
    Paid = 3,
    Failed = 4,
    Refunded = 5
}