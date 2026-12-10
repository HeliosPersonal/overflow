using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Commands;

public record UpdateModelCommand(string UserId, UpdateModelDto Model) : ICommand<Result<AdminModelDto, ChatError>>;

public class UpdateModelHandler(ModelCatalog catalog, IOllamaAdmin ollama, IModelSnapshotRefresh refresh)
    : IRequestHandler<UpdateModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(UpdateModelCommand request, CancellationToken cancellationToken)
    {
        var m = request.Model;
        if (m.Enabled)
        {
            var current = (await catalog.ListAsync(cancellationToken)).FirstOrDefault(x => x.Id == m.Id);
            if (current is { Enabled: false })
            {
                var installed = await InstalledModelCheck.EnsureInstalledAsync(ollama, m.Id, cancellationToken);
                if (installed.IsFailure)
                {
                    return installed.Error;
                }
            }
        }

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
