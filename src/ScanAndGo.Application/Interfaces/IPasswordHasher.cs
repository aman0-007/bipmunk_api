namespace ScanAndGo.Application.Interfaces;

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string passwordHash);
    void VerifyDummy(string password);

    Task<string> HashAsync(string password, CancellationToken cancellationToken = default)
        => Task.FromResult(Hash(password));

    Task<bool> VerifyAsync(string password, string passwordHash, CancellationToken cancellationToken = default)
        => Task.FromResult(Verify(password, passwordHash));

    Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default)
    {
        VerifyDummy(password);
        return Task.CompletedTask;
    }
}
