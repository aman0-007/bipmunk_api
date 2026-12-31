using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Application.Security;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Services;

public sealed class AuthService : IAuthService
{
    private const int MinPasswordLength = 8;
    private const int MaxPasswordUtf8Bytes = 72;
    private const int MaxEmailLength = 255;
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);
    private static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromMinutes(30);

    private const string GenericRegistrationMessage =
        "If the email is eligible, the account has been registered.";
    // Shared by every login failure, including lockout, so responses never reveal whether an email is registered.
    private const string LoginFailedMessage =
        "Invalid email or password. Accounts are temporarily locked after too many failed attempts.";
    private const string GenericForgotPasswordMessage =
        "If an account exists for that email, password reset instructions have been sent.";

    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IPasswordResetTokenRepository _passwordResetTokenRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly IEmailSender _emailSender;
    private readonly ISessionRevocationStore _sessionRevocationStore;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IPasswordResetTokenRepository passwordResetTokenRepository,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        IEmailSender emailSender,
        ISessionRevocationStore sessionRevocationStore,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        IAppMetrics metrics,
        ILogger<AuthService> logger)
    {
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _passwordResetTokenRepository = passwordResetTokenRepository;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _emailSender = emailSender;
        _sessionRevocationStore = sessionRevocationStore;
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

        var passwordHash = await _passwordHasher.HashAsync(request.Password, cancellationToken);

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
        var now = DateTimeOffset.UtcNow;

        var user = await _userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null)
        {
            await _passwordHasher.VerifyDummyAsync(request.Password, cancellationToken);
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                "auth.login_failed",
                "User",
                null,
                new { Reason = "unknown_account" },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new UnauthorizedException(LoginFailedMessage);
        }

        if (user.LockoutUntil is not null && user.LockoutUntil > now)
        {
            await _passwordHasher.VerifyDummyAsync(request.Password, cancellationToken);
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                user.Id,
                "auth.login_locked",
                "User",
                user.Id.ToString(),
                new { LockoutUntil = user.LockoutUntil },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new UnauthorizedException(LoginFailedMessage);
        }

        if (!await _passwordHasher.VerifyAsync(request.Password, user.PasswordHash, cancellationToken))
        {
            await _userRepository.RecordFailedLoginAsync(user.Id, MaxFailedAttempts, LockoutDuration, now, cancellationToken);
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                user.Id,
                "auth.login_failed",
                "User",
                user.Id.ToString(),
                new { Reason = "invalid_password" },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new UnauthorizedException(LoginFailedMessage);
        }

        if (user.FailedLoginAttempts > 0 || user.LockoutUntil is not null)
        {
            await _userRepository.ResetFailedLoginsAsync(user.Id, cancellationToken);
        }

        await _sessionRevocationStore.SetTokenVersionAsync(user.Id, user.TokenVersion, cancellationToken);

        var rawRefreshToken = OpaqueTokenHelper.GenerateToken();
        var refreshExpiresAt = now.Add(RefreshTokenLifetime);
        var refreshTokenStored = await _refreshTokenRepository.TryCreateAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = OpaqueTokenHelper.ComputeSha256Hex(rawRefreshToken),
            FamilyId = Guid.NewGuid(),
            ExpiresAt = refreshExpiresAt
        }, user.TokenVersion, cancellationToken);

        if (!refreshTokenStored)
        {
            // The password changed or sessions were revoked while this login was in progress.
            throw new UnauthorizedException(LoginFailedMessage);
        }

        var tokenResult = _tokenService.GenerateToken(user);
        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            user.Id,
            "auth.login_succeeded",
            "User",
            user.Id.ToString(),
            CorrelationId: _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        return new AuthResponseDto(
            tokenResult.Token,
            "Bearer",
            tokenResult.ExpiresInSeconds,
            rawRefreshToken,
            refreshExpiresAt);
    }

    public async Task<AuthResponseDto> RefreshAsync(
        RefreshTokenRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw new ValidationException("Refresh token is required.");
        }

        var trimmedToken = request.RefreshToken.Trim();
        if (trimmedToken.Length > 256)
        {
            throw new ValidationException("Refresh token must not exceed 256 characters.");
        }

        var now = DateTimeOffset.UtcNow;
        var currentHash = OpaqueTokenHelper.ComputeSha256Hex(trimmedToken);
        var newRawRefreshToken = OpaqueTokenHelper.GenerateToken();
        var newHash = OpaqueTokenHelper.ComputeSha256Hex(newRawRefreshToken);
        var newExpiresAt = now.Add(RefreshTokenLifetime);

        var rotation = await _refreshTokenRepository.RotateAsync(
            currentHash, newHash, newExpiresAt, now, cancellationToken);

        if (!rotation.Found)
        {
            throw new UnauthorizedException("Invalid refresh token.");
        }

        if (rotation.ReuseDetected)
        {
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                rotation.UserId,
                "auth.refresh_reuse_detected",
                "User",
                rotation.UserId.ToString(),
                new { rotation.FamilyId },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new UnauthorizedException("Refresh token reuse detected. Please log in again.");
        }

        if (rotation.Expired)
        {
            throw new UnauthorizedException("Refresh token has expired.");
        }

        var user = await _userRepository.GetByIdAsync(rotation.UserId, cancellationToken);
        if (user is null)
        {
            throw new UnauthorizedException("Invalid refresh token.");
        }

        // Use the version read under lock during rotation, so a revocation committed since then also covers this token.
        user.TokenVersion = rotation.TokenVersion;
        await _sessionRevocationStore.SetTokenVersionAsync(user.Id, user.TokenVersion, cancellationToken);
        var tokenResult = _tokenService.GenerateToken(user);

        return new AuthResponseDto(
            tokenResult.Token,
            "Bearer",
            tokenResult.ExpiresInSeconds,
            newRawRefreshToken,
            newExpiresAt);
    }

    public async Task LogoutAsync(LogoutRequest? request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw new ValidationException("Refresh token is required.");
        }

        var trimmedToken = request.RefreshToken.Trim();
        if (trimmedToken.Length > 256)
        {
            throw new ValidationException("Refresh token must not exceed 256 characters.");
        }

        var tokenHash = OpaqueTokenHelper.ComputeSha256Hex(trimmedToken);
        await _refreshTokenRepository.RevokeByHashAsync(tokenHash, DateTimeOffset.UtcNow, cancellationToken);
    }

    public async Task LogoutAllAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        var newVersion = await _userRepository.RevokeAllSessionsAsync(userId, DateTimeOffset.UtcNow, cancellationToken);
        await _sessionRevocationStore.SetTokenVersionAsync(userId, newVersion, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            userId,
            "auth.logout_all",
            "User",
            userId.ToString(),
            new { NewTokenVersion = newVersion },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }

    public async Task<ForgotPasswordResponseDto> ForgotPasswordAsync(
        ForgotPasswordRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ValidationException("Email is required.");
        }

        var normalizedEmail = NormalizeAndValidateEmail(request.Email);
        var user = await _userRepository.GetByEmailAsync(normalizedEmail, cancellationToken);
        if (user is not null && !user.Email.EndsWith("@anonymized.local", StringComparison.OrdinalIgnoreCase))
        {
            var rawToken = OpaqueTokenHelper.GenerateToken();
            var expiresAt = DateTimeOffset.UtcNow.Add(PasswordResetLifetime);
            await _passwordResetTokenRepository.CreateAsync(
                user.Id,
                OpaqueTokenHelper.ComputeSha256Hex(rawToken),
                expiresAt,
                cancellationToken);

            try
            {
                await _emailSender.SendPasswordResetAsync(user.Email, rawToken, expiresAt, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to dispatch password reset email for UserId {UserId}.", user.Id);
            }

            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                user.Id,
                "auth.password_reset_requested",
                "User",
                user.Id.ToString(),
                CorrelationId: _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
        }

        return new ForgotPasswordResponseDto(GenericForgotPasswordMessage);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest? request, CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Token))
        {
            throw new ValidationException("Reset token is required.");
        }

        var trimmedToken = request.Token.Trim();
        if (trimmedToken.Length > 256)
        {
            throw new ValidationException("Reset token must not exceed 256 characters.");
        }

        ValidatePassword(request.NewPassword, requireMinimumLength: true);

        var newHash = await _passwordHasher.HashAsync(request.NewPassword, cancellationToken);
        var tokenHash = OpaqueTokenHelper.ComputeSha256Hex(trimmedToken);
        var result = await _passwordResetTokenRepository.ConsumeAndResetPasswordAsync(
            tokenHash, newHash, DateTimeOffset.UtcNow, cancellationToken);

        if (!result.Succeeded)
        {
            throw new UnauthorizedException("Invalid or expired password reset token.");
        }

        await _sessionRevocationStore.SetTokenVersionAsync(result.UserId, result.NewTokenVersion, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            result.UserId,
            "auth.password_reset_completed",
            "User",
            result.UserId.ToString(),
            new { SessionsRevoked = true },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }

    public async Task ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (request is null)
        {
            throw new ValidationException("Password change request is required.");
        }

        ValidatePassword(request.CurrentPassword, requireMinimumLength: false);
        ValidatePassword(request.NewPassword, requireMinimumLength: true);

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            throw new ValidationException("New password must differ from the current password.");
        }

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            throw new NotFoundException("User account was not found.");
        }

        var now = DateTimeOffset.UtcNow;
        if (user.LockoutUntil is not null && user.LockoutUntil > now)
        {
            _metrics.RecordAuthFailure();
            throw new LockedException("Account is temporarily locked due to too many failed attempts.");
        }

        if (!await _passwordHasher.VerifyAsync(request.CurrentPassword, user.PasswordHash, cancellationToken))
        {
            await _userRepository.RecordFailedLoginAsync(user.Id, MaxFailedAttempts, LockoutDuration, now, cancellationToken);
            _metrics.RecordAuthFailure();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                userId,
                "auth.password_change_failed",
                "User",
                userId.ToString(),
                new { Reason = "invalid_current_password" },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new UnauthorizedException("Current password is incorrect.");
        }

        var newHash = await _passwordHasher.HashAsync(request.NewPassword, cancellationToken);
        var newVersion = await _userRepository.UpdatePasswordAndRevokeSessionsAsync(
            userId, newHash, now, cancellationToken);

        await _sessionRevocationStore.SetTokenVersionAsync(userId, newVersion, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            userId,
            "auth.password_changed",
            "User",
            userId.ToString(),
            new { SessionsRevoked = true },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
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
