using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Security;

/// <summary>
/// Derives a new key for each UTC day from the exit pass secret, so none has to be stored. The ticket keys follow
/// https://github.com/aman0-007/noctule/blob/main/docs/KEYS.md.
/// </summary>
public sealed class NoctuleSoundPassKeyService : ISoundPassKeyService
{
    private const int DomainId = 1; // One for all days, because a door listens to one domain at a time.
    private const long SecondsPerDay = 86_400;
    private const long ClockSkewSeconds = 300;

    private readonly byte[] _secretBytes;
    private readonly TimeProvider _timeProvider;

    public NoctuleSoundPassKeyService(IOptions<ExitPassOptions> options, TimeProvider? timeProvider = null)
    {
        _secretBytes = Encoding.UTF8.GetBytes(options.Value.Secret ?? string.Empty);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public SoundTicketDto CreateTicket(long passNumber)
    {
        var door = CreateDoorKey(Today());
        var secret = DeriveTicketSecret(Convert.FromBase64String(door.Secret), DomainId, passNumber);
        return new SoundTicketDto("ticket", DomainId, passNumber, Convert.ToBase64String(secret), door.ValidUntil);
    }

    // Yesterday's passes may still be in the store, and tomorrow's key keeps a door working past midnight.
    public IReadOnlyList<SoundDoorKeyDto> GetDoorKeys()
    {
        var today = Today();
        return [CreateDoorKey(today - 1), CreateDoorKey(today), CreateDoorKey(today + 1)];
    }

    public static byte[] DeriveTicketSecret(byte[] doorSecret, int domainId, long passNumber)
    {
        var purpose = "sonic/v1/ticket"u8;
        var info = new byte[purpose.Length + 8];
        purpose.CopyTo(info);
        // The number takes the low 6 bytes; the domain then overwrites the 2 above them, which are zero.
        BinaryPrimitives.WriteInt64BigEndian(info.AsSpan(purpose.Length), passNumber);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(purpose.Length), (ushort)domainId);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, doorSecret, 32, salt: new byte[32], info: info);
    }

    private long Today() => _timeProvider.GetUtcNow().ToUnixTimeSeconds() / SecondsPerDay;

    private SoundDoorKeyDto CreateDoorKey(long day)
    {
        if (_secretBytes.Length < 32)
        {
            throw new InvalidOperationException("ExitPass:Secret must be at least 32 UTF-8 bytes.");
        }

        var secret = HMACSHA256.HashData(_secretBytes, Encoding.UTF8.GetBytes($"sound-pass/{day}"));
        return new SoundDoorKeyDto(
            DomainId,
            Convert.ToBase64String(secret),
            day * SecondsPerDay - ClockSkewSeconds,
            (day + 2) * SecondsPerDay);
    }
}
