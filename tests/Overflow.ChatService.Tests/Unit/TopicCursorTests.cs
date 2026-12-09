using Overflow.ChatService.Features.Topics;

namespace Overflow.ChatService.Tests.Unit;

public class TopicCursorTests
{
    [Fact]
    public void RoundTrips()
    {
        var at = new DateTime(2026, 12, 9, 10, 11, 12, DateTimeKind.Utc).AddTicks(1230);
        var id = Guid.NewGuid();
        Assert.Equal(new TopicCursor.Position(at, id), TopicCursor.Decode(TopicCursor.Encode(at, id)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("-5")]
    [InlineData("123_not-a-guid")]
    [InlineData("1_2_3")]
    public void Decode_ReturnsNullForInvalid(string? cursor)
    {
        Assert.Null(TopicCursor.Decode(cursor));
    }

    [Fact]
    public void Decode_ReturnsUtcKind()
    {
        Assert.Equal(DateTimeKind.Utc, TopicCursor.Decode(TopicCursor.Encode(DateTime.UtcNow, Guid.NewGuid()))!.Value.UpdatedAt.Kind);
    }

    [Fact]
    public void Decode_AcceptsLegacyTicksOnlyCursor()
    {
        var decoded = TopicCursor.Decode("639000000000000000");
        Assert.Equal(Guid.Empty, decoded!.Value.Id);
    }
}
