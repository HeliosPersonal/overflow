using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Commands;

public record SetDefaultModelCommand(string UserId, string ModelId) : ICommand<Result<AdminModelDto, ChatError>>;

public class SetDefaultModelHandler(ModelCatalog catalog, IModelSnapshotRefresh refresh)
    : IRequestHandler<SetDefaultModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(SetDefaultModelCommand request, CancellationToken cancellationToken)
    {
        var result = await catalog.SetDefaultAsync(request.ModelId, request.UserId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await refresh.RefreshAsync(cancellationToken);
        return AdminModelDto.From(result.Value);
    }
}
