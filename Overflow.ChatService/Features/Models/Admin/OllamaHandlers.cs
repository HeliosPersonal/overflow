using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Admin;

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

public record StartPullCommand(string Name) : ICommand<Result<PullDto, ChatError>>;

public class StartPullHandler(ModelPullService pulls) : IRequestHandler<StartPullCommand, Result<PullDto, ChatError>>
{
    public async Task<Result<PullDto, ChatError>> Handle(StartPullCommand request, CancellationToken cancellationToken)
    {
        var result = await pulls.StartAsync(request.Name, cancellationToken);
        return result.IsFailure
            ? result.Error
            : new PullDto(result.Value.Name, result.Value.Status, result.Value.Completed, result.Value.Total,
                result.Value.Error, result.Value.StartedAt, result.Value.UpdatedAt);
    }
}

public record ListPullsQuery : IQuery<IReadOnlyList<PullDto>>;

public class ListPullsHandler(ModelsDbContext db, TimeProvider time) : IRequestHandler<ListPullsQuery, IReadOnlyList<PullDto>>
{
    public async Task<IReadOnlyList<PullDto>> Handle(ListPullsQuery request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-24);
        var rows = await db.Pulls.AsNoTracking().Where(p => p.UpdatedAt > since).OrderByDescending(p => p.StartedAt).ToListAsync(cancellationToken);
        return [.. rows.Select(p => new PullDto(p.Name, ModelPullService.EffectiveStatus(p, now), p.Completed, p.Total, p.Error, p.StartedAt, p.UpdatedAt))];
    }
}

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
