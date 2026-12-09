using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Commands;

public record CreateModelCommand(string UserId, CreateModelDto Model) : ICommand<Result<AdminModelDto, ChatError>>;

public class CreateModelHandler(ModelCatalog catalog, IModelSnapshotRefresh refresh)
    : IRequestHandler<CreateModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(CreateModelCommand request, CancellationToken cancellationToken)
    {
        var m = request.Model;
        var result = await catalog.CreateAsync(
            new ModelInput(m.Id, m.DisplayName, m.ContextWindow, m.SupportsTools, m.Enabled, m.Visibility), request.UserId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await refresh.RefreshAsync(cancellationToken);
        return AdminModelDto.From(result.Value);
    }
}
