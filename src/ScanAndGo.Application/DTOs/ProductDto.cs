using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed class ProductDto
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed record ProductFilter(
    int Page = 1,
    int PageSize = 20,
    string? Search = null,
    string? Category = null,
    Guid? StoreId = null,
    bool IncludeInactive = false);

public sealed class CreateProductRequest
{
    [Required]
    [MaxLength(255)]
    public string Barcode { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Category { get; set; } = "General";

    public Guid? StoreId { get; set; }

    [Range(0.0, 9999999999.99, ErrorMessage = "Price must be non-negative.")]
    public decimal Price { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Stock quantity must be non-negative.")]
    public int StockQuantity { get; set; }
}

public sealed class UpdateProductRequest
{
    [Required]
    [MaxLength(255)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Category { get; set; } = "General";

    [Range(0.0, 9999999999.99, ErrorMessage = "Price must be non-negative.")]
    public decimal Price { get; set; }

    public bool IsActive { get; set; } = true;
}

public sealed class UpdateStockRequest
{
    [Range(-100000, 100000, ErrorMessage = "Stock adjustment delta must be between -100,000 and 100,000.")]
    public int Delta { get; set; }
}