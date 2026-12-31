using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Tests;

public sealed class AdminServiceTests
{
    [Fact]
    public async Task SetUserRoleAsync_PromotesShopperRevokesSessionsAndProtectsAdmins()
    {
        var users = new AuthServiceTests.FakeUserRepository();
        var shopper = new User { Id = Guid.NewGuid(), Email = "s@example.com", Role = Roles.Shopper, TokenVersion = 1 };
        users.Users.Add(shopper);
        users.Users.Add(new User { Id = Guid.NewGuid(), Email = "a@example.com", Role = Roles.Admin });
        var sessions = new InMemorySessionRevocationStore();
        var audit = new NoOpAuditLogRepository();
        var sut = new AdminService(null!, users, sessions, audit, new FixedCorrelationIdAccessor());
        var admin = Guid.NewGuid();

        await sut.SetUserRoleAsync(new SetUserRoleRequest { Email = " S@Example.com ", Role = "staff" }, admin);

        Assert.Equal(Roles.Staff, shopper.Role);
        Assert.Equal(2, await sessions.GetTokenVersionAsync(shopper.Id));
        Assert.Single(audit.Entries, e => e.Action == "user.role_changed");

        await Assert.ThrowsAsync<ValidationException>(() => sut.SetUserRoleAsync(new SetUserRoleRequest { Email = "s@example.com", Role = "Admin" }, admin));
        await Assert.ThrowsAsync<ConflictException>(() => sut.SetUserRoleAsync(new SetUserRoleRequest { Email = "a@example.com", Role = "Shopper" }, admin));
        await Assert.ThrowsAsync<NotFoundException>(() => sut.SetUserRoleAsync(new SetUserRoleRequest { Email = "none@example.com", Role = "Staff" }, admin));
    }
}
