using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed class ProductDto
{
    public Guid Id { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
}

public sealed class CreateProductRequest
{
    [Required]
    [MaxLength(255)]
    public string Barcode { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string Name { get; set; } = string.Empty;

    [Range(0.0, 9999999999.99, ErrorMessage = "Price must be non-negative.")]
    public decimal Price { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Stock quantity must be non-negative.")]
    public int StockQuantity { get; set; }
}

public sealed class UpdateStockRequest
{
    [Range(-100000, 100000, ErrorMessage = "Stock adjustment delta must be between -100,000 and 100,000.")]
    public int Delta { get; set; }
}