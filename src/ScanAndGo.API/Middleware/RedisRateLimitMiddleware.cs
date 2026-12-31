using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ScanAndGo.Infrastructure.RateLimiting;

namespace ScanAndGo.API.Middleware;

/// <summary>
/// Enforces distributed Redis-based rate limiting for endpoints tagged with [EnableRateLimiting].
/// When Redis is temporarily unavailable, falls back to a local fixed-window limiter so protection stays active.
/// When Redis is not configured, requests pass straight through to ASP.NET Core's in-memory RateLimiter.
/// </summary>
public sealed class RedisRateLimitMiddleware
{
    public static readonly IReadOnlyDictionary<string, (int PermitLimit, TimeSpan Window, bool PerUser)> Policies =
        new Dictionary<string, (int PermitLimit, TimeSpan Window, bool PerUser)>(StringComparer.OrdinalIgnoreCase)
        {
            // Per-IP limits are generous because shoppers on store Wi-Fi share one public IP.
            // Password guessing against a single account is stopped by the per-account lockout.
            ["auth"] = (100, TimeSpan.FromMinutes(1), false),
            ["session"] = (300, TimeSpan.FromMinutes(1), false),
            ["account"] = (10, TimeSpan.FromMinutes(1), true),
            ["password-reset"] = (5, TimeSpan.FromMinutes(1), false),
            ["checkout"] = (20, TimeSpan.FromMinutes(1), true),
            ["webhook"] = (120, TimeSpan.FromMinutes(1), false)
        };

    private const int MaxFallbackBuckets = 10_000;
    private readonly ConcurrentDictionary<string, FallbackBucket> _fallbackBuckets = new(StringComparer.Ordinal);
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

        var usedFallback = decision.FailedOpen;
        if (usedFallback)
        {
            decision = CheckLocalFallback(policyAttr.PolicyName, partitionKey, policy.PermitLimit, policy.Window);
        }

        var limitHeader = policy.PermitLimit.ToString();
        var remainingHeader = decision.Remaining.ToString();
        context.Response.OnStarting(() =>
        {
            if (usedFallback)
            {
                context.Response.Headers["X-RateLimit-Fallback"] = "memory";
            }

            context.Response.Headers["X-RateLimit-Limit"] = limitHeader;
            context.Response.Headers["X-RateLimit-Remaining"] = remainingHeader;
            return Task.CompletedTask;
        });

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

    private RateLimitDecision CheckLocalFallback(string policyName, string partitionKey, int permitLimit, TimeSpan window)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var windowMs = Math.Max(1L, (long)window.TotalMilliseconds);
        var bucketIndex = nowMs / windowMs;
        var remainingMs = Math.Max(1L, windowMs - (nowMs % windowMs));
        var retryAfter = Math.Max(1, (int)Math.Ceiling(remainingMs / 1000.0));

        if (_fallbackBuckets.Count > MaxFallbackBuckets)
        {
            foreach (var entry in _fallbackBuckets)
            {
                if (entry.Value.ExpiresAtMs <= nowMs)
                {
                    _fallbackBuckets.TryRemove(entry.Key, out _);
                }
            }
        }

        var key = $"{policyName}:{partitionKey}:{bucketIndex}";
        var bucket = _fallbackBuckets.GetOrAdd(key, _ => new FallbackBucket(nowMs + remainingMs));
        var count = Interlocked.Increment(ref bucket.Count);
        var remaining = Math.Max(0, permitLimit - count);
        return new RateLimitDecision(count <= permitLimit, remaining, retryAfter, FailedOpen: false);
    }

    private sealed class FallbackBucket(long expiresAtMs)
    {
        public long ExpiresAtMs { get; } = expiresAtMs;
        public int Count;
    }
}
