using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Commands;

public record DeleteModelCommand(string ModelId) : ICommand<UnitResult<ChatError>>;

public class DeleteModelHandler(ModelCatalog catalog, IModelSnapshotRefresh refresh)
    : IRequestHandler<DeleteModelCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(DeleteModelCommand request, CancellationToken cancellationToken)
    {
        var result = await catalog.DeleteAsync(request.ModelId, cancellationToken);
        if (result.IsSuccess)
        {
            await refresh.RefreshAsync(cancellationToken);
        }

        return result;
    }
}
