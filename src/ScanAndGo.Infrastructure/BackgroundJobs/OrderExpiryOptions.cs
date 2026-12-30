using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.BackgroundJobs;

public sealed class OrderExpiryOptions
{
    public const string SectionName = "OrderExpiry";

    public bool Enabled { get; set; } = true;

    [Range(1, 1440)]
    public int ExpiryMinutes { get; set; } = 15;

    [Range(10, 3600)]
    public int SweepIntervalSeconds { get; set; } = 60;

    [Range(1, 500)]
    public int BatchSize { get; set; } = 50;
}
