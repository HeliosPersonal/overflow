using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Commands;

public record SetDefaultModelCommand(string UserId, string ModelId) : ICommand<Result<AdminModelDto, ChatError>>;

public class SetDefaultModelHandler(ModelCatalog catalog, IOllamaAdmin ollama, IModelSnapshotRefresh refresh)
    : IRequestHandler<SetDefaultModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(SetDefaultModelCommand request, CancellationToken cancellationToken)
    {
        var installed = await InstalledModelCheck.EnsureInstalledAsync(ollama, request.ModelId, cancellationToken);
        if (installed.IsFailure)
        {
            return installed.Error;
        }

        var result = await catalog.SetDefaultAsync(request.ModelId, request.UserId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await refresh.RefreshAsync(cancellationToken);
        return AdminModelDto.From(result.Value);
    }
}
