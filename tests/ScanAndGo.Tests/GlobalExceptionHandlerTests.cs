using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.API.Middleware;
using ScanAndGo.Application.Exceptions;

namespace ScanAndGo.Tests;

public sealed class GlobalExceptionHandlerTests
{
    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "ScanAndGo.API";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task TryHandleAsync_MapsTypedExceptionsToExpectedStatusCodes()
    {
        var cases = new (Exception Exception, int ExpectedStatus)[]
        {
            (new ValidationException("bad input"), StatusCodes.Status400BadRequest),
            (new UnauthorizedException("denied"), StatusCodes.Status401Unauthorized),
            (new NotFoundException("missing"), StatusCodes.Status404NotFound),
            (new ConflictException("conflict"), StatusCodes.Status409Conflict),
            (new LockedException("locked"), StatusCodes.Status423Locked),
            (new BadHttpRequestException("too big", StatusCodes.Status413PayloadTooLarge), StatusCodes.Status413PayloadTooLarge),
            (new BadHttpRequestException("bad"), StatusCodes.Status400BadRequest)
        };

        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance,
            new FakeHostEnvironment(Environments.Production));

        foreach (var (exception, expectedStatus) in cases)
        {
            var context = new DefaultHttpContext();
            context.Response.Body = new MemoryStream();

            var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

            Assert.True(handled);
            Assert.Equal(expectedStatus, context.Response.StatusCode);
        }
    }

    [Fact]
    public async Task TryHandleAsync_UnhandledExceptionInProduction_HidesInternalMessage()
    {
        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance,
            new FakeHostEnvironment(Environments.Production));

        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        var handled = await handler.TryHandleAsync(
            context,
            new InvalidOperationException("Sensitive database connection detail"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);

        context.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(context.Response.Body);
        Assert.NotNull(problem);
        Assert.DoesNotContain("Sensitive database", problem.Detail ?? string.Empty);
    }
}
