using CommandFlow;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Llm;

namespace Overflow.ChatService.Features.Models.Queries;

public record GetModelsQuery(bool IsAdmin = false) : IQuery<IReadOnlyList<ModelDto>>;

public class GetModelsHandler(IModelRegistry models) : IRequestHandler<GetModelsQuery, IReadOnlyList<ModelDto>>
{
    public Task<IReadOnlyList<ModelDto>> Handle(GetModelsQuery request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelDto>>(models.ModelsFor(request.IsAdmin)
            .Select(m => new ModelDto(m.Id, m.DisplayName, m.Provider, m.ContextWindow, m.Id == models.DefaultModelId, m.SupportsTools))
            .ToList());
}
