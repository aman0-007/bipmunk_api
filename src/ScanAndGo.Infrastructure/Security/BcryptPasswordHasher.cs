using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Security;

public sealed class BcryptPasswordHasher : IPasswordHasher, IDisposable
{
    private const int WorkFactor = 11;

    // Precomputed dummy hash used to equalize login response timing when a user does not exist.
    private static readonly Lazy<string> DummyHash = new(
        () => BCrypt.Net.BCrypt.HashPassword("ScanAndGo_Dummy_Timing_Mitigation_Key", WorkFactor),
        LazyThreadSafetyMode.ExecutionAndPublication);

    // Limit concurrent BCrypt CPU work to avoid starving the ASP.NET Core thread pool under load.
    private readonly SemaphoreSlim _concurrencyLimiter;

    public BcryptPasswordHasher()
    {
        var maxConcurrency = Math.Max(2, Environment.ProcessorCount);
        _concurrencyLimiter = new SemaphoreSlim(maxConcurrency, maxConcurrency);
    }

    public string Hash(string password)
    {
        _concurrencyLimiter.Wait();
        try
        {
            return BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);
        }
        finally
        {
            _concurrencyLimiter.Release();
        }
    }

    public bool Verify(string password, string passwordHash)
    {
        _concurrencyLimiter.Wait();
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, passwordHash);
        }
        finally
        {
            _concurrencyLimiter.Release();
        }
    }

    public void VerifyDummy(string password)
    {
        _ = Verify(password, DummyHash.Value);
    }

    public void Dispose()
    {
        _concurrencyLimiter.Dispose();
    }
}
