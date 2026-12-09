using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class GenerationRunnerTests(PostgresFixture pg)
{
    private async Task<(Topic Topic, Message UserMsg)> Seed()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var userMsg = new Message { Role = MessageRole.User, Content = "hi", CreatedAt = now };
        topic.Messages.Add(userMsg);
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return (topic, userMsg);
    }

    private static GenerationRequest Request(Topic topic, Message userMsg) => new(
        topic.Id, topic.UserId, FakeModelRegistry.ModelA, userMsg.Id,
        IsRegenerate: false, IsFirstExchange: true,
        Context: [new ChatMessage(ChatRole.User, userMsg.Content)]);

    private static GenerationRunner Runner(ChatDbContext db, FakeChatClient client, FakePublisher publisher,
        int ttftSeconds = 60) => new(
        db, new FakeModelRegistry(client), publisher,
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { TtftTimeoutSeconds = ttftSeconds, TotalTimeoutSeconds = 300 }),
        TimeProvider.System, new FakeLogger<GenerationRunner>());

    private static async IAsyncEnumerable<ChatResponseUpdate> Then(
        IAsyncEnumerable<ChatResponseUpdate> first, Func<CancellationToken, Task> after,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var u in first.WithCancellation(ct))
        {
            yield return u;
        }

        await after(ct);
    }

    private static async Task<List<ChatStreamEvent>> Run(GenerationRunner runner, GenerationRequest request,
        FakeGenerationLock? gate = null, CancellationTokenSource? cancelOnFirstDelta = null)
    {
        var lease = (await (gate ?? new FakeGenerationLock()).TryAcquireAsync("x", default))!;
        var events = new List<ChatStreamEvent>();
        await foreach (var e in runner.RunAsync(request, lease, cancelOnFirstDelta?.Token ?? default))
        {
            events.Add(e);
            if (e.Event == "delta" && cancelOnFirstDelta is not null)
            {
                await cancelOnFirstDelta.CancelAsync();
            }
        }
        return events;
    }

    [DockerFact]
    public async Task Completed_StreamsDeltas_PersistsReply_AndPublishesEvent()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => FakeChatClient.Updates(ct, "Hel", "lo").Append(FakeChatClient.Usage(10, 2)),
        };
        var publisher = new FakePublisher();
        var gate = new FakeGenerationLock();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg), gate);
        }

        Assert.Equal(["start", "delta", "delta", "done"], events.Select(e => e.Event));
        Assert.Equal(1, gate.Released);

        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal("Hello", reply.Content);
        Assert.Equal(ChatMessageStatus.Completed, reply.Status);
        Assert.Equal(10, reply.PromptTokens);
        Assert.Equal(2, reply.CompletionTokens);
        Assert.False(reply.TokensEstimated);
        Assert.Equal(userMsg.Id, reply.ParentMessageId);

        var evt = Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published));
        Assert.Equal(ChatMessageStatus.Completed, evt.Status);
        Assert.True(evt.IsFirstExchange);
    }

    [DockerFact]
    public async Task ClientAbort_PersistsPartialAsStopped_AndEmitsNothingAfter()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct, "Par"), c => Task.Delay(Timeout.Infinite, c), ct),
        };
        var publisher = new FakePublisher();
        using var cts = new CancellationTokenSource();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg), cancelOnFirstDelta: cts);
        }

        Assert.Equal(["start", "delta"], events.Select(e => e.Event));
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal(("Par", ChatMessageStatus.Stopped), (reply.Content, reply.Status));
        Assert.Equal(ChatMessageStatus.Stopped, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task ProviderError_PersistsPartialAsFailed_AndEmitsError()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct, "Pa"), _ => throw new HttpRequestException("boom"), ct),
        };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg));
        }

        Assert.Equal(["start", "delta", "error"], events.Select(e => e.Event));
        Assert.Equal("provider_error", ((ErrorData)events[^1].Data).Code);
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal(("Pa", ChatMessageStatus.Failed), (reply.Content, reply.Status));
    }

    [DockerFact]
    public async Task NoFirstToken_WithinTtft_FailsWithTimeout_AndStoresNoReply()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct), c => Task.Delay(Timeout.Infinite, c), ct),
        };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher, ttftSeconds: 1), Request(topic, userMsg));
        }

        Assert.Equal(["start", "error"], events.Select(e => e.Event));
        Assert.Equal("timeout", ((ErrorData)events[^1].Data).Code);
        await using var read = pg.CreateDbContext();
        Assert.False(await read.Messages.AnyAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant));
        Assert.Equal(ChatMessageStatus.Failed, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task MissingUsage_IsEstimated()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient { Stream = ct => FakeChatClient.Updates(ct, "abcdefgh") };
        var publisher = new FakePublisher();

        await using (var db = pg.CreateDbContext())
        {
            await Run(Runner(db, client, publisher), Request(topic, userMsg));
        }

        var evt = Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published));
        Assert.True(evt.TokensEstimated);
        Assert.Equal(2, evt.CompletionTokens);
    }

    [DockerFact]
    public async Task ConsumerStopsEnumerating_PersistsPartialAsStopped_AndReleasesLock()
    {
        // Real client disconnects dispose the iterator at a yield (failed SSE write) rather than cancelling the stream.
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient { Stream = ct => FakeChatClient.Updates(ct, "Par", "tial") };
        var publisher = new FakePublisher();
        var gate = new FakeGenerationLock();
        var lease = (await gate.TryAcquireAsync("x", default))!;

        await using (var db = pg.CreateDbContext())
        {
            await foreach (var e in Runner(db, client, publisher).RunAsync(Request(topic, userMsg), lease))
            {
                if (e.Event == "delta")
                {
                    break;
                }
            }
        }

        Assert.Equal(1, gate.Released);
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal(("Par", ChatMessageStatus.Stopped), (reply.Content, reply.Status));
        Assert.Equal(ChatMessageStatus.Stopped, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task ClientCreationFailure_ReportsProviderError_AndPersistsFailed()
    {
        var (topic, userMsg) = await Seed();
        var publisher = new FakePublisher();
        var registry = new FakeModelRegistry(new FakeChatClient()) { FailOnGetClient = true };

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            var runner = new GenerationRunner(db, registry, publisher,
                Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions()),
                TimeProvider.System, new FakeLogger<GenerationRunner>());
            events = await Run(runner, Request(topic, userMsg));
        }

        Assert.Equal(["start", "error"], events.Select(e => e.Event));
        Assert.Equal("provider_error", ((ErrorData)events[^1].Data).Code);
        Assert.Equal(ChatMessageStatus.Failed, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task TopicDeletedMidGeneration_EmitsTopicDeletedError()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct, "Hi"), async _ =>
            {
                await using var other = pg.CreateDbContext();
                await other.Topics.Where(t => t.Id == topic.Id).ExecuteDeleteAsync();
            }, ct),
        };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg));
        }

        Assert.Equal(["start", "delta", "error"], events.Select(e => e.Event));
        Assert.Equal("topic_deleted", ((ErrorData)events[^1].Data).Code);
        Assert.Empty(publisher.Published);
    }

    private static GenerationRequest SearchRequest(Topic topic, Message userMsg, SearchSession session) =>
        Request(topic, userMsg) with { Search = session };

    /// <summary>Behaves like the function-invocation loop: call → tool runs → result → answer, with a usage chunk per model pass.</summary>
    private static async IAsyncEnumerable<ChatResponseUpdate> ToolRound(
        SearchSession session, [EnumeratorCancellation] CancellationToken ct = default)
    {
        yield return FakeChatClient.Usage(10, 2);
        yield return new ChatResponseUpdate(ChatRole.Assistant,
            [new FunctionCallContent("c1", "web_search", new Dictionary<string, object?> { ["query"] = "dotnet" })]);
        var text = await session.SearchAsync("dotnet", "c1", ct);
        yield return new ChatResponseUpdate(ChatRole.Tool, [new FunctionResultContent("c1", text)]);
        yield return new ChatResponseUpdate(ChatRole.Assistant, "Answer [1]");
        yield return FakeChatClient.Usage(20, 5);
    }

    [DockerFact]
    public async Task WebSearch_EmitsToolEvents_SumsUsage_AndPersistsSources()
    {
        var (topic, userMsg) = await Seed();
        var factory = new FakeSearchSessionFactory();
        var session = factory.Create("x");
        var client = new FakeChatClient { Stream = ct => ToolRound(session, ct) };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), SearchRequest(topic, userMsg, session));
        }

        Assert.Equal(["start", "tool_start", "tool_end", "delta", "done"], events.Select(e => e.Event));
        var start = Assert.IsType<ToolStartData>(events[1].Data);
        Assert.Equal(("tool-1", "web_search", "dotnet"), (start.Id, start.Name, start.Query));
        var end = Assert.IsType<ToolEndData>(events[2].Data);
        Assert.Equal("tool-1", end.Id);
        Assert.False(end.Failed);
        Assert.Equal("https://one.example/a", Assert.Single(end.Sources).Url);

        // The runner must expose the web_search tool to the model.
        Assert.Equal("web_search", Assert.Single(client.LastOptions!.Tools!).Name);

        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal("Answer [1]", reply.Content);
        Assert.Equal(30, reply.PromptTokens);      // 10 + 20 across both model passes
        Assert.Equal(7, reply.CompletionTokens);   // 2 + 5
        Assert.Equal("https://one.example/a", Assert.Single(reply.Sources!).Url);
        Assert.Equal(["dotnet"], reply.SearchQueries);
    }

    [DockerFact]
    public async Task WebSearch_SlowSearch_DoesNotTripTheTtftTimeout()
    {
        var (topic, userMsg) = await Seed();
        var factory = new FakeSearchSessionFactory();
        factory.Provider.OnSearch = ct => Task.Delay(TimeSpan.FromSeconds(2), ct);
        var session = factory.Create("x");
        var client = new FakeChatClient { Stream = ct => ToolRound(session, ct) };

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher(), ttftSeconds: 1), SearchRequest(topic, userMsg, session));
        }

        Assert.Equal("done", events[^1].Event);
    }

    [DockerFact]
    public async Task WebSearch_ModelStallsAfterSearch_FailsWithTimeout()
    {
        var (topic, userMsg) = await Seed();
        var session = new FakeSearchSessionFactory().Create("x");
        var client = new FakeChatClient { Stream = ct => StallAfterSearch(session, ct) };

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            // The 300 s total timeout would also map to "timeout"; only the re-armed TTFT (1 s) may end this run.
            events = await Run(Runner(db, client, new FakePublisher(), ttftSeconds: 1), SearchRequest(topic, userMsg, session))
                .WaitAsync(TimeSpan.FromSeconds(15));
        }

        Assert.Equal(["start", "tool_start", "tool_end", "error"], events.Select(e => e.Event));
        Assert.Equal("timeout", ((ErrorData)events[^1].Data).Code);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> StallAfterSearch(
        SearchSession session, [EnumeratorCancellation] CancellationToken ct = default)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant,
            [new FunctionCallContent("c1", "web_search", new Dictionary<string, object?> { ["query"] = "dotnet" })]);
        var text = await session.SearchAsync("dotnet", "c1", ct);
        yield return new ChatResponseUpdate(ChatRole.Tool, [new FunctionResultContent("c1", text)]);
        await Task.Delay(Timeout.Infinite, ct);
    }

    [DockerFact]
    public async Task WebSearch_FailedSearch_IsReportedAsFailedToolEnd()
    {
        var (topic, userMsg) = await Seed();
        var factory = new FakeSearchSessionFactory();
        factory.Provider.Throw = true;
        var session = factory.Create("x");
        var client = new FakeChatClient { Stream = ct => ToolRound(session, ct) };

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher()), SearchRequest(topic, userMsg, session));
        }

        var end = Assert.IsType<ToolEndData>(events.Single(e => e.Event == "tool_end").Data);
        Assert.True(end.Failed);
        Assert.Empty(end.Sources);

        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Null(reply.Sources);          // nothing usable was found
        Assert.Equal(["dotnet"], reply.SearchQueries);
    }

    /// <summary>Real function-invocation loop around a scripted model: pass 1 emits <paramref name="calls"/>, pass 2 answers.</summary>
    private static FakeChatClient RealLoop(SearchSession session, params FunctionCallContent[] calls)
    {
        var pass = 0;
        var inner = new FakeChatClient
        {
            Stream = _ => ++pass == 1
                ? Updates(new ChatResponseUpdate(ChatRole.Assistant, [.. calls]))
                : Updates(new ChatResponseUpdate(ChatRole.Assistant, "Answer")),
        };
        var loop = new ChatClientBuilder(inner).UseFunctionInvocation().Build();
        return new FakeChatClient
        {
            Stream = ct => loop.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "hi")], new ChatOptions { Tools = [session.Tool] }, ct),
        };

        static async IAsyncEnumerable<ChatResponseUpdate> Updates(ChatResponseUpdate update)
        {
            await Task.Yield();
            yield return update;
        }
    }

    [DockerFact]
    public async Task WebSearch_UnknownToolCall_GetsFailedToolEnd()
    {
        var (topic, userMsg) = await Seed();
        var session = new FakeSearchSessionFactory().Create("x");
        var client = RealLoop(session, new FunctionCallContent("c0", "nope", new Dictionary<string, object?>()));

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher()), SearchRequest(topic, userMsg, session));
        }

        Assert.Equal(["start", "tool_start", "tool_end", "delta", "done"], events.Select(e => e.Event));
        var end = Assert.IsType<ToolEndData>(events[2].Data);
        Assert.Equal("tool-1", end.Id);
        Assert.True(end.Failed);
        Assert.Empty(end.Sources);
    }

    [DockerFact]
    public async Task WebSearch_UnrecordedFirstCall_DoesNotShiftPairingOfTheSecond()
    {
        var (topic, userMsg) = await Seed();
        var session = new FakeSearchSessionFactory().Create("x");
        var client = RealLoop(session,
            new FunctionCallContent("c0", "nope", new Dictionary<string, object?>()),
            new FunctionCallContent("c1", "web_search", new Dictionary<string, object?> { ["query"] = "dotnet" }));

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher()), SearchRequest(topic, userMsg, session));
        }

        var starts = events.Where(e => e.Event == "tool_start").Select(e => ((ToolStartData)e.Data).Id).ToList();
        var ends = events.Where(e => e.Event == "tool_end").Select(e => (ToolEndData)e.Data).ToList();
        Assert.Equal(["tool-1", "tool-2"], starts);
        Assert.Equal(["tool-1", "tool-2"], ends.Select(e => e.Id));
        Assert.True(ends[0].Failed);
        Assert.Empty(ends[0].Sources);
        Assert.False(ends[1].Failed);
        Assert.Equal("https://one.example/a", Assert.Single(ends[1].Sources).Url);
    }

    public static TheoryData<string?, string?> UnreliableProviderIds => new()
    {
        { "", "" },
        { "dup", "dup" },
    };

    [DockerTheory]
    [MemberData(nameof(UnreliableProviderIds))]
    public async Task WebSearch_UnreliableProviderIds_GetUniqueNonEmptyIds_AndKeepPairing(string? firstId, string? secondId)
    {
        var (topic, userMsg) = await Seed();
        var factory = new FakeSearchSessionFactory();
        // The first search succeeds, the second one fails: a wrong start/end pairing is then visible.
        factory.Provider.OnSearch = _ =>
        {
            factory.Provider.Throw = factory.Provider.Queries.Count > 1;
            return Task.CompletedTask;
        };
        var session = factory.Create("x");
        var client = RealLoop(session,
            Call(firstId, "one"),
            Call(secondId, "two"));

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher()), SearchRequest(topic, userMsg, session));
        }

        var starts = events.Where(e => e.Event == "tool_start").Select(e => (ToolStartData)e.Data).ToList();
        var ends = events.Where(e => e.Event == "tool_end").Select(e => (ToolEndData)e.Data).ToList();
        Assert.Equal(2, starts.Count);
        Assert.Equal(2, ends.Count);
        Assert.All(starts, s => Assert.False(string.IsNullOrEmpty(s.Id)));
        Assert.Equal(2, starts.Select(s => s.Id).Distinct().Count());
        Assert.Equal(starts.Select(s => s.Id), ends.Select(e => e.Id));
        Assert.Equal(["one", "two"], starts.Select(s => s.Query));
        Assert.False(ends[0].Failed);
        Assert.Single(ends[0].Sources);
        Assert.True(ends[1].Failed);
        Assert.Empty(ends[1].Sources);

        static FunctionCallContent Call(string? id, string query) =>
            new(id!, "web_search", new Dictionary<string, object?> { ["query"] = query });
    }

    /// <summary>
    /// MEAI 10.8 rejects a null id in the constructors, so a null CallId can only arrive via reflection/deserialisation;
    /// the runner must still cope. Scripted stream (the real loop would throw on the null id).
    /// </summary>
    [DockerFact]
    public async Task WebSearch_NullProviderIds_GetUniqueNonEmptyIds_AndKeepPairing()
    {
        var (topic, userMsg) = await Seed();
        var factory = new FakeSearchSessionFactory();
        factory.Provider.OnSearch = _ =>
        {
            factory.Provider.Throw = factory.Provider.Queries.Count > 1;
            return Task.CompletedTask;
        };
        var session = factory.Create("x");
        var client = new FakeChatClient { Stream = ct => NullIdRound(session, ct) };

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, new FakePublisher()), SearchRequest(topic, userMsg, session));
        }

        var starts = events.Where(e => e.Event == "tool_start").Select(e => (ToolStartData)e.Data).ToList();
        var ends = events.Where(e => e.Event == "tool_end").Select(e => (ToolEndData)e.Data).ToList();
        Assert.Equal(2, starts.Count);
        Assert.Equal(2, ends.Count);
        Assert.All(starts, s => Assert.False(string.IsNullOrEmpty(s.Id)));
        Assert.Equal(2, starts.Select(s => s.Id).Distinct().Count());
        Assert.Equal(starts.Select(s => s.Id), ends.Select(e => e.Id));
        Assert.False(ends[0].Failed);
        Assert.True(ends[1].Failed);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> NullIdRound(
        SearchSession session, [EnumeratorCancellation] CancellationToken ct = default)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant,
        [
            WithNullId(new FunctionCallContent("x", "web_search", new Dictionary<string, object?> { ["query"] = "one" })),
            WithNullId(new FunctionCallContent("x", "web_search", new Dictionary<string, object?> { ["query"] = "two" })),
        ]);
        var one = await session.SearchAsync("one", null, ct);
        var two = await session.SearchAsync("two", null, ct);
        yield return new ChatResponseUpdate(ChatRole.Tool,
        [
            WithNullId(new FunctionResultContent("x", one)),
            WithNullId(new FunctionResultContent("x", two)),
        ]);
        yield return new ChatResponseUpdate(ChatRole.Assistant, "Answer");

        static T WithNullId<T>(T content) where T : AIContent
        {
            var owner = content is ToolCallContent ? typeof(ToolCallContent) : typeof(ToolResultContent);
            owner.GetField("<CallId>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(content, null);
            return content;
        }
    }

    [DockerFact]
    public async Task WithoutSearch_NoToolsAreSent_AndNoSourcesPersisted()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient();

        await using (var db = pg.CreateDbContext())
        {
            await Run(Runner(db, client, new FakePublisher()), Request(topic, userMsg));
        }

        Assert.Null(client.LastOptions!.Tools);
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Null(reply.Sources);
        Assert.Null(reply.SearchQueries);
    }
}
