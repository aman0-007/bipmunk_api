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
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;

    public UserService(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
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
        var unusableHash = _passwordHasher.Hash(unusableSecret);

        var updated = await _userRepository.AnonymizeAsync(
            userId, anonymizedEmail, unusableHash, cancellationToken);

        if (!updated)
        {
            throw new NotFoundException("User account was not found.");
        }

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            userId,
            "user.anonymized",
            "User",
            userId.ToString(),
            new { Reason = "self_service_deletion" },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }
}
