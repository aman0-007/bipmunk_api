using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Services;

public sealed class AuthService : IAuthService
{
    private const int MinPasswordLength = 8;
    private const int MaxPasswordUtf8Bytes = 72;
    private const int MaxEmailLength = 255;
    private const string GenericRegistrationMessage =
        "If the email is eligible, the account has been registered.";

    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        IAppMetrics metrics,
        ILogger<AuthService> logger)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<RegisterResponseDto> RegisterAsync(
        RegisterRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ValidationException("Registration request is required.");
        }

        var normalizedEmail = NormalizeAndValidateEmail(request.Email);
        ValidatePassword(request.Password, requireMinimumLength: true);

        var passwordHash = _passwordHasher.Hash(request.Password);

        var exists = await _userRepository.ExistsByEmailAsync(normalizedEmail, cancellationToken);
        if (exists)
        {
            _logger.LogInformation("Registration attempt for an already registered email.");
            return new RegisterResponseDto(GenericRegistrationMessage);
        }

        var newUser = new User
        {
            Email = normalizedEmail,
            PasswordHash = passwordHash,
            Role = Roles.Shopper
        };

        var createdId = await _userRepository.TryCreateAsync(newUser, cancellationToken);
        if (createdId is null)
        {
            _logger.LogInformation("Concurrent registration conflict resolved without disclosing account existence.");
            return new RegisterResponseDto(GenericRegistrationMessage);
        }

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            createdId.Value,
            "user.registered",
            "User",
            createdId.Value.ToString(),
            new { Role = Roles.Shopper },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation("New shopper account registered with UserId {UserId}.", createdId.Value);
        return new RegisterResponseDto(GenericRegistrationMessage);
    }

    public async Task<AuthResponseDto> LoginAsync(
        LoginRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ValidationException("Login request is required.");
        }

        var normalizedEmail = NormalizeAndValidateEmail(request.Email);
        ValidatePassword(request.Password, requireMinimumLength: false);

        var user = await _userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null)
        {
            _passwordHasher.VerifyDummy(request.Password);
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                "auth.login_failed",
                "User",
                null,
                new { Reason = "unknown_account" },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            _logger.LogWarning("Failed login attempt for unknown account.");
            throw new UnauthorizedException("Invalid email or password.");
        }

        if (!_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                user.Id,
                "auth.login_failed",
                "User",
                user.Id.ToString(),
                new { Reason = "invalid_password" },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            _logger.LogWarning("Failed login attempt for UserId {UserId}.", user.Id);
            throw new UnauthorizedException("Invalid email or password.");
        }

        var tokenResult = _tokenService.GenerateToken(user);
        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            user.Id,
            "auth.login_succeeded",
            "User",
            user.Id.ToString(),
            CorrelationId: _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation("UserId {UserId} authenticated successfully.", user.Id);
        return new AuthResponseDto(tokenResult.Token, "Bearer", tokenResult.ExpiresInSeconds);
    }

    private static string NormalizeAndValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ValidationException("Email is required.");
        }

        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length > MaxEmailLength)
        {
            throw new ValidationException($"Email must not exceed {MaxEmailLength} characters.");
        }

        try
        {
            var address = new MailAddress(normalized);
            if (!string.Equals(address.Address, normalized, StringComparison.OrdinalIgnoreCase))
            {
                throw new ValidationException("Email format is invalid.");
            }
        }
        catch (FormatException)
        {
            throw new ValidationException("Email format is invalid.");
        }

        return normalized;
    }

    private static void ValidatePassword(string? password, bool requireMinimumLength)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ValidationException("Password is required.");
        }

        if (requireMinimumLength && password.Length < MinPasswordLength)
        {
            throw new ValidationException($"Password must be at least {MinPasswordLength} characters long.");
        }

        if (Encoding.UTF8.GetByteCount(password) > MaxPasswordUtf8Bytes)
        {
            throw new ValidationException($"Password must not exceed {MaxPasswordUtf8Bytes} UTF-8 bytes.");
        }
    }
}
