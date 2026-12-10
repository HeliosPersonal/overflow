using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class TopicHandlersTests(PostgresFixture pg)
{
    private static string NewUser() => $"u-{Guid.NewGuid():N}";
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    private async Task<TopicDto> Create(string user, string? modelId = null, FakePublisher? publisher = null)
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, publisher ?? new FakePublisher(), Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System)
            .Handle(new CreateTopicCommand(user, modelId), default);
        return result.Value;
    }

    [DockerFact]
    public async Task Create_UsesDefaultModel_AndPublishesEvent()
    {
        var publisher = new FakePublisher();
        var topic = await Create(NewUser(), publisher: publisher);

        Assert.Equal(Topic.DefaultTitle, topic.Title);
        Assert.Equal(FakeModelRegistry.ModelA, topic.DefaultModelId);
        Assert.IsType<ChatTopicCreated>(Assert.Single(publisher.Published));
    }

    [DockerFact]
    public async Task Create_RejectsUnknownModel()
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, new FakePublisher(), Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System)
            .Handle(new CreateTopicCommand(NewUser(), "nope"), default);
        Assert.Equal(DomainErrors.UnknownModel, result.Error);
    }

    [DockerFact]
    public async Task Create_WithAdminOnlyModel_IsRejectedForNonAdmins_AndAllowedForAdmins()
    {
        await using var db = pg.CreateDbContext();
        var handler = new CreateTopicHandler(db, _models, new FakePublisher(),
            Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System);

        var denied = await handler.Handle(new CreateTopicCommand(NewUser(), FakeModelRegistry.ModelHidden), default);
        var allowed = await handler.Handle(new CreateTopicCommand(NewUser(), FakeModelRegistry.ModelHidden, IsAdmin: true), default);

        Assert.Equal("unknown_model", denied.Error.Code);
        Assert.True(allowed.IsSuccess);
    }

    [DockerFact]
    public async Task Update_DefaultModelToAdminOnlyModel_IsRejectedForNonAdmins()
    {
        var user = NewUser();
        var topic = await Create(user);
        await using var db = pg.CreateDbContext();
        var handler = new UpdateTopicHandler(db, _models, TimeProvider.System);

        var denied = await handler.Handle(new UpdateTopicCommand(user, topic.Id, null, null, FakeModelRegistry.ModelHidden), default);
        var allowed = await handler.Handle(new UpdateTopicCommand(user, topic.Id, null, null, FakeModelRegistry.ModelHidden, IsAdmin: true), default);

        Assert.Equal("unknown_model", denied.Error.Code);
        Assert.True(allowed.IsSuccess);
    }

    [DockerFact]
    public async Task Update_RenamesPinsAndChangesModel()
    {
        var user = NewUser();
        var topic = await Create(user);

        await using var db = pg.CreateDbContext();
        var result = await new UpdateTopicHandler(db, _models, TimeProvider.System).Handle(
            new UpdateTopicCommand(user, topic.Id, "  Renamed  ", true, FakeModelRegistry.ModelB), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Renamed", result.Value.Title);
        Assert.True(result.Value.IsPinned);
        Assert.Equal(FakeModelRegistry.ModelB, result.Value.DefaultModelId);
        var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal(TitleSource.User, stored.TitleSource);
        Assert.NotNull(stored.PinnedAt);
    }

    [DockerFact]
    public async Task Update_RejectsBlankTitle()
    {
        var user = NewUser();
        var topic = await Create(user);
        await using var db = pg.CreateDbContext();
        var result = await new UpdateTopicHandler(db, _models, TimeProvider.System)
            .Handle(new UpdateTopicCommand(user, topic.Id, "   ", null, null), default);
        Assert.Equal(DomainErrors.TitleInvalid, result.Error);
    }

    [DockerFact]
    public async Task ForeignTopic_IsNotFound_ForUpdateAndDelete()
    {
        var topic = await Create(NewUser());
        var stranger = NewUser();

        await using var db = pg.CreateDbContext();
        var update = await new UpdateTopicHandler(db, _models, TimeProvider.System)
            .Handle(new UpdateTopicCommand(stranger, topic.Id, "x", null, null), default);
        var delete = await new DeleteTopicHandler(db, new FakePublisher(), TimeProvider.System)
            .Handle(new DeleteTopicCommand(stranger, topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, update.Error);
        Assert.Equal(DomainErrors.TopicNotFound, delete.Error);
    }

    [DockerFact]
    public async Task Delete_RemovesTopic_AndPublishesEvent()
    {
        var user = NewUser();
        var topic = await Create(user);
        var publisher = new FakePublisher();

        await using var db = pg.CreateDbContext();
        var result = await new DeleteTopicHandler(db, publisher, TimeProvider.System)
            .Handle(new DeleteTopicCommand(user, topic.Id), default);

        Assert.True(result.IsSuccess);
        Assert.False(await db.Topics.AnyAsync(t => t.Id == topic.Id));
        Assert.IsType<ChatTopicDeleted>(Assert.Single(publisher.Published));
    }

    [DockerFact]
    public async Task List_ReturnsPinnedSeparately_AndPagesUnpinnedByCursor()
    {
        var user = NewUser();
        var pinned = await Create(user);
        var others = new List<TopicDto>();
        for (var i = 0; i < 3; i++)
        {
            others.Add(await Create(user));
            await Task.Delay(5);
        }

        await using (var db = pg.CreateDbContext())
        {
            await new UpdateTopicHandler(db, _models, TimeProvider.System)
                .Handle(new UpdateTopicCommand(user, pinned.Id, null, true, null), default);
        }

        await using var read = pg.CreateDbContext();
        var handler = new ListTopicsHandler(read);
        var page1 = await handler.Handle(new ListTopicsQuery(user, null, null, PageSize: 2), default);
        var page2 = await handler.Handle(new ListTopicsQuery(user, page1.NextCursor, null, PageSize: 2), default);

        Assert.Equal([pinned.Id], page1.Pinned.Select(t => t.Id));
        Assert.Equal([others[2].Id, others[1].Id], page1.Items.Select(t => t.Id));
        Assert.NotNull(page1.NextCursor);
        Assert.Empty(page2.Pinned);
        Assert.Equal([others[0].Id], page2.Items.Select(t => t.Id));
        Assert.Null(page2.NextCursor);
    }

    [DockerFact]
    public async Task List_CursorPaging_DoesNotSkipTopicsSharingTheSameUpdatedAt()
    {
        var user = NewUser();
        var at = DateTime.UtcNow;
        await using (var seed = pg.CreateDbContext())
        {
            for (var i = 0; i < 5; i++)
            {
                seed.Topics.Add(new Topic { UserId = user, DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = at, UpdatedAt = at });
            }

            await seed.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var handler = new ListTopicsHandler(read);
        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await handler.Handle(new ListTopicsQuery(user, cursor, null, PageSize: 2), default);
            seen.AddRange(page.Items.Select(t => t.Id));
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(5, seen.Distinct().Count());
    }

    [DockerFact]
    public async Task List_WithQuery_SearchesTitlesAndMessages_ForOwnerOnly()
    {
        var user = NewUser();
        var byTitle = await Create(user);
        var byMessage = await Create(user);
        var foreign = await Create(NewUser());

        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            (await db.Topics.SingleAsync(t => t.Id == byTitle.Id)).Title = "Terraform state locking";
            db.Messages.Add(new Message { TopicId = byMessage.Id, Role = MessageRole.User, Content = "terraform import question", CreatedAt = now });
            (await db.Topics.SingleAsync(t => t.Id == foreign.Id)).Title = "terraform elsewhere";
            await db.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var result = await new ListTopicsHandler(read).Handle(new ListTopicsQuery(user, null, "terraform"), default);

        Assert.Equal(
            new[] { byTitle.Id, byMessage.Id }.OrderBy(x => x),
            result.Items.Select(t => t.Id).OrderBy(x => x));
        Assert.Null(result.NextCursor);
    }

    [DockerFact]
    public async Task Create_EnforcesPerUserTopicCap()
    {
        var user = NewUser();
        var options = Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions { MaxTopicsPerUser = 2 });
        async Task<CSharpFunctionalExtensions.Result<TopicDto, ChatError>> CreateWith(string u)
        {
            await using var db = pg.CreateDbContext();
            return await new CreateTopicHandler(db, _models, new FakePublisher(), options, TimeProvider.System)
                .Handle(new CreateTopicCommand(u, null), default);
        }

        Assert.True((await CreateWith(user)).IsSuccess);
        Assert.True((await CreateWith(user)).IsSuccess);
        var third = await CreateWith(user);

        Assert.Equal(DomainErrors.TopicLimitReached, third.Error);
        Assert.True((await CreateWith(NewUser())).IsSuccess); // other users unaffected
    }
}
