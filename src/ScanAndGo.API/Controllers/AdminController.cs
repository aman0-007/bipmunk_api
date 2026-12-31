using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.API.Controllers;

[ApiController]
[Route("api/v1/admin")]
[Route("api/admin")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminController : ControllerBase
{
    private readonly IAdminService _adminService;
    private readonly IPaymentService _paymentService;

    public AdminController(IAdminService adminService, IPaymentService paymentService)
    {
        _adminService = adminService;
        _paymentService = paymentService;
    }

    /// <summary>
    /// Lists the orders of everyone, newest first. Can be filtered by status, user and store.
    /// </summary>
    [HttpGet("orders")]
    [ProducesResponseType<PagedResult<OrderResponseDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<OrderResponseDto>>> GetOrders(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] Guid? storeId = null,
        CancellationToken cancellationToken = default)
    {
        var orders = await _adminService.GetOrdersAsync(page, pageSize, status, userId, storeId, cancellationToken);
        return Ok(orders);
    }

    /// <summary>
    /// Cancels an order that is not paid yet and puts its products back in stock.
    /// </summary>
    [HttpPost("orders/{id:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelOrder(Guid id, CancellationToken cancellationToken = default)
    {
        var adminUserId = GetUserIdFromToken();
        await _adminService.CancelOrderAsync(id, adminUserId, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Refunds a paid order. The products go back in stock unless restock is false.
    /// </summary>
    [HttpPost("orders/{id:guid}/refund")]
    [ProducesResponseType<RefundOrderResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RefundOrderResult>> RefundOrder(
        Guid id,
        [FromBody] RefundOrderRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var adminUserId = GetUserIdFromToken();
        var result = await _paymentService.RefundOrderAsync(id, request, adminUserId, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Makes a registered user Staff (may verify exit passes) or returns them to Shopper. The user must log in again.
    /// </summary>
    [HttpPut("users/role")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetUserRole(
        [FromBody] SetUserRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        await _adminService.SetUserRoleAsync(request, GetUserIdFromToken(), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Lists who did what, newest first. Can be filtered by action.
    /// </summary>
    [HttpGet("audit-logs")]
    [ProducesResponseType<PagedResult<AuditLogDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AuditLogDto>>> GetAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? action = null,
        CancellationToken cancellationToken = default)
    {
        var logs = await _adminService.GetAuditLogsAsync(page, pageSize, action, cancellationToken);
        return Ok(logs);
    }

    private Guid GetUserIdFromToken()
    {
        var userIdValue = User.FindFirstValue("sub")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!Guid.TryParse(userIdValue, out var userId) || userId == Guid.Empty)
        {
            throw new UnauthorizedException("Authenticated user identifier claim is missing or invalid.");
        }

        return userId;
    }
}
