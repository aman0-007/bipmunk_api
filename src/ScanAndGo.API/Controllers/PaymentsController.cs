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
[Route("api/v1")]
[Route("api")]
public sealed class PaymentsController : ControllerBase
{
    private const int MaxWebhookBodyBytes = 64 * 1024;
    private readonly IPaymentService _paymentService;

    public PaymentsController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    /// <summary>
    /// Starts the payment of an order, or returns the one that was already started.
    /// </summary>
    [HttpPost("orders/{orderId:guid}/payment-intent")]
    [Authorize]
    [EnableRateLimiting("checkout")]
    [ProducesResponseType<PaymentIntentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentIntentDto>> CreatePaymentIntent(
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        var isAdmin = User.IsInRole(Roles.Admin);
        var intent = await _paymentService.CreateOrGetPaymentIntentAsync(orderId, userId, isAdmin, cancellationToken);
        return Ok(intent);
    }

    /// <summary>
    /// Where the payment provider reports a payment. It must be signed, and each report counts once.
    /// </summary>
    [HttpPost("payments/webhook")]
    [AllowAnonymous]
    [EnableRateLimiting("webhook")]
    [ProducesResponseType<PaymentWebhookResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentWebhookResult>> HandleWebhook(
        [FromHeader(Name = "X-Payment-Timestamp")] string? timestampHeader,
        [FromHeader(Name = "X-Payment-Signature")] string? signatureHeader,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxWebhookBodyBytes)
        {
            return Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Payload Too Large",
                detail: "Payment webhook payload exceeds maximum allowed size.");
        }

        using var memoryStream = new MemoryStream();
        var buffer = new byte[4096];
        int bytesRead;
        while ((bytesRead = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (memoryStream.Length + bytesRead > MaxWebhookBodyBytes)
            {
                return Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Payload Too Large",
                    detail: "Payment webhook payload exceeds maximum allowed size.");
            }

            memoryStream.Write(buffer, 0, bytesRead);
        }

        var result = await _paymentService.ProcessWebhookAsync(
            memoryStream.ToArray(),
            timestampHeader,
            signatureHeader,
            cancellationToken);

        return Ok(result);
    }

    /// <summary>
    /// Simulates a Stripe/Razorpay payment callback using the dummy gateway when Payment:EnableDummySimulator is true.
    /// </summary>
    [HttpPost("payments/dummy/simulate")]
    [Authorize]
    [EnableRateLimiting("checkout")]
    [ProducesResponseType<PaymentWebhookResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentWebhookResult>> SimulateDummyPayment(
        [FromBody] SimulatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        var isAdmin = User.IsInRole(Roles.Admin);
        var result = await _paymentService.SimulateDummyPaymentAsync(request, userId, isAdmin, cancellationToken);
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
