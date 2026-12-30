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
[Route("api/[controller]")]
[Authorize]
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    [HttpPost]
    [EnableRateLimiting("checkout")]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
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

    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderResponseDto>(StatusCodes.Status200OK)]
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