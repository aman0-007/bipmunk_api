namespace ScanAndGo.Application.Interfaces;

public interface IPaymentSettings
{
    string WebhookSecret { get; }
    bool EnableDummySimulator { get; }
}
