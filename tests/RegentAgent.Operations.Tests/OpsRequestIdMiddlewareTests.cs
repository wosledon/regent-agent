using Microsoft.AspNetCore.Http;
using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed class OpsRequestIdMiddlewareTests
{
    [Theory]
    [InlineData("request-123")]
    [InlineData("request.id_456:abc")]
    public async Task Valid_request_id_is_propagated_to_trace_and_response(string requestId)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[OpsRequestIdMiddleware.HeaderName] = requestId;
        context.Response.Body = new MemoryStream();
        var middleware = new OpsRequestIdMiddleware(next =>
        {
            Assert.Equal(requestId, next.TraceIdentifier);
            next.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(requestId, context.TraceIdentifier);
        Assert.Equal(requestId, context.Response.Headers[OpsRequestIdMiddleware.HeaderName].ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bad request id")]
    [InlineData("bad/request/id")]
    [InlineData("bad\r\nrequest/id")]
    public async Task Missing_or_invalid_request_id_is_replaced_with_bounded_generated_id(string? requestId)
    {
        var context = new DefaultHttpContext();
        if (requestId is not null)
            context.Request.Headers[OpsRequestIdMiddleware.HeaderName] = requestId;
        context.Response.Body = new MemoryStream();
        var middleware = new OpsRequestIdMiddleware(next =>
        {
            next.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Matches("^[0-9a-f]{32}$", context.TraceIdentifier);
        Assert.Equal(context.TraceIdentifier, context.Response.Headers[OpsRequestIdMiddleware.HeaderName].ToString());
    }

    [Fact]
    public async Task Oversized_request_id_is_replaced()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[OpsRequestIdMiddleware.HeaderName] = new string('a', 129);
        context.Response.Body = new MemoryStream();
        var middleware = new OpsRequestIdMiddleware(next =>
        {
            next.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.True(context.TraceIdentifier.Length <= OpsRequestIdMiddleware.MaximumLength);
        Assert.NotEqual(new string('a', 129), context.TraceIdentifier);
    }
}
