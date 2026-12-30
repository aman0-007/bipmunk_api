using ScanAndGo.Application.DTOs;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public interface ITokenService
{
    TokenResult GenerateToken(User user);
}
