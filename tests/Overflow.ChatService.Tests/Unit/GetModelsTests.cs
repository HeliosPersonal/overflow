using Overflow.ChatService.Features.Models.Queries;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class GetModelsTests
{
    [Fact]
    public async Task ReturnsConfiguredModels_WithDefaultFlagged()
    {
        var handler = new GetModelsHandler(new FakeModelRegistry(new FakeChatClient()));

        var models = await handler.Handle(new GetModelsQuery(), default);

        Assert.Equal([FakeModelRegistry.ModelA, FakeModelRegistry.ModelB], models.Select(m => m.Id));
        Assert.Equal([true, false], models.Select(m => m.IsDefault));
        Assert.Equal([false, true], models.Select(m => m.SupportsTools));
        Assert.All(models, m => Assert.Equal(8192, m.ContextWindow));
    }
}
