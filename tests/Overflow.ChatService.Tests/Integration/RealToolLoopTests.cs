using Microsoft.Extensions.AI;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

/// <summary>Pins how the real FunctionInvokingChatClient surfaces tool content in the streaming update sequence.</summary>
public class RealToolLoopTests
{
    [Fact]
    public async Task FunctionInvokingChatClient_Streaming_SurfacesCallAndResultContent()
    {
        var session = new FakeSearchSessionFactory().Create("x");
        var pass = 0;
        var inner = new FakeChatClient
        {
            Stream = ct => ++pass == 1
                ? Pass1()
                : Pass2(),
        };
        using var client = new ChatClientBuilder(inner).UseFunctionInvocation().Build();

        var seen = new List<string>();
        await foreach (var u in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "hi")], new ChatOptions { Tools = [session.Tool] }))
        {
            foreach (var c in u.Contents)
            {
                seen.Add(c switch
                {
                    FunctionCallContent f => $"call:{f.CallId}",
                    FunctionResultContent r => $"result:{r.CallId}",
                    UsageContent => "usage",
                    TextContent t => $"text:{t.Text}",
                    _ => c.GetType().Name,
                });
            }
        }

        Assert.Equal(["usage", "call:c1", "result:c1", "text:Answer", "usage"], seen);
        Assert.Single(session.Calls);

        static async IAsyncEnumerable<ChatResponseUpdate> Pass1()
        {
            await Task.Yield();
            yield return FakeChatClient.Usage(10, 2);
            yield return new ChatResponseUpdate(ChatRole.Assistant,
                [new FunctionCallContent("c1", "web_search", new Dictionary<string, object?> { ["query"] = "dotnet" })]);
        }

        static async IAsyncEnumerable<ChatResponseUpdate> Pass2()
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Answer");
            yield return FakeChatClient.Usage(20, 5);
        }
    }
}
