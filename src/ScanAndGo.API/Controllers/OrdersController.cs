using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Route("api/[controller]")]
[Authorize]
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly IExitPassService _exitPassService;

    public OrdersController(IOrderService orderService, IExitPassService exitPassService)
    {
        _orderService = orderService;
        _exitPassService = exitPassService;
    }

    /// <summary>
    /// Places an order and takes its products from stock. Send the same Idempotency-Key when trying again, and
    /// the first order comes back. Only for shoppers.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = Roles.Shopper)]
    [EnableRateLimiting("checkout")]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OrderResponseDto>> CreateOrder(
        [FromBody] CreateOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserIdFromToken();
        var result = await _orderService.CheckoutAsync(userId, request, idempotencyKey, cancellationToken);

        return result.Created
            ? CreatedAtAction(nameof(GetOrderById), new { id = result.Order.Id }, result.Order)
            : Ok(result.Order);
    }

    /// <summary>
    /// Lists your own orders, newest first.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<OrderResponseDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<OrderResponseDto>>> GetMyOrders(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserIdFromToken();
        var orders = await _orderService.GetUserOrdersAsync(userId, page, pageSize, cancellationToken);
        return Ok(orders);
    }

    /// <summary>
    /// Reads one of your orders. Admins can read any order.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponseDto>> GetOrderById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserIdFromToken();
        var isAdmin = User.IsInRole(Roles.Admin);
        var order = await _orderService.GetOrderByIdAsync(id, userId, isAdmin, cancellationToken);
        return Ok(order);
    }

    /// <summary>
    /// Makes the exit pass of a paid order, with a token for a QR code and a ticket to send by sound.
    /// </summary>
    [HttpPost("{id:guid}/exit-pass")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<ExitPassDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ExitPassDto>> IssueExitPass(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserIdFromToken();
        var isAdmin = User.IsInRole(Roles.Admin);
        var pass = await _exitPassService.IssueExitPassAsync(id, userId, isAdmin, cancellationToken);
        return Ok(pass);
    }

    /// <summary>
    /// Checks a scanned exit pass and uses it up. Only for staff and admins.
    /// </summary>
    [HttpPost("verify-exit")]
    [Authorize(Roles = Roles.Admin + "," + Roles.Staff)]
    [ProducesResponseType<ExitVerificationResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ExitVerificationResult>> VerifyExitPass(
        [FromBody] VerifyExitRequest request,
        CancellationToken cancellationToken = default)
    {
        var staffUserId = GetUserIdFromToken();
        var result = await _exitPassService.VerifyAndConsumeExitPassAsync(request, staffUserId, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// The keys a door phone needs to recognise passes sent by sound. Only for staff and admins.
    /// </summary>
    [HttpGet("sound-door-keys")]
    [Authorize(Roles = Roles.Admin + "," + Roles.Staff)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<IReadOnlyList<SoundDoorKeyDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public ActionResult<IReadOnlyList<SoundDoorKeyDto>> GetSoundDoorKeys() => Ok(_exitPassService.GetSoundDoorKeys());

    /// <summary>
    /// Checks an exit pass that was heard and uses it up. Only for staff and admins.
    /// </summary>
    [HttpPost("verify-exit/sound")]
    [Authorize(Roles = Roles.Admin + "," + Roles.Staff)]
    [ProducesResponseType<ExitVerificationResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ExitVerificationResult>> VerifySoundPass(
        [FromBody] VerifySoundExitRequest request,
        CancellationToken cancellationToken = default)
    {
        var staffUserId = GetUserIdFromToken();
        var result = await _exitPassService.VerifyAndConsumeSoundPassAsync(request, staffUserId, cancellationToken);
        return Ok(result);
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