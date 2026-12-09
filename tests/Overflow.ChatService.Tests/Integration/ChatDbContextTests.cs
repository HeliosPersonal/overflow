using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ChatDbContextTests(PostgresFixture pg)
{
    [DockerFact]
    public async Task FullTextSearch_MatchesTitleAndMessageContent()
    {
        var user = $"u-{Guid.NewGuid():N}";
        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            var topic = new Topic { UserId = user, DefaultModelId = "m", Title = "Kubernetes ingress", CreatedAt = now, UpdatedAt = now };
            topic.Messages.Add(new Message { Role = MessageRole.User, Content = "How do I tune Postgres vacuum?", CreatedAt = now });
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var byTitle = await read.Topics.CountAsync(t => t.UserId == user &&
            t.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, "ingress")));
        var byMessage = await read.Messages.CountAsync(m =>
            m.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, "vacuum")));

        Assert.Equal(1, byTitle);
        Assert.True(byMessage >= 1);
    }

    [DockerFact]
    public async Task DeletingTopic_CascadesToMessages()
    {
        var user = $"u-{Guid.NewGuid():N}";
        Guid topicId;
        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            var topic = new Topic { UserId = user, DefaultModelId = "m", CreatedAt = now, UpdatedAt = now };
            topic.Messages.Add(new Message { Role = MessageRole.User, Content = "hi", CreatedAt = now });
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
            topicId = topic.Id;
        }

        await using (var db = pg.CreateDbContext())
        {
            await db.Topics.Where(t => t.Id == topicId).ExecuteDeleteAsync();
        }

        await using var read = pg.CreateDbContext();
        Assert.Equal(0, await read.Messages.CountAsync(m => m.TopicId == topicId));
    }
}
