using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Commands;

public record UpdateModelCommand(string UserId, UpdateModelDto Model) : ICommand<Result<AdminModelDto, ChatError>>;

public class UpdateModelHandler(ModelCatalog catalog, IModelSnapshotRefresh refresh)
    : IRequestHandler<UpdateModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(UpdateModelCommand request, CancellationToken cancellationToken)
    {
        var m = request.Model;
        var result = await catalog.UpdateAsync(
            m.Id, new ModelInput(m.Id, m.DisplayName, m.ContextWindow, m.SupportsTools, m.Enabled, m.Visibility),
            m.Revision, request.UserId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await refresh.RefreshAsync(cancellationToken);
        return AdminModelDto.From(result.Value);
    }
}
