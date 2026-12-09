using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Commands;

public record StartPullCommand(string Name) : ICommand<Result<PullDto, ChatError>>;

public class StartPullHandler(ModelPullService pulls) : IRequestHandler<StartPullCommand, Result<PullDto, ChatError>>
{
    public async Task<Result<PullDto, ChatError>> Handle(StartPullCommand request, CancellationToken cancellationToken)
    {
        var result = await pulls.StartAsync(request.Name, cancellationToken);
        return result.IsFailure
            ? result.Error
            : new PullDto(result.Value.Name, result.Value.Status, result.Value.Completed, result.Value.Total,
                result.Value.Error, result.Value.StartedAt, result.Value.UpdatedAt);
    }
}
