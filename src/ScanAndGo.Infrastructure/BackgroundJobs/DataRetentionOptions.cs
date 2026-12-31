using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.BackgroundJobs;

public sealed class DataRetentionOptions
{
    public const string SectionName = "DataRetention";

    public bool Enabled { get; set; } = true;

    [Range(1, 1440)]
    public int SweepIntervalMinutes { get; set; } = 60;

    /// <summary>Days to keep refresh and password reset tokens after they expire.</summary>
    [Range(1, 365)]
    public int ExpiredTokenDays { get; set; } = 7;

    /// <summary>Days to keep processed webhook event IDs; must exceed the payment provider's retry window.</summary>
    [Range(30, 3650)]
    public int WebhookEventDays { get; set; } = 90;

    [Range(1, 10000)]
    public int BatchSize { get; set; } = 1000;
}
