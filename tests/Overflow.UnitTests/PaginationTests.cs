using Overflow.Common;

namespace Overflow.UnitTests;

public class PaginationTests
{
    [Fact]
    public void Defaults_ToPageOneAndFiveItems()
    {
        var request = new PaginationRequest();

        Assert.Equal(1, request.SafePage);
        Assert.Equal(5, request.CappedPageSize);
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(50, 50)]
    [InlineData(500, 50)]
    public void PageSize_IsCappedAtFifty(int requested, int expected)
    {
        Assert.Equal(expected, new PaginationRequest { PageSize = requested }.CappedPageSize);
    }
}
