using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Http;

namespace Overflow.ChatService.Tests.Unit;

public class ChatErrorHttpTests
{
    private static async Task<HttpContext> Execute(ChatError error)
    {
        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        ctx.Response.Body = new MemoryStream();
        await error.ToHttpResult(ctx.Response).ExecuteAsync(ctx);
        return ctx;
    }

    [Fact]
    public async Task NotFound_Maps404()
    {
        Assert.Equal(404, (await Execute(DomainErrors.TopicNotFound)).Response.StatusCode);
    }

    [Fact]
    public async Task Validation_Maps400()
    {
        Assert.Equal(400, (await Execute(DomainErrors.UnknownModel)).Response.StatusCode);
    }

    [Fact]
    public async Task Unavailable_Maps503()
    {
        Assert.Equal(503, (await Execute(DomainErrors.OllamaUnavailable)).Response.StatusCode);
    }

    [Fact]
    public async Task Conflict_Maps409()
    {
        Assert.Equal(409, (await Execute(DomainErrors.GenerationInProgress)).Response.StatusCode);
    }

    [Fact]
    public async Task RateLimited_Maps429_WithRetryAfterRoundedUp()
    {
        var ctx = await Execute(DomainErrors.RateLimited(TimeSpan.FromMilliseconds(1500)));
        Assert.Equal(429, ctx.Response.StatusCode);
        Assert.Equal("2", ctx.Response.Headers.RetryAfter.ToString());
    }
}
