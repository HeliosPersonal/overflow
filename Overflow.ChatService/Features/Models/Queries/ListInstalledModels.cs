using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Queries;

public record ListInstalledModelsQuery : IQuery<Result<IReadOnlyList<OllamaModelDto>, ChatError>>;

public class ListInstalledModelsHandler(IOllamaAdmin ollama)
    : IRequestHandler<ListInstalledModelsQuery, Result<IReadOnlyList<OllamaModelDto>, ChatError>>
{
    public async Task<Result<IReadOnlyList<OllamaModelDto>, ChatError>> Handle(ListInstalledModelsQuery request, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<OllamaModelDto> models =
                [.. (await ollama.ListInstalledAsync(cancellationToken)).OrderBy(m => m.Name).Select(m => new OllamaModelDto(m.Name, m.Size, m.ModifiedAt))];
            return Result.Success<IReadOnlyList<OllamaModelDto>, ChatError>(models);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return DomainErrors.OllamaUnavailable;
        }
    }
}
