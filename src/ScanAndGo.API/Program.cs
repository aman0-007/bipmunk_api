using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using ScanAndGo.API.HealthChecks;
using ScanAndGo.API.Middleware;
using ScanAndGo.API.Swagger;
using ScanAndGo.Application;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure;
using ScanAndGo.Infrastructure.Observability;
using ScanAndGo.Infrastructure.RateLimiting;
using ScanAndGo.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);

// Load Docker / Kubernetes / Vault mounted secrets from /run/secrets (key-per-file).
// File names use double-underscore syntax, e.g. Jwt__Key, ConnectionStrings__DefaultConnection.
if (Directory.Exists("/run/secrets"))
{
    builder.Configuration.AddKeyPerFile("/run/secrets", optional: true, reloadOnChange: false);
}

// 1. Kestrel & graceful shutdown hardening
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 1 * 1024 * 1024; // 1 MB global cap
    options.AddServerHeader = false;
});
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(20);
});

// 2. Structured JSON logging in non-Development environments
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.TimestampFormat = "O";
    });
}

// 3. Register Clean Architecture layers & correlation accessor
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ICorrelationIdAccessor, HttpCorrelationIdAccessor>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// 4. OpenTelemetry tracing & metrics (exports via OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set)
var otlpEndpointRaw = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
Uri? otlpEndpoint = Uri.TryCreate(otlpEndpointRaw, UriKind.Absolute, out var parsedOtlpUri) ? parsedOtlpUri : null;
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("ScanAndGo.API"))
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation();
        if (otlpEndpoint is not null)
        {
            tracing.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    })
    .WithMetrics(metrics =>
    {
        metrics.AddAspNetCoreInstrumentation();
        metrics.AddMeter(ScanAndGoMetrics.MeterName);
        if (otlpEndpoint is not null)
        {
            metrics.AddOtlpExporter(options => options.Endpoint = otlpEndpoint);
        }
    });

// 5. Error handling & response compression
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, "image/svg+xml"];
});

// 6. Strict CORS (fail closed unless origins are explicitly allowed)
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("ConfiguredOrigins", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", "X-Correlation-ID")
                .WithExposedHeaders("X-Correlation-ID", "Retry-After", "X-RateLimit-Limit", "X-RateLimit-Remaining", "Location")
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS");
        }
    });
});

// 7. In-memory rate limiter fallback (used when Redis:ConnectionString is empty)
var useRedisRateLimiting = !string.IsNullOrWhiteSpace(builder.Configuration["Redis:ConnectionString"]);
if (!useRedisRateLimiting)
{
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retrySpan)
                ? Math.Max(1, (int)Math.Ceiling(retrySpan.TotalSeconds))
                : 60;
            context.HttpContext.Response.Headers.RetryAfter = retryAfter.ToString();

            var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = "Rate limit exceeded. Please retry later.",
                Instance = context.HttpContext.Request.Path
            };
            problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
            await context.HttpContext.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: cancellationToken);
        };

        foreach (var (policyName, policyDef) in RedisRateLimitMiddleware.Policies)
        {
            options.AddPolicy(policyName, httpContext =>
            {
                var partitionKey = policyDef.PerUser
                    ? httpContext.User.FindFirstValue("sub")
                      ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? httpContext.Connection.RemoteIpAddress?.ToString()
                      ?? "unknown"
                    : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: partitionKey,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = policyDef.PermitLimit,
                        Window = policyDef.Window,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        }
    });
}

// 8. JWT Authentication with strict validation + TokenVersion revocation check
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();
var jwtKeyBytes = Encoding.UTF8.GetBytes(jwtOptions.Key);
if (jwtKeyBytes.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key must be configured with at least 32 UTF-8 bytes (256 bits) via /run/secrets, environment variables, or user secrets.");
}

if (string.IsNullOrWhiteSpace(jwtOptions.Issuer) || string.IsNullOrWhiteSpace(jwtOptions.Audience))
{
    throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            IssuerSigningKey = new SymmetricSecurityKey(jwtKeyBytes),
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var sub = context.Principal?.FindFirstValue("sub");
                var tvRaw = context.Principal?.FindFirstValue(JwtTokenService.TokenVersionClaim);
                if (!Guid.TryParse(sub, out var userId) || !int.TryParse(tvRaw, out var tokenVersion))
                {
                    context.Fail("Token is missing required session claims.");
                    return;
                }

                var sessionStore = context.HttpContext.RequestServices.GetRequiredService<ISessionRevocationStore>();
                var currentVersion = await sessionStore.GetTokenVersionAsync(userId, context.HttpContext.RequestAborted);
                if (currentVersion is null)
                {
                    var userRepo = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                    var user = await userRepo.GetByIdAsync(userId, context.HttpContext.RequestAborted);
                    if (user is null)
                    {
                        context.Fail("User account no longer exists.");
                        return;
                    }

                    currentVersion = user.TokenVersion;
                    await sessionStore.SetTokenVersionAsync(userId, currentVersion.Value, context.HttpContext.RequestAborted);
                }

                if (tokenVersion != currentVersion.Value)
                {
                    context.Fail("Session has been revoked.");
                }
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// 9. Health checks (liveness + PostgreSQL readiness)
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgresql", tags: ["ready"]);

// 10. Swagger / OpenAPI (Development only; shows canonical /api/v1 routes without duplicates)
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "bipmunk API",
        Version = "v1",
        Description = "Scan & Go retail checkout API with JWT + refresh token rotation, account lockout, " +
                      "password reset, Redis-backed rate limiting, dummy Stripe/Razorpay payment workflow, " +
                      "abandoned-order expiry, single-use exit QR verification, admin operations, and audit logging."
    });

    c.DocInclusionPredicate((docName, apiDesc) =>
    {
        var path = apiDesc.RelativePath ?? string.Empty;
        return docName == "v1" && path.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase);
    });

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        c.IncludeXmlComments(xmlPath);
    }

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter a valid JWT bearer token."
    });

    c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });

    c.OperationFilter<AllowAnonymousSecurityOperationFilter>();
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors("ConfiguredOrigins");
app.UseExceptionHandler();

if (builder.Configuration.GetValue("ForwardedHeaders:Enabled", false))
{
    app.UseForwardedHeaders(ForwardedHeadersConfigurator.BuildOptions(builder.Configuration));
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "bipmunk API v1");
        options.DocumentTitle = "bipmunk API v1 Docs";
    });
}
else
{
    app.UseHsts();
}

if (builder.Configuration.GetValue("HttpsRedirection:Enabled", true))
{
    app.UseHttpsRedirection();
}

app.UseResponseCompression();
app.UseAuthentication();

if (useRedisRateLimiting)
{
    app.UseMiddleware<RedisRateLimitMiddleware>();
}
else
{
    app.UseRateLimiter();
}

app.UseAuthorization();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

app.MapControllers();
app.Run();