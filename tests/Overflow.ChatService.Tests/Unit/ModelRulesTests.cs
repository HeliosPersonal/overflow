using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ModelRulesTests
{
    private static ModelInput Input(string id = "qwen3:8b", string name = "Qwen", int ctx = 8192) =>
        new(id, name, ctx, SupportsTools: false, Enabled: true, ModelVisibility.All);

    [Theory]
    [InlineData("qwen3:8b")]
    [InlineData("hf.co/org/model:Q4-K-M")]
    [InlineData("a")]
    public void ValidIds_Pass(string id)
    {
        Assert.Null(ModelRules.Validate(Input(id), reserveTokens: 2048));
        Assert.True(ModelRules.IsValidId(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" qwen")]
    [InlineData("-bad")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    public void InvalidIds_Fail(string id)
    {
        Assert.Equal("model_invalid", ModelRules.Validate(Input(id), 2048)!.Code);
        Assert.False(ModelRules.IsValidId(id));
    }

    [Fact]
    public void IdLongerThan100_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(new string('a', 101)), 2048));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyDisplayName_Fails(string name) =>
        Assert.Equal("model_invalid", ModelRules.Validate(Input(name: name), 2048)!.Code);

    [Fact]
    public void DisplayNameLongerThan100_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(name: new string('x', 101)), 2048));

    [Theory]
    [InlineData(511)]
    [InlineData(2_000_001)]
    public void ContextWindowOutOfRange_Fails(int ctx) =>
        Assert.NotNull(ModelRules.Validate(Input(ctx: ctx), 100));

    [Fact]
    public void ContextWindowNotLargerThanReserve_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(ctx: 2048), reserveTokens: 2048));

    [Fact]
    public void ContextWindowLargerThanReserve_Passes() =>
        Assert.Null(ModelRules.Validate(Input(ctx: 2049), reserveTokens: 2048));
}
