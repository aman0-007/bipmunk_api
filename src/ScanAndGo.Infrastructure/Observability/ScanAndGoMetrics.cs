using System.Diagnostics.Metrics;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Observability;

public sealed class ScanAndGoMetrics : IAppMetrics, IDisposable
{
    public const string MeterName = "ScanAndGo.API";

    private readonly Meter _meter;
    private readonly Counter<long> _ordersCreated;
    private readonly Counter<long> _paymentsSucceeded;
    private readonly Counter<long> _paymentsFailed;
    private readonly Counter<long> _exitsVerified;
    private readonly Counter<long> _authFailures;
    private readonly Counter<long> _stockConflicts;

    public ScanAndGoMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");
        _ordersCreated = _meter.CreateCounter<long>("scanandgo.orders.created");
        _paymentsSucceeded = _meter.CreateCounter<long>("scanandgo.payments.succeeded");
        _paymentsFailed = _meter.CreateCounter<long>("scanandgo.payments.failed");
        _exitsVerified = _meter.CreateCounter<long>("scanandgo.exits.verified");
        _authFailures = _meter.CreateCounter<long>("scanandgo.auth.failures");
        _stockConflicts = _meter.CreateCounter<long>("scanandgo.inventory.conflicts");
    }

    public void RecordOrderCreated() => _ordersCreated.Add(1);
    public void RecordPaymentSucceeded() => _paymentsSucceeded.Add(1);
    public void RecordPaymentFailed() => _paymentsFailed.Add(1);
    public void RecordExitVerified() => _exitsVerified.Add(1);
    public void RecordAuthFailure() => _authFailures.Add(1);
    public void RecordStockConflict() => _stockConflicts.Add(1);

    public void Dispose() => _meter.Dispose();
}
