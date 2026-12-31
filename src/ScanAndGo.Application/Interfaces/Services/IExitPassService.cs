using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IExitPassService
{
    Task<ExitPassDto> IssueExitPassAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
    IReadOnlyList<SoundDoorKeyDto> GetSoundDoorKeys();
    Task<ExitVerificationResult> VerifyAndConsumeSoundPassAsync(VerifySoundExitRequest? request, Guid staffUserId, CancellationToken cancellationToken = default);
    Task<ExitVerificationResult> VerifyAndConsumeExitPassAsync(VerifyExitRequest? request, Guid staffUserId, CancellationToken cancellationToken = default);
}
