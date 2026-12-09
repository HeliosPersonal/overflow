using Overflow.ChatService.Llm;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class ModelResolutionTests
{
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    [Fact]
    public void ExplicitRequest_Wins() =>
        Assert.Equal(FakeModelRegistry.ModelB, ModelResolution.Resolve(_models, FakeModelRegistry.ModelB, FakeModelRegistry.ModelA, false));

    [Fact]
    public void WithoutRequest_UsesTheTopicDefault_WhenStillAvailable() =>
        Assert.Equal(FakeModelRegistry.ModelB, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelB, false));

    [Fact]
    public void WithoutRequest_FallsBackToTheCatalogDefault_WhenTheTopicModelIsHiddenOrGone()
    {
        Assert.Equal(_models.DefaultModelId, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelHidden, isAdmin: false));
        Assert.Equal(FakeModelRegistry.ModelHidden, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelHidden, isAdmin: true));
        Assert.Equal(_models.DefaultModelId, ModelResolution.Resolve(_models, null, "deleted-model", isAdmin: true));
    }
}
