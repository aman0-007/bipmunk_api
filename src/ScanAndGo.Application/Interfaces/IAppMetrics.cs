namespace ScanAndGo.Application.Interfaces;

public interface IAppMetrics
{
    void RecordOrderCreated();
    void RecordPaymentSucceeded();
    void RecordPaymentFailed();
    void RecordExitVerified();
    void RecordAuthFailure();
    void RecordStockConflict();
}
