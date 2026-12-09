using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Commands;

public record DeleteOllamaModelCommand(string Name) : ICommand<UnitResult<ChatError>>;

public class DeleteOllamaModelHandler(ModelsDbContext db, IOllamaAdmin ollama)
    : IRequestHandler<DeleteOllamaModelCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(DeleteOllamaModelCommand request, CancellationToken cancellationToken)
    {
        if (!ModelRules.IsValidId(request.Name))
        {
            return DomainErrors.ModelInvalid("Invalid model name.");
        }

        // The weights are shared by both environments: never delete what the catalog still serves.
        if (await db.Catalog.AnyAsync(m => m.Id == request.Name && m.Enabled, cancellationToken))
        {
            return DomainErrors.ModelStillEnabled;
        }

        try
        {
            await ollama.DeleteAsync(request.Name, cancellationToken);
            return UnitResult.Success<ChatError>();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return DomainErrors.OllamaUnavailable;
        }
    }
}
