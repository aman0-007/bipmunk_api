namespace ScanAndGo.Application.DTOs;

public sealed class OrderItemResponseDto
{
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class OrderResponseDto
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid StoreId { get; set; }
    public decimal SubtotalAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? PaymentReference { get; set; }
    public string? PaymentProvider { get; set; }
    public string? ProviderPaymentId { get; set; }
    public string? RefundReference { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? RefundedAt { get; set; }
    public DateTimeOffset? ExitedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<OrderItemResponseDto> Items { get; set; } = [];
}

public sealed record CheckoutResult(OrderResponseDto Order, bool Created);