using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ScanAndGo.Infrastructure.RateLimiting;

namespace ScanAndGo.API.Middleware;

/// <summary>
/// Enforces distributed Redis-based rate limiting for endpoints tagged with [EnableRateLimiting].
/// When Redis is not configured, requests pass straight through to ASP.NET Core's in-memory RateLimiter.
/// </summary>
public sealed class RedisRateLimitMiddleware
{
    public static readonly IReadOnlyDictionary<string, (int PermitLimit, TimeSpan Window, bool PerUser)> Policies =
        new Dictionary<string, (int PermitLimit, TimeSpan Window, bool PerUser)>(StringComparer.OrdinalIgnoreCase)
        {
            ["auth"] = (10, TimeSpan.FromMinutes(1), false),
            ["password-reset"] = (5, TimeSpan.FromMinutes(1), false),
            ["checkout"] = (20, TimeSpan.FromMinutes(1), true),
            ["webhook"] = (120, TimeSpan.FromMinutes(1), false)
        };

    private readonly RequestDelegate _next;
    private readonly IRedisRateLimitStore? _redisStore;

    public RedisRateLimitMiddleware(RequestDelegate next, IRedisRateLimitStore? redisStore = null)
    {
        _next = next;
        _redisStore = redisStore;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (_redisStore is null)
        {
            await _next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        var policyAttr = endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        if (policyAttr is null ||
            string.IsNullOrEmpty(policyAttr.PolicyName) ||
            !Policies.TryGetValue(policyAttr.PolicyName, out var policy))
        {
            await _next(context);
            return;
        }

        var partitionKey = policy.PerUser
            ? context.User.FindFirstValue("sub")
              ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
              ?? context.Connection.RemoteIpAddress?.ToString()
              ?? "unknown"
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var decision = await _redisStore.CheckAsync(
            policyAttr.PolicyName,
            partitionKey,
            policy.PermitLimit,
            policy.Window,
            context.RequestAborted);

        if (!decision.FailedOpen)
        {
            context.Response.Headers["X-RateLimit-Limit"] = policy.PermitLimit.ToString();
            context.Response.Headers["X-RateLimit-Remaining"] = decision.Remaining.ToString();
        }

        if (!decision.Allowed)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString();

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = "Rate limit exceeded. Please retry later.",
                Instance = context.Request.Path
            };
            problem.Extensions["traceId"] = context.TraceIdentifier;
            await context.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: context.RequestAborted);
            return;
        }

        await _next(context);
    }
}
