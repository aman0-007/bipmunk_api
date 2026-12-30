using System.Security.Cryptography;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;

namespace ScanAndGo.Application.Services;

public sealed class UserService : IUserService
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISessionRevocationStore _sessionRevocationStore;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;

    public UserService(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        ISessionRevocationStore sessionRevocationStore,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _sessionRevocationStore = sessionRevocationStore;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
    }

    public async Task AnonymizeAccountAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        var anonymizedEmail = $"deleted_{userId:N}@anonymized.local";
        var unusableSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var unusableHash = await _passwordHasher.HashAsync(unusableSecret, cancellationToken);

        var newTokenVersion = await _userRepository.AnonymizeAsync(
            userId, anonymizedEmail, unusableHash, DateTimeOffset.UtcNow, cancellationToken);

        if (newTokenVersion is null)
        {
            throw new NotFoundException("User account was not found.");
        }

        await _sessionRevocationStore.SetTokenVersionAsync(userId, newTokenVersion.Value, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            userId,
            "user.anonymized",
            "User",
            userId.ToString(),
            new { Reason = "self_service_deletion", SessionsRevoked = true },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }
}
