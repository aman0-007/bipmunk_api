namespace ScanAndGo.Application.Interfaces;

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string passwordHash);
    void VerifyDummy(string password);
}
