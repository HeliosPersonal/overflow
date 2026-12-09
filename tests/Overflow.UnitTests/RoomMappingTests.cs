using Overflow.EstimationService.Mapping;
using Overflow.EstimationService.Models;
using Overflow.EstimationService.Services;

namespace Overflow.UnitTests;

public class RoomMappingTests
{
    [Theory]
    [InlineData("[\"a\",\"b\"]", 2, "b")]
    [InlineData("[\"a\",\"b\"]", 3, null)]
    [InlineData("not json", 1, null)]
    [InlineData(null, 1, null)]
    public void GetTaskName_ResolvesRoundToTask(string? json, int round, string? expected)
    {
        Assert.Equal(expected, TaskListHelper.GetTaskName(json, round));
    }

    [Fact]
    public void SerializeTasks_TrimsAndDropsBlankEntries()
    {
        Assert.Equal("[\"x\"]", TaskListHelper.SerializeTasks([" x ", "  "]));
        Assert.Null(TaskListHelper.SerializeTasks([" "]));
    }

    private static EstimationRoom NewRoom(RoomStatus status)
    {
        var id = Guid.NewGuid();
        return new EstimationRoom
        {
            Id = id,
            Title = "Sprint",
            Status = status,
            Participants =
            [
                new EstimationParticipant { ParticipantId = "u1", UserId = "u1", DisplayName = "Ann" },
                new EstimationParticipant { ParticipantId = "u2", UserId = "u2", DisplayName = "Bob" },
            ],
            Votes =
            [
                new EstimationVote { RoundNumber = 1, ParticipantId = "u1", Value = "3" },
                new EstimationVote { RoundNumber = 1, ParticipantId = "u2", Value = "5" },
            ]
        };
    }

    [Fact]
    public void ToResponse_HidesOtherVotesBeforeReveal()
    {
        var response = RoomResponseMapper.ToResponse(NewRoom(RoomStatus.Voting), "u1", "http://x");

        Assert.Equal("3", response.Viewer.SelectedVote);
        Assert.All(response.Participants, p => Assert.Null(p.RevealedVote));
        Assert.All(response.Participants, p => Assert.True(p.HasVoted));
        Assert.False(response.RoundSummary.VotesRevealed);
        Assert.Null(response.RoundSummary.Distribution);
    }

    [Fact]
    public void ToResponse_AfterReveal_ExposesVotesAndAverage()
    {
        var room = NewRoom(RoomStatus.Revealed);
        var response = RoomResponseMapper.ToResponse(room, "u1", "http://x/");

        Assert.Equal("5", response.Participants.Single(p => p.ParticipantId == "u2").RevealedVote);
        Assert.Equal(4.0, response.RoundSummary.NumericAverage);
        Assert.Equal("4.0", response.RoundSummary.NumericAverageDisplay);
        Assert.Equal($"http://x/planning-poker/{room.Id}", response.CanonicalUrl);
    }
}
