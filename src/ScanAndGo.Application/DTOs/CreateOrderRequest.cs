using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed class CreateOrderRequest
{
    public const int MaxItemsPerOrder = 100;

    public Guid? StoreId { get; set; }

    [Required]
    [MinLength(1)]
    [MaxLength(MaxItemsPerOrder)]
    public List<OrderItemRequest> Items { get; set; } = [];
}

public sealed class OrderItemRequest
{
    [Required]
    public Guid ProductId { get; set; }

    [Range(1, 10000, ErrorMessage = "Quantity must be between 1 and 10,000.")]
    public int Quantity { get; set; }
}