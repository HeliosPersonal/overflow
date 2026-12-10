using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Features.Messages.Queries;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class MessageSourcesTests(PostgresFixture pg)
{
    [DockerFact]
    public async Task Sources_AndQueries_RoundTrip_ThroughGetMessages()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var user = new Message { Role = MessageRole.User, Content = "q", CreatedAt = now };
        var reply = new Message
        {
            Role = MessageRole.Assistant,
            Content = "a [1]",
            CreatedAt = now.AddSeconds(1),
            Sources = [new MessageSource { Title = "T", Url = "https://one.example/a", Snippet = "s" }],
            SearchQueries = ["dotnet news"],
        };
        topic.Messages.Add(user);
        topic.Messages.Add(reply);
        await using (var write = pg.CreateDbContext())
        {
            write.Topics.Add(topic);
            await write.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var result = await new GetMessagesHandler(read).Handle(new GetMessagesQuery(topic.UserId, topic.Id), default);

        var messages = result.Value;
        Assert.Null(messages[0].Sources);
        var source = Assert.Single(messages[1].Sources!);
        Assert.Equal(("T", "https://one.example/a", "s"), (source.Title, source.Url, source.Snippet));
        Assert.Equal(["dotnet news"], messages[1].SearchQueries);
    }

    [DockerFact]
    public async Task MessageWithoutSearch_HasNullSourcesAndQueries()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        topic.Messages.Add(new Message { Role = MessageRole.User, Content = "q", CreatedAt = now });
        await using (var write = pg.CreateDbContext())
        {
            write.Topics.Add(topic);
            await write.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var saved = await read.Messages.AsNoTracking().SingleAsync(m => m.TopicId == topic.Id);

        Assert.Null(saved.Sources);
        Assert.Null(saved.SearchQueries);
    }
}
