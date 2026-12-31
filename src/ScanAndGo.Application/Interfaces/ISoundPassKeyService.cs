using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

/// <summary>Makes the keys for passes that phones send by sound, with the Noctule package.</summary>
public interface ISoundPassKeyService
{
    /// <summary>The key of one order's pass, for the shopper's phone.</summary>
    SoundTicketDto CreateTicket(long passNumber);

    /// <summary>The keys that recognise every pass of the current days, for phones at the door.</summary>
    IReadOnlyList<SoundDoorKeyDto> GetDoorKeys();
}
