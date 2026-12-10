using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Models.Admin;

public record OllamaModelDto(string Name, long Size, DateTime ModifiedAt);

public record PullDto(string Name, ModelPullStatus Status, long Completed, long Total, string? Error, DateTime StartedAt, DateTime UpdatedAt);

public record StartPullDto(string Name);
