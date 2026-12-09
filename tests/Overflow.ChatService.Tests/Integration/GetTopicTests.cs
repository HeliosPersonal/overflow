using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class GetTopicTests(PostgresFixture pg)
{
    private static string NewUser() => $"u-{Guid.NewGuid():N}";
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    private async Task<TopicDto> Create(string user)
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, new FakePublisher(), Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System)
            .Handle(new CreateTopicCommand(user, null), default);
        return result.Value;
    }

    [DockerFact]
    public async Task Get_ReturnsOwnTopic()
    {
        var user = NewUser();
        var topic = await Create(user);

        await using var db = pg.CreateDbContext();
        var result = await new GetTopicHandler(db).Handle(new GetTopicQuery(user, topic.Id), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(topic.Id, result.Value.Id);
        Assert.Equal(topic.DefaultModelId, result.Value.DefaultModelId);
    }

    [DockerFact]
    public async Task Get_ForeignTopic_IsNotFound()
    {
        var topic = await Create(NewUser());

        await using var db = pg.CreateDbContext();
        var result = await new GetTopicHandler(db).Handle(new GetTopicQuery(NewUser(), topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, result.Error);
    }
}
