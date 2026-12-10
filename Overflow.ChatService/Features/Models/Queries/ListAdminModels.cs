using CommandFlow;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Queries;

public record ListAdminModelsQuery : IQuery<IReadOnlyList<AdminModelDto>>;

public class ListAdminModelsHandler(ModelCatalog catalog) : IRequestHandler<ListAdminModelsQuery, IReadOnlyList<AdminModelDto>>
{
    public async Task<IReadOnlyList<AdminModelDto>> Handle(ListAdminModelsQuery request, CancellationToken cancellationToken) =>
        [.. (await catalog.ListAsync(cancellationToken)).Select(AdminModelDto.From)];
}
