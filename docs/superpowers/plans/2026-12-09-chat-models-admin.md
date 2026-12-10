# Chat Models Admin Page and Shared Model Catalog Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move all chat model control from `appsettings` into a new `/admin/models` page backed by a model catalog stored in one database shared by staging and production, including Ollama pull/delete management and per-model visibility.

**Architecture:** ChatService gets a second DbContext (`ModelsDbContext`) on the shared database `shared_chat_models` with tables `chat_models` and `model_pulls`. `IModelRegistry` stays synchronous but reads an in-memory snapshot that a background service refreshes every 30 s (and immediately after a local admin write); the last good snapshot survives database outages. Admin endpoints under `/chats/admin/*` (role `admin`) manage the catalog and the shared Ollama; pulls run as background tasks whose progress is persisted in `model_pulls`. The webapp adds a "Models" tab that talks to these endpoints through server actions.

**Tech Stack:** .NET (ASP.NET Core, EF Core + Npgsql, CommandFlow, CSharpFunctionalExtensions, OllamaSharp 5.5.2), Terraform, Aspire AppHost, Next.js 16 / React 19 / zod / HeroUI wrappers / Vitest.

**Spec:** `docs/superpowers/specs/2026-12-09-chat-models-admin-design.md`

## Model budget (hard rule from the project owner)

Never use Opus. Sonnet at most; Haiku wherever the task is mechanical.

| Task | Model |
|---|---|
| 1, 7, 8, 10 | Haiku |
| 2, 3, 4, 5, 6, 9 | Sonnet |

## Setup (once, before Task 1)

The spec and this plan live on `docs/chat-models-admin`. Branch the work from there:

```bash
git switch docs/chat-models-admin
git switch -c feature/chat-models-admin
```

Plain commit messages, NO AI attribution trailers. Never commit `.env` files. Do not touch the untracked `AGENTS.md` / `aspire.config.json`. Do NOT push and do NOT open a PR. Paths are relative to the repo root.

Backend test pattern: `dotnet test tests/Overflow.ChatService.Tests --filter "FullyQualifiedName~<Name>"`. `[DockerFact]` tests need Docker; **report explicitly which tests were skipped for lack of Docker.**

**Do a real red step:** write the failing test first, run it, confirm it fails for the right reason, then implement.

## Differences from the spec (decided while planning)

- Database addresses come from the Terraform-managed ConfigMap `overflow-infra-config`, not from Infisical. The shared catalog uses the ConfigMap key `ConnectionStrings__modelsDb` (ConfigMap env vars use the plain env-var provider, so the key must already match ASP.NET Core's `ConnectionStrings:modelsDb`); Infisical `CONNECTION_STRINGS__MODELS_DB` may still override it. The same database is referenced from both namespaces.
- Model ids can contain `/` and `:` (for example `hf.co/org/model:q4`), so ids are sent in the request body or query string, never as route segments.
- `GET /chats/admin/models` does not include the "installed" flag or pull status; the webapp joins the three lists (`models`, `ollama/models`, `ollama/pulls`).
- The seed section is renamed from `ChatModels` to `ChatModelsSeed` (it is only read when the catalog is empty). Deleting that section from the repo is a later follow-up, after the first seed ran in both environments.
- No readiness health check for the shared database (an outage must not take chat out of rotation).
- In tests the shared-catalog tables live in the same test database as the chat tables (they do not collide); only production uses a separate database.
- Note: `MigrateDbContextAsync` (existing helper) logs migration failures instead of crashing the service; this plan keeps that behaviour.

## File map

**Create (backend)**
- `Overflow.ChatService/Models/CatalogModel.cs` (+ `ModelVisibility`, `ModelPull`, `ModelPullStatus`)
- `Overflow.ChatService/Data/ModelsDbContext.cs`, `ModelsDesignTimeDbContextFactory.cs`, `Data/ModelsMigrations/*` (generated)
- `Overflow.ChatService/Llm/Catalog/ModelRules.cs`, `ModelCatalog.cs`, `ModelSnapshot.cs`, `ModelSnapshotLoader.cs`, `ModelSnapshotRefresher.cs`, `ModelCatalogSeeder.cs`, `CatalogRegistration.cs`
- `Overflow.ChatService/Llm/ModelResolution.cs`
- `Overflow.ChatService/Llm/Ollama/IOllamaAdmin.cs`, `OllamaAdminClient.cs`, `ModelPullService.cs`
- `Overflow.ChatService/Features/Models/Admin/*` (commands, queries, DTOs)
- `Overflow.ChatService/Controllers/AdminModelsController.cs`, `AdminOllamaController.cs`
- Tests under `tests/Overflow.ChatService.Tests/` (named in each task)

**Modify (backend)**
- `Options/ChatModelsOptions.cs`, `Llm/IModelRegistry.cs`, `Llm/ModelRegistry.cs`, `DomainErrors.cs`, `Http/ChatErrorHttpExtensions.cs`, `Program.cs`, `appsettings.json`, `appsettings.Development.json`
- `Features/Models/Queries/GetModels.cs`, `Features/Topics/Commands/CreateTopic.cs`, `UpdateTopic.cs`, `Features/Messages/Commands/SendMessage.cs`, `RegenerateMessage.cs`
- `Controllers/ModelsController.cs`, `TopicsController.cs`, `MessagesController.cs`
- `tests/.../Infrastructure/Fakes.cs`, `PostgresFixture.cs`, existing tests named in tasks

**Infra:** `terraform/data.tf`, `terraform/main.tf`, `Overflow.AppHost/AppHost.cs`

**Webapp:** `lib/types/admin-models.ts`, `lib/schemas/admin-models.ts`, `lib/chat/admin-models.ts` (+ tests), `lib/actions/admin-models-actions.ts`, `app/(main)/admin/AdminNav.tsx`, `app/(main)/admin/models/*`

**Docs:** `CLAUDE.md`

---

### Task 1: Shared catalog entities, `ModelsDbContext`, first migration, test fixture

**Files:**
- Create: `Overflow.ChatService/Models/CatalogModel.cs`, `Overflow.ChatService/Data/ModelsDbContext.cs`, `Overflow.ChatService/Data/ModelsDesignTimeDbContextFactory.cs`, generated migration
- Modify: `tests/Overflow.ChatService.Tests/Infrastructure/PostgresFixture.cs`
- Create: `tests/Overflow.ChatService.Tests/Infrastructure/ModelsTestData.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/ModelsDbTests.cs`

- [ ] **Step 1: Extend the fixture and write the failing tests**

In `PostgresFixture.cs`, add a second factory method by copying the existing `CreateDbContext()` line by line and changing `ChatDbContext` to `ModelsDbContext` in both places (the options builder generic argument and the return type), naming it `CreateModelsDbContext()`. It must pass the same argument to `UseNpgsql` as the existing method does: in tests the shared-catalog tables live in the same test database as the chat tables (the table names do not collide).

At the end of `InitializeAsync`, after the existing `await db.Database.MigrateAsync();` add:

```csharp
        await using var modelsDb = CreateModelsDbContext();
        await modelsDb.Database.MigrateAsync();
```

If this fails because both contexts share the default migrations history table, give `ModelsDbContext` its own history table (`o.MigrationsHistoryTable("__ModelsMigrationsHistory")` inside the `UseNpgsql` options lambda) in all three places that build its options (this fixture, the design-time factory, and the production registration in Task 3), then regenerate the migration; note the deviation in your report.

Create `Infrastructure/ModelsTestData.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;

namespace Overflow.ChatService.Tests.Infrastructure;

public static class ModelsTestData
{
    /// <summary>The shared-catalog tables are shared by all tests of the collection; start each test from empty tables.</summary>
    public static async Task ResetAsync(ModelsDbContext db)
    {
        await db.Catalog.ExecuteDeleteAsync();
        await db.Pulls.ExecuteDeleteAsync();
    }
}
```

Create `Integration/ModelsDbTests.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelsDbTests(PostgresFixture pg)
{
    private static CatalogModel Model(string id, bool isDefault = false) => new()
    {
        Id = id, DisplayName = id.ToUpperInvariant(), ContextWindow = 8192, IsDefault = isDefault, UpdatedAt = DateTime.UtcNow,
    };

    [DockerFact]
    public async Task CatalogModel_RoundTrips_WithVisibilityAsString()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var model = Model("m1");
        model.SupportsTools = true;
        model.Visibility = ModelVisibility.AdminsOnly;
        model.UpdatedBy = "admin-1";
        db.Catalog.Add(model);
        await db.SaveChangesAsync();

        await using var read = pg.CreateModelsDbContext();
        var saved = await read.Catalog.SingleAsync();
        Assert.Equal(("m1", "M1", 8192, true, true), (saved.Id, saved.DisplayName, saved.ContextWindow, saved.SupportsTools, saved.Enabled));
        Assert.Equal(ModelVisibility.AdminsOnly, saved.Visibility);
        Assert.Equal(1, saved.Revision);
        Assert.Equal("admin-1", saved.UpdatedBy);
    }

    [DockerFact]
    public async Task OnlyOneModelCanBeTheDefault()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(Model("a", isDefault: true), Model("b", isDefault: true));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [DockerFact]
    public async Task ManyNonDefaultModels_AreAllowed()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(Model("a", isDefault: true), Model("b"), Model("c"));

        await db.SaveChangesAsync();

        Assert.Equal(3, await db.Catalog.CountAsync());
    }

    [DockerFact]
    public async Task ModelPull_RoundTrips_WithStatusAsString()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var now = DateTime.UtcNow;
        db.Pulls.Add(new ModelPull { Name = "qwen3:8b", Status = ModelPullStatus.Running, Completed = 5, Total = 10, StartedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        await using var read = pg.CreateModelsDbContext();
        var pull = await read.Pulls.SingleAsync();
        Assert.Equal((ModelPullStatus.Running, 5L, 10L), (pull.Status, pull.Completed, pull.Total));
        var raw = await read.Database.SqlQueryRaw<string>("SELECT \"Status\" AS \"Value\" FROM model_pulls").SingleAsync();
        Assert.Equal("Running", raw);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "FullyQualifiedName~ModelsDbTests"`
Expected: build FAILS (`ModelsDbContext`, `CatalogModel`, `ModelPull` not found).

- [ ] **Step 3: Implement**

Create `Models/CatalogModel.cs`:

```csharp
namespace Overflow.ChatService.Models;

public enum ModelVisibility { All, AdminsOnly }

/// <summary>One row of the model catalog. The catalog lives in a database shared by staging and production.</summary>
public class CatalogModel
{
    /// <summary>Ollama tag, e.g. <c>qwen3:8b</c>. Immutable once created.</summary>
    public required string Id { get; set; }
    public required string DisplayName { get; set; }
    public string Provider { get; set; } = "ollama";
    public int ContextWindow { get; set; }
    public bool SupportsTools { get; set; }
    public bool Enabled { get; set; } = true;
    public ModelVisibility Visibility { get; set; } = ModelVisibility.All;
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Incremented on every change; used for optimistic concurrency.</summary>
    public int Revision { get; set; } = 1;
}

/// <summary><c>Interrupted</c> is derived (a stale <c>Running</c> row) and never stored.</summary>
public enum ModelPullStatus { Running, Completed, Failed, Interrupted }

/// <summary>Progress of an Ollama model pull, persisted so every pod and both environments can show it.</summary>
public class ModelPull
{
    public required string Name { get; set; }
    public ModelPullStatus Status { get; set; }
    public long Completed { get; set; }
    public long Total { get; set; }
    public string? Error { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
```

Create `Data/ModelsDbContext.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Data;

/// <summary>Context for the database shared by staging and production. Migrations must be additive only.</summary>
public class ModelsDbContext(DbContextOptions<ModelsDbContext> options) : DbContext(options)
{
    public DbSet<CatalogModel> Catalog => Set<CatalogModel>();
    public DbSet<ModelPull> Pulls => Set<ModelPull>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CatalogModel>(e =>
        {
            e.ToTable("chat_models");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasMaxLength(100);
            e.Property(m => m.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(m => m.Provider).HasMaxLength(32).IsRequired();
            e.Property(m => m.Visibility).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.UpdatedBy).HasMaxLength(100);
            e.Property(m => m.Revision).IsConcurrencyToken();
            // Exactly one default model: at most one row may have IsDefault = true.
            e.HasIndex(m => m.IsDefault).IsUnique().HasFilter("\"IsDefault\" = true");
        });

        modelBuilder.Entity<ModelPull>(e =>
        {
            e.ToTable("model_pulls");
            e.HasKey(p => p.Name);
            e.Property(p => p.Name).HasMaxLength(100);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(p => p.Error).HasMaxLength(500);
            // Two environments starting the same pull concurrently: the second update fails instead of running a duplicate pull.
            e.Property(p => p.UpdatedAt).IsConcurrencyToken();
        });
    }
}
```

Create `Data/ModelsDesignTimeDbContextFactory.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Overflow.ChatService.Data;

public class ModelsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ModelsDbContext>
{
    public ModelsDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ModelsDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Database=models_design;");
        return new ModelsDbContext(optionsBuilder.Options);
    }
}
```

- [ ] **Step 4: Generate the migration**

Run (repo root): `dotnet ef migrations add ModelsInit --project Overflow.ChatService --context ModelsDbContext --output-dir Data/ModelsMigrations`
Then: `grep -n "chat_models\|model_pulls\|IsDefault\|filter" Overflow.ChatService/Data/ModelsMigrations/*ModelsInit.cs`
Expected: both tables created, and a unique index on `IsDefault` with filter `"IsDefault" = true`. Also check the existing chat migrations were NOT touched: `git status --short Overflow.ChatService/Data/Migrations` prints nothing.

- [ ] **Step 5: Run tests**

Run: `dotnet build && dotnet test tests/Overflow.ChatService.Tests`
Expected: all PASS, including 4 new tests (Docker-gated: report if skipped).

- [ ] **Step 6: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add shared model catalog entities and ModelsDbContext"
```

---

### Task 2: Catalog rules and `ModelCatalog` service

**Files:**
- Create: `Overflow.ChatService/Llm/Catalog/ModelRules.cs`, `Overflow.ChatService/Llm/Catalog/ModelCatalog.cs`
- Modify: `Overflow.ChatService/DomainErrors.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/ModelRulesTests.cs`, `tests/Overflow.ChatService.Tests/Integration/ModelCatalogTests.cs`

- [ ] **Step 1: Write the failing tests**

`Unit/ModelRulesTests.cs`:

```csharp
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ModelRulesTests
{
    private static ModelInput Input(string id = "qwen3:8b", string name = "Qwen", int ctx = 8192) =>
        new(id, name, ctx, SupportsTools: false, Enabled: true, ModelVisibility.All);

    [Theory]
    [InlineData("qwen3:8b")]
    [InlineData("hf.co/org/model:Q4-K-M")]
    [InlineData("a")]
    public void ValidIds_Pass(string id)
    {
        Assert.Null(ModelRules.Validate(Input(id), reserveTokens: 2048));
        Assert.True(ModelRules.IsValidId(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" qwen")]
    [InlineData("-bad")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    public void InvalidIds_Fail(string id)
    {
        Assert.Equal("model_invalid", ModelRules.Validate(Input(id), 2048)!.Code);
        Assert.False(ModelRules.IsValidId(id));
    }

    [Fact]
    public void IdLongerThan100_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(new string('a', 101)), 2048));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyDisplayName_Fails(string name) =>
        Assert.Equal("model_invalid", ModelRules.Validate(Input(name: name), 2048)!.Code);

    [Fact]
    public void DisplayNameLongerThan100_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(name: new string('x', 101)), 2048));

    [Theory]
    [InlineData(511)]
    [InlineData(2_000_001)]
    public void ContextWindowOutOfRange_Fails(int ctx) =>
        Assert.NotNull(ModelRules.Validate(Input(ctx: ctx), 100));

    [Fact]
    public void ContextWindowNotLargerThanReserve_Fails() =>
        Assert.NotNull(ModelRules.Validate(Input(ctx: 2048), reserveTokens: 2048));

    [Fact]
    public void ContextWindowLargerThanReserve_Passes() =>
        Assert.Null(ModelRules.Validate(Input(ctx: 2049), reserveTokens: 2048));
}
```

`Integration/ModelCatalogTests.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelCatalogTests(PostgresFixture pg)
{
    private static ModelInput Input(string id, bool enabled = true, ModelVisibility v = ModelVisibility.All,
        int ctx = 8192, bool tools = false) => new(id, id.ToUpperInvariant(), ctx, tools, enabled, v);

    private static ModelCatalog Catalog(ModelsDbContext db, int reserve = 2048) => new(
        db, Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { ReserveTokens = reserve }), TimeProvider.System);

    private async Task<ModelsDbContext> FreshDb()
    {
        var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        return db;
    }

    [DockerFact]
    public async Task FirstModel_BecomesTheDefault_AndSecondDoesNot()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);

        var first = await catalog.CreateAsync(Input("a"), "admin", default);
        var second = await catalog.CreateAsync(Input("b"), "admin", default);

        Assert.True(first.Value.IsDefault);
        Assert.False(second.Value.IsDefault);
        Assert.Equal(("admin", 1), (first.Value.UpdatedBy, first.Value.Revision));
        Assert.True(second.Value.SortOrder > first.Value.SortOrder);
    }

    [DockerFact]
    public async Task FirstModel_MustBeEnabledAndVisibleToEveryone()
    {
        await using var db = await FreshDb();

        var hidden = await Catalog(db).CreateAsync(Input("a", v: ModelVisibility.AdminsOnly), "admin", default);
        var disabled = await Catalog(db).CreateAsync(Input("a", enabled: false), "admin", default);

        Assert.Equal("model_invalid", hidden.Error.Code);
        Assert.Equal("model_invalid", disabled.Error.Code);
    }

    [DockerFact]
    public async Task Create_DuplicateId_IsRejected()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var again = await catalog.CreateAsync(Input("a"), "admin", default);

        Assert.Equal("model_exists", again.Error.Code);
    }

    [DockerFact]
    public async Task Create_ContextWindowBelowReserve_IsRejected()
    {
        await using var db = await FreshDb();

        var result = await Catalog(db, reserve: 4096).CreateAsync(Input("a", ctx: 2048), "admin", default);

        Assert.Equal("model_invalid", result.Error.Code);
        Assert.Equal(0, await db.Catalog.CountAsync());
    }

    [DockerFact]
    public async Task Update_ChangesFields_BumpsRevision_AndRecordsAuthor()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var updated = await catalog.UpdateAsync("b", Input("b", tools: true, ctx: 16384, v: ModelVisibility.AdminsOnly), revision: 1, "admin-2", default);

        Assert.True(updated.IsSuccess);
        Assert.Equal((true, 16384, ModelVisibility.AdminsOnly, 2, "admin-2"),
            (updated.Value.SupportsTools, updated.Value.ContextWindow, updated.Value.Visibility, updated.Value.Revision, updated.Value.UpdatedBy));
    }

    [DockerFact]
    public async Task Update_WithStaleRevision_ReturnsConflict()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var result = await catalog.UpdateAsync("a", Input("a", tools: true), revision: 99, "admin", default);

        Assert.Equal("model_conflict", result.Error.Code);
    }

    [DockerFact]
    public async Task Update_CannotChangeId_OrTouchUnknownModel()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var renamed = await catalog.UpdateAsync("a", Input("other"), 1, "admin", default);
        var missing = await catalog.UpdateAsync("zzz", Input("zzz"), 1, "admin", default);

        Assert.Equal("model_invalid", renamed.Error.Code);
        Assert.Equal("model_not_found", missing.Error.Code);
    }

    [DockerFact]
    public async Task Update_DefaultModel_CannotBeDisabledOrHidden()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var disable = await catalog.UpdateAsync("a", Input("a", enabled: false), 1, "admin", default);
        var hide = await catalog.UpdateAsync("a", Input("a", v: ModelVisibility.AdminsOnly), 1, "admin", default);

        Assert.Equal("model_is_default", disable.Error.Code);
        Assert.Equal("model_is_default", hide.Error.Code);
    }

    [DockerFact]
    public async Task SetDefault_SwapsAtomically_AndLeavesExactlyOneDefault()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var result = await catalog.SetDefaultAsync("b", "admin", default);

        Assert.True(result.IsSuccess);
        await using var read = pg.CreateModelsDbContext();
        Assert.Equal(["b"], await read.Catalog.Where(m => m.IsDefault).Select(m => m.Id).ToListAsync());
        Assert.Equal(2, (await read.Catalog.SingleAsync(m => m.Id == "a")).Revision); // old default got a revision bump
    }

    [DockerFact]
    public async Task SetDefault_RequiresEnabledAndPublicModel()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("hidden", v: ModelVisibility.AdminsOnly), "admin", default);
        await catalog.CreateAsync(Input("off", enabled: false), "admin", default);

        Assert.Equal("model_default_invalid", (await catalog.SetDefaultAsync("hidden", "admin", default)).Error.Code);
        Assert.Equal("model_default_invalid", (await catalog.SetDefaultAsync("off", "admin", default)).Error.Code);
        Assert.Equal("model_not_found", (await catalog.SetDefaultAsync("nope", "admin", default)).Error.Code);
    }

    [DockerFact]
    public async Task Delete_RemovesNonDefault_ButNotTheDefault()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var deleteDefault = await catalog.DeleteAsync("a", default);
        var deleteOther = await catalog.DeleteAsync("b", default);
        var deleteMissing = await catalog.DeleteAsync("b", default);

        Assert.Equal("model_is_default", deleteDefault.Error.Code);
        Assert.True(deleteOther.IsSuccess);
        Assert.Equal("model_not_found", deleteMissing.Error.Code);
        Assert.Equal(["a"], await db.Catalog.Select(m => m.Id).ToListAsync());
    }

    [DockerFact]
    public async Task List_ReturnsAllModelsIncludingDisabled_InSortOrder()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b", enabled: false), "admin", default);

        var list = await catalog.ListAsync(default);

        Assert.Equal(["a", "b"], list.Select(m => m.Id));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "FullyQualifiedName~ModelRulesTests|FullyQualifiedName~ModelCatalogTests"`
Expected: build FAILS (`ModelRules`, `ModelCatalog`, `ModelInput` not found).

- [ ] **Step 3: Implement**

`DomainErrors.cs` — add next to the other errors:

```csharp
    public static readonly ChatError ModelNotFound = new(ChatErrorKind.NotFound, "model_not_found", "Model not found.");
    public static readonly ChatError ModelExists = new(ChatErrorKind.Conflict, "model_exists", "A model with this id already exists.");
    public static readonly ChatError ModelConflict = new(ChatErrorKind.Conflict, "model_conflict", "The model was changed by someone else. Reload and try again.");
    public static readonly ChatError ModelIsDefault = new(ChatErrorKind.Validation, "model_is_default", "The default model cannot be disabled, hidden or deleted. Choose another default first.");
    public static readonly ChatError ModelDefaultInvalid = new(ChatErrorKind.Validation, "model_default_invalid", "The default model must be enabled and visible to everyone.");

    public static ChatError ModelInvalid(string message) => new(ChatErrorKind.Validation, "model_invalid", message);
```

Create `Llm/Catalog/ModelRules.cs`:

```csharp
using System.Text.RegularExpressions;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm.Catalog;

public sealed record ModelInput(
    string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility);

public static partial class ModelRules
{
    public const int MinContextWindow = 512;
    public const int MaxContextWindow = 2_000_000;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>Field-level validation shared by create and update. Returns null when the input is valid.</summary>
    public static ChatError? Validate(ModelInput input, int reserveTokens)
    {
        if (!IsValidId(input.Id))
        {
            return DomainErrors.ModelInvalid("Model id may contain letters, digits and . _ : / - (1-100 characters, starting with a letter or digit).");
        }

        var name = input.DisplayName?.Trim() ?? "";
        if (name.Length is 0 or > 100)
        {
            return DomainErrors.ModelInvalid("Display name must be 1-100 characters.");
        }

        if (input.ContextWindow is < MinContextWindow or > MaxContextWindow)
        {
            return DomainErrors.ModelInvalid($"Context window must be between {MinContextWindow} and {MaxContextWindow}.");
        }

        if (input.ContextWindow <= reserveTokens)
        {
            return DomainErrors.ModelInvalid($"Context window must be larger than the reserved output budget ({reserveTokens} tokens).");
        }

        return null;
    }
}
```

Create `Llm/Catalog/ModelCatalog.cs`:

```csharp
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

/// <summary>All catalog writes and the rules around them (default model, visibility, optimistic concurrency).</summary>
public sealed class ModelCatalog(ModelsDbContext db, IOptions<ChatServiceOptions> chat, TimeProvider time)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<List<CatalogModel>> ListAsync(CancellationToken ct) =>
        db.Catalog.AsNoTracking().OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName).ToListAsync(ct);

    public async Task<Result<CatalogModel, ChatError>> CreateAsync(ModelInput input, string userId, CancellationToken ct)
    {
        if (ModelRules.Validate(input, chat.Value.ReserveTokens) is { } invalid)
        {
            return invalid;
        }

        if (await db.Catalog.AnyAsync(m => m.Id == input.Id, ct))
        {
            return DomainErrors.ModelExists;
        }

        var hasDefault = await db.Catalog.AnyAsync(m => m.IsDefault, ct);
        if (!hasDefault && (!input.Enabled || input.Visibility != ModelVisibility.All))
        {
            return DomainErrors.ModelInvalid("The first model becomes the default, so it must be enabled and visible to everyone.");
        }

        var nextOrder = (await db.Catalog.MaxAsync(m => (int?)m.SortOrder, ct) ?? -1) + 1;
        var model = new CatalogModel
        {
            Id = input.Id,
            DisplayName = input.DisplayName.Trim(),
            Provider = "ollama",
            ContextWindow = input.ContextWindow,
            SupportsTools = input.SupportsTools,
            Enabled = input.Enabled,
            Visibility = input.Visibility,
            IsDefault = !hasDefault,
            SortOrder = nextOrder,
            UpdatedBy = userId,
            UpdatedAt = Now,
        };
        db.Catalog.Add(model);
        return await SaveAsync(model, ct);
    }

    public async Task<Result<CatalogModel, ChatError>> UpdateAsync(
        string id, ModelInput input, int revision, string userId, CancellationToken ct)
    {
        if (!string.Equals(id, input.Id, StringComparison.Ordinal))
        {
            return DomainErrors.ModelInvalid("Model id cannot be changed.");
        }

        if (ModelRules.Validate(input, chat.Value.ReserveTokens) is { } invalid)
        {
            return invalid;
        }

        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (model.Revision != revision)
        {
            return DomainErrors.ModelConflict;
        }

        if (model.IsDefault && (!input.Enabled || input.Visibility != ModelVisibility.All))
        {
            return DomainErrors.ModelIsDefault;
        }

        model.DisplayName = input.DisplayName.Trim();
        model.ContextWindow = input.ContextWindow;
        model.SupportsTools = input.SupportsTools;
        model.Enabled = input.Enabled;
        model.Visibility = input.Visibility;
        Touch(model, userId);
        return await SaveAsync(model, ct);
    }

    public async Task<Result<CatalogModel, ChatError>> SetDefaultAsync(string id, string userId, CancellationToken ct)
    {
        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (!model.Enabled || model.Visibility != ModelVisibility.All)
        {
            return DomainErrors.ModelDefaultInvalid;
        }

        if (model.IsDefault)
        {
            return model;
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // The partial unique index allows one default: clear the old one first (and bump its revision).
            await db.Catalog.Where(m => m.IsDefault).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsDefault, false)
                .SetProperty(m => m.Revision, m => m.Revision + 1), ct);
            model.IsDefault = true;
            Touch(model, userId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return model;
        }
        catch (DbUpdateException)
        {
            return DomainErrors.ModelConflict;
        }
    }

    public async Task<UnitResult<ChatError>> DeleteAsync(string id, CancellationToken ct)
    {
        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (model.IsDefault)
        {
            return DomainErrors.ModelIsDefault;
        }

        db.Catalog.Remove(model);
        try
        {
            await db.SaveChangesAsync(ct);
            return UnitResult.Success<ChatError>();
        }
        catch (DbUpdateException)
        {
            return DomainErrors.ModelConflict;
        }
    }

    private void Touch(CatalogModel model, string userId)
    {
        model.Revision++;
        model.UpdatedBy = userId;
        model.UpdatedAt = Now;
    }

    private async Task<Result<CatalogModel, ChatError>> SaveAsync(CatalogModel model, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return model;
        }
        catch (DbUpdateException)
        {
            // Concurrent write (including DbUpdateConcurrencyException) or a second default racing in.
            return DomainErrors.ModelConflict;
        }
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "FullyQualifiedName~ModelRulesTests|FullyQualifiedName~ModelCatalogTests"`
Expected: PASS (catalog tests are Docker-gated: report if skipped). If the implicit conversion from `ChatError` to `Result<CatalogModel, ChatError>` does not compile as written, use `Result.Failure<CatalogModel, ChatError>(error)` — the existing handlers (`return DomainErrors.TopicNotFound;`) show the implicit form works.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add model catalog rules and service"
```

---

### Task 3: Snapshot, seed, registry rework, startup wiring

**Files:**
- Create: `Overflow.ChatService/Llm/Catalog/ModelSnapshot.cs`, `ModelSnapshotLoader.cs`, `ModelSnapshotRefresher.cs`, `ModelCatalogSeeder.cs`, `CatalogRegistration.cs`
- Modify: `Options/ChatModelsOptions.cs`, `Llm/IModelRegistry.cs`, `Llm/ModelRegistry.cs`, `Program.cs`, `appsettings.json`, `appsettings.Development.json`
- Modify tests: `tests/.../Unit/ModelRegistryTests.cs`, `Infrastructure/Fakes.cs`
- Test: `tests/.../Integration/ModelSnapshotLoaderTests.cs`, `ModelCatalogSeederTests.cs`, `tests/.../Unit/ModelSnapshotRefresherTests.cs`

- [ ] **Step 1: Write the failing tests**

`Integration/ModelSnapshotLoaderTests.cs`:

```csharp
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelSnapshotLoaderTests(PostgresFixture pg)
{
    private static CatalogModel Row(string id, bool enabled = true, bool isDefault = false,
        ModelVisibility v = ModelVisibility.All, int order = 0, bool tools = false) => new()
    {
        Id = id, DisplayName = id, ContextWindow = 8192, Enabled = enabled, IsDefault = isDefault,
        Visibility = v, SortOrder = order, SupportsTools = tools, UpdatedAt = DateTime.UtcNow,
    };

    [DockerFact]
    public async Task Load_ReturnsEnabledModelsInOrder_WithDefaultAndAdminFlag()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(
            Row("b", order: 1, v: ModelVisibility.AdminsOnly, tools: true),
            Row("a", order: 0, isDefault: true),
            Row("off", enabled: false, order: 2));
        await db.SaveChangesAsync();

        var snapshot = await new ModelSnapshotLoader(db).LoadAsync(default);

        Assert.NotNull(snapshot);
        Assert.Equal("a", snapshot.DefaultModelId);
        Assert.Equal(["a", "b"], snapshot.Models.Select(m => m.Id));
        Assert.False(snapshot.Models[0].AdminOnly);
        Assert.True(snapshot.Models[1].AdminOnly);
        Assert.True(snapshot.Models[1].SupportsTools);
    }

    [DockerFact]
    public async Task Load_WithoutAnEnabledDefault_ReturnsNull()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.Add(Row("a", enabled: false, isDefault: true));
        await db.SaveChangesAsync();

        Assert.Null(await new ModelSnapshotLoader(db).LoadAsync(default));
    }
}
```

`Integration/ModelCatalogSeederTests.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelCatalogSeederTests(PostgresFixture pg)
{
    private static ChatModelsOptions Seed() => new()
    {
        Default = "a",
        Models =
        [
            new ChatModelOptions { Id = "a", Provider = "ollama", DisplayName = "A", ContextWindow = 8192 },
            new ChatModelOptions { Id = "b", Provider = "ollama", DisplayName = "B", ContextWindow = 16384, SupportsTools = true, AdminOnly = true },
        ],
    };

    [DockerFact]
    public async Task Seed_FillsAnEmptyCatalog_WithTheConfiguredDefault()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);

        await ModelCatalogSeeder.SeedAsync(db, Seed(), TimeProvider.System, default);

        var rows = await db.Catalog.AsNoTracking().OrderBy(m => m.SortOrder).ToListAsync();
        Assert.Equal(["a", "b"], rows.Select(m => m.Id));
        Assert.Equal(["a"], rows.Where(m => m.IsDefault).Select(m => m.Id));
        Assert.Equal(Overflow.ChatService.Models.ModelVisibility.AdminsOnly, rows[1].Visibility);
        Assert.True(rows[1].SupportsTools);
        Assert.All(rows, m => Assert.Equal("seed", m.UpdatedBy));
    }

    [DockerFact]
    public async Task Seed_IsIdempotent_AndNeverOverwritesAdminChanges()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        await ModelCatalogSeeder.SeedAsync(db, Seed(), TimeProvider.System, default);
        await db.Catalog.Where(m => m.Id == "a").ExecuteUpdateAsync(s => s.SetProperty(m => m.DisplayName, "Renamed by admin"));

        await using var again = pg.CreateModelsDbContext();
        await ModelCatalogSeeder.SeedAsync(again, Seed(), TimeProvider.System, default);

        Assert.Equal(2, await again.Catalog.CountAsync());
        Assert.Equal("Renamed by admin", (await again.Catalog.AsNoTracking().SingleAsync(m => m.Id == "a")).DisplayName);
    }
}
```

`Unit/ModelSnapshotRefresherTests.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Unit;

public class ModelSnapshotRefresherTests
{
    private sealed class FakeLoader(Func<Task<ModelSnapshot?>> next) : IModelSnapshotLoader
    {
        public Task<ModelSnapshot?> LoadAsync(CancellationToken ct) => next();
    }

    private static ModelSnapshot Snapshot(string id) =>
        new([new ChatModelOptions { Id = id, Provider = "ollama", DisplayName = id, ContextWindow = 8192 }], id);

    private static (ModelSnapshotRefresher Refresher, ModelSnapshotHolder Holder, FakeLogger<ModelSnapshotRefresher> Log) Create(
        Func<Task<ModelSnapshot?>> next)
    {
        var services = new ServiceCollection().AddScoped<IModelSnapshotLoader>(_ => new FakeLoader(next)).BuildServiceProvider();
        var holder = new ModelSnapshotHolder(Snapshot("initial"));
        var log = new FakeLogger<ModelSnapshotRefresher>();
        return (new ModelSnapshotRefresher(services.GetRequiredService<IServiceScopeFactory>(), holder, log), holder, log);
    }

    [Fact]
    public async Task Refresh_ReplacesTheSnapshot()
    {
        var (refresher, holder, _) = Create(() => Task.FromResult<ModelSnapshot?>(Snapshot("new")));

        await refresher.RefreshAsync(default);

        Assert.Equal("new", holder.Current.DefaultModelId);
    }

    [Fact]
    public async Task Refresh_WhenTheDatabaseFails_KeepsTheLastGoodSnapshot_AndLogsAWarning()
    {
        var (refresher, holder, log) = Create(() => Task.FromException<ModelSnapshot?>(new InvalidOperationException("db down")));

        await refresher.RefreshAsync(default);

        Assert.Equal("initial", holder.Current.DefaultModelId);
        Assert.Contains(log.Collector.GetSnapshot(), r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    public async Task Refresh_WhenTheCatalogHasNoDefault_KeepsTheLastGoodSnapshot()
    {
        var (refresher, holder, _) = Create(() => Task.FromResult<ModelSnapshot?>(null));

        await refresher.RefreshAsync(default);

        Assert.Equal("initial", holder.Current.DefaultModelId);
    }
}
```

`Unit/ModelRegistryTests.cs` — update `Create()` and add tests. Replace the `Create()` method with (keep `using Overflow.ChatService.Llm.Catalog;`):

```csharp
    private static ChatModelsOptions Options() => new()
    {
        Default = "qwen3.5:4b",
        Models =
        [
            new ChatModelOptions { Id = "qwen3.5:4b", Provider = "ollama", DisplayName = "Qwen", ContextWindow = 32768 },
            new ChatModelOptions { Id = "llama3.2:3b", Provider = "ollama", DisplayName = "Llama", ContextWindow = 8192 },
            new ChatModelOptions { Id = "qwen3:8b", Provider = "ollama", DisplayName = "Qwen 8B", ContextWindow = 32768, SupportsTools = true },
            new ChatModelOptions { Id = "beta:1b", Provider = "ollama", DisplayName = "Beta", ContextWindow = 8192, AdminOnly = true },
        ],
    };

    private static ModelRegistry Create(ModelSnapshotHolder? holder = null) => new(
        holder ?? new ModelSnapshotHolder(ModelSnapshot.FromOptions(Options())),
        Microsoft.Extensions.Options.Options.Create(new OllamaProviderOptions { Url = "http://localhost:11434" }));
```

Add tests:

```csharp
    [Fact]
    public void FindFor_HidesAdminOnlyModelsFromNonAdmins()
    {
        using var registry = Create();

        Assert.Null(registry.FindFor("beta:1b", isAdmin: false));
        Assert.NotNull(registry.FindFor("beta:1b", isAdmin: true));
        Assert.NotNull(registry.FindFor("llama3.2:3b", isAdmin: false));
        Assert.Null(registry.FindFor("missing", isAdmin: true));
    }

    [Fact]
    public void ModelsFor_FiltersByRole()
    {
        using var registry = Create();

        Assert.DoesNotContain(registry.ModelsFor(false), m => m.Id == "beta:1b");
        Assert.Contains(registry.ModelsFor(true), m => m.Id == "beta:1b");
    }

    [Fact]
    public void Registry_FollowsTheHolder_WhenTheSnapshotChanges()
    {
        var holder = new ModelSnapshotHolder(ModelSnapshot.FromOptions(Options()));
        using var registry = Create(holder);
        Assert.Equal("qwen3.5:4b", registry.DefaultModelId);

        holder.Set(new ModelSnapshot([new ChatModelOptions { Id = "x", Provider = "ollama", DisplayName = "X", ContextWindow = 8192 }], "x"));

        Assert.Equal("x", registry.DefaultModelId);
        Assert.Null(registry.Find("llama3.2:3b"));
    }

    [Fact]
    public void GetClient_IsRebuilt_WhenSupportsToolsChanges()
    {
        var holder = new ModelSnapshotHolder(new ModelSnapshot(
            [new ChatModelOptions { Id = "m", Provider = "ollama", DisplayName = "M", ContextWindow = 8192 }], "m"));
        using var registry = Create(holder);
        Assert.Null(registry.GetClient("m").GetService<Microsoft.Extensions.AI.FunctionInvokingChatClient>());

        holder.Set(new ModelSnapshot(
            [new ChatModelOptions { Id = "m", Provider = "ollama", DisplayName = "M", ContextWindow = 8192, SupportsTools = true }], "m"));

        Assert.NotNull(registry.GetClient("m").GetService<Microsoft.Extensions.AI.FunctionInvokingChatClient>());
    }
```

Fix the existing tests in that file: every `Create()` call keeps working. Tests that built `ModelRegistry` directly from `ChatModelsOptions` (search the file for `new ModelRegistry(`) must use the helper above. `ChatModelsOptionsValidator`/budget-validator tests stay as they are.

In `Fakes.cs` (`FakeModelRegistry`): add the members below, plus a hidden model. Update the class:

```csharp
    public const string ModelHidden = "model-hidden";

    public IReadOnlyList<ChatModelOptions> Models { get; } =
    [
        new() { Id = ModelA, Provider = "ollama", DisplayName = "A", ContextWindow = 8192 },
        new() { Id = ModelB, Provider = "ollama", DisplayName = "B", ContextWindow = 8192, SupportsTools = true },
        new() { Id = ModelHidden, Provider = "ollama", DisplayName = "Hidden", ContextWindow = 8192, AdminOnly = true },
    ];

    public ChatModelOptions? FindFor(string modelId, bool isAdmin) =>
        Find(modelId) is { } m && (isAdmin || !m.AdminOnly) ? m : null;

    public IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin) =>
        isAdmin ? Models : [.. Models.Where(m => !m.AdminOnly)];
```

(`GetModelsTests` currently expects exactly `[ModelA, ModelB]`; it is fixed in Task 4 together with the handler change. Until then it may fail — that is expected and fixed there.)

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests`
Expected: build FAILS (`ModelSnapshot`, `ModelSnapshotHolder`, `IModelSnapshotLoader`, `ModelCatalogSeeder`, `ChatModelOptions.AdminOnly`, `FindFor`/`ModelsFor` not found).

- [ ] **Step 3: Implement options, snapshot, loader, refresher, seeder, registration**

`Options/ChatModelsOptions.cs`:
- change `public const string SectionName = "ChatModels";` to `public const string SectionName = "ChatModelsSeed";` and add a doc comment on the class: `/// <summary>Seed data only: read once to fill an empty shared catalog. After that the catalog database is the source of truth.</summary>`
- add to `ChatModelOptions`:

```csharp
    /// <summary>Visible to admins only (catalog visibility <c>AdminsOnly</c>).</summary>
    public bool AdminOnly { get; set; }
```

`appsettings.json` and `appsettings.Development.json`: rename the JSON key `"ChatModels"` to `"ChatModelsSeed"` (no other change).

`Llm/IModelRegistry.cs` — add:

```csharp
    /// <summary>The model if it exists, is enabled and visible to this caller; otherwise null.</summary>
    ChatModelOptions? FindFor(string modelId, bool isAdmin);
    /// <summary>Enabled models visible to this caller.</summary>
    IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin);
```

`Llm/Catalog/ModelSnapshot.cs`:

```csharp
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

/// <summary>Immutable view of the enabled catalog models plus the default model id.</summary>
public sealed record ModelSnapshot(IReadOnlyList<ChatModelOptions> Models, string DefaultModelId)
{
    public static ModelSnapshot FromOptions(ChatModelsOptions options) => new(options.Models, options.Default);
}

public sealed class ModelSnapshotHolder(ModelSnapshot initial)
{
    private volatile ModelSnapshot _current = initial;

    public ModelSnapshot Current => _current;

    public void Set(ModelSnapshot snapshot) => _current = snapshot;
}
```

`Llm/Catalog/ModelSnapshotLoader.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public interface IModelSnapshotLoader
{
    /// <summary>Returns the current catalog snapshot, or null when there is no enabled default model (keep the previous snapshot).</summary>
    Task<ModelSnapshot?> LoadAsync(CancellationToken ct);
}

public sealed class ModelSnapshotLoader(ModelsDbContext db) : IModelSnapshotLoader
{
    public async Task<ModelSnapshot?> LoadAsync(CancellationToken ct)
    {
        var rows = await db.Catalog.AsNoTracking()
            .Where(m => m.Enabled)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName)
            .ToListAsync(ct);

        var defaultModel = rows.FirstOrDefault(m => m.IsDefault);
        return defaultModel is null
            ? null
            : new ModelSnapshot([.. rows.Select(ToOptions)], defaultModel.Id);
    }

    private static ChatModelOptions ToOptions(CatalogModel m) => new()
    {
        Id = m.Id,
        Provider = m.Provider,
        DisplayName = m.DisplayName,
        ContextWindow = m.ContextWindow,
        SupportsTools = m.SupportsTools,
        AdminOnly = m.Visibility == ModelVisibility.AdminsOnly,
    };
}
```

`Llm/Catalog/ModelSnapshotRefresher.cs`:

```csharp
namespace Overflow.ChatService.Llm.Catalog;

public interface IModelSnapshotRefresh
{
    /// <summary>Reloads the snapshot now. Never throws (failures keep the last good snapshot).</summary>
    Task RefreshAsync(CancellationToken ct);
}

/// <summary>Keeps <see cref="ModelSnapshotHolder"/> in sync with the shared catalog: every 30 s and after local writes.</summary>
public sealed class ModelSnapshotRefresher(
    IServiceScopeFactory scopes,
    ModelSnapshotHolder holder,
    ILogger<ModelSnapshotRefresher> logger) : BackgroundService, IModelSnapshotRefresh
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var snapshot = await scope.ServiceProvider.GetRequiredService<IModelSnapshotLoader>().LoadAsync(ct);
            if (snapshot is not null)
            {
                holder.Set(snapshot);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not refresh the model catalog snapshot; keeping the last good one");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RefreshAsync(stoppingToken);
        }
    }
}
```

`Llm/Catalog/ModelCatalogSeeder.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public static class ModelCatalogSeeder
{
    /// <summary>Copies the configured seed models into an EMPTY catalog. Never touches a non-empty catalog.</summary>
    public static async Task SeedAsync(ModelsDbContext db, ChatModelsOptions seed, TimeProvider time, CancellationToken ct)
    {
        if (await db.Catalog.AnyAsync(ct))
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var order = 0;
        foreach (var m in seed.Models)
        {
            db.Catalog.Add(new CatalogModel
            {
                Id = m.Id,
                DisplayName = m.DisplayName,
                Provider = m.Provider,
                ContextWindow = m.ContextWindow,
                SupportsTools = m.SupportsTools,
                Enabled = true,
                Visibility = m.AdminOnly ? ModelVisibility.AdminsOnly : ModelVisibility.All,
                IsDefault = m.Id == seed.Default,
                SortOrder = order++,
                UpdatedBy = "seed",
                UpdatedAt = now,
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The other environment seeded at the same moment; the catalog is filled either way.
            db.ChangeTracker.Clear();
        }
    }
}
```

`Llm/Catalog/CatalogRegistration.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public static class CatalogRegistration
{
    public static IServiceCollection AddModelCatalog(this IServiceCollection services)
    {
        // Until the first successful load the registry serves the seed models from appsettings.
        services.AddSingleton(sp => new ModelSnapshotHolder(
            ModelSnapshot.FromOptions(sp.GetRequiredService<IOptions<ChatModelsOptions>>().Value)));
        services.AddScoped<IModelSnapshotLoader, ModelSnapshotLoader>();
        services.AddSingleton<ModelSnapshotRefresher>();
        services.AddHostedService(sp => sp.GetRequiredService<ModelSnapshotRefresher>());
        services.AddSingleton<IModelSnapshotRefresh>(sp => sp.GetRequiredService<ModelSnapshotRefresher>());
        return services;
    }

    /// <summary>Fills an empty catalog from <c>ChatModelsSeed</c>. A down database must not stop the service from starting.</summary>
    public static async Task SeedModelCatalogAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ModelCatalogSeeder");
        try
        {
            await ModelCatalogSeeder.SeedAsync(
                scope.ServiceProvider.GetRequiredService<ModelsDbContext>(),
                scope.ServiceProvider.GetRequiredService<IOptions<ChatModelsOptions>>().Value,
                scope.ServiceProvider.GetRequiredService<TimeProvider>(),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not seed the model catalog; the seed models from appsettings stay in use");
        }
    }
}
```

- [ ] **Step 4: Rework the registry**

Replace `Llm/ModelRegistry.cs` fields/constructor/properties (keep `MaxToolIterations`, `WithTools`, `CreateOptions`, `Dispose` as they are):

```csharp
using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public sealed class ModelRegistry : IModelRegistry, IDisposable
{
    public const int MaxToolIterations = 3;

    private readonly ModelSnapshotHolder _holder;
    private readonly HttpClient _ollamaHttp;
    private readonly ConcurrentDictionary<string, IChatClient> _clients = new();

    public ModelRegistry(ModelSnapshotHolder holder, IOptions<OllamaProviderOptions> ollama)
    {
        _holder = holder;
        // Deliberately NOT from IHttpClientFactory: AddServiceDefaults() attaches the standard
        // resilience handler (30 s total timeout) to factory clients, which would cut long streams.
        // Timeouts are enforced per generation by GenerationRunner instead.
        _ollamaHttp = new HttpClient
        {
            BaseAddress = new Uri(ollama.Value.Url),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public string DefaultModelId => _holder.Current.DefaultModelId;

    public IReadOnlyList<ChatModelOptions> Models => _holder.Current.Models;

    public ChatModelOptions? Find(string modelId) => Models.FirstOrDefault(m => m.Id == modelId);

    public ChatModelOptions? FindFor(string modelId, bool isAdmin) =>
        Find(modelId) is { } m && (isAdmin || !m.AdminOnly) ? m : null;

    public IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin) =>
        isAdmin ? Models : [.. Models.Where(m => !m.AdminOnly)];

    public IChatClient GetClient(string modelId)
    {
        var model = Find(modelId) ?? throw new ArgumentException($"Unknown model '{modelId}'.", nameof(modelId));
        // SupportsTools is part of the key: it decides whether the function-invocation wrapper is applied.
        return _clients.GetOrAdd($"{model.Id}|{model.SupportsTools}", _ => model.Provider switch
        {
            ChatProviders.Ollama => WithTools(new OllamaApiClient(_ollamaHttp, model.Id), model),
            _ => throw new InvalidOperationException($"Unsupported provider '{model.Provider}'."),
        });
    }

    // WithTools, CreateOptions and Dispose stay exactly as they are today.
}
```

- [ ] **Step 5: Wire the service**

In `Program.cs` (add `using Overflow.ChatService.Llm.Catalog;`):

- after `builder.Services.AddWebSearch();` add `builder.Services.AddModelCatalog();`
- right after the `AddDbContext<ChatDbContext>(...)` block add the registration of the second context. Read the address of the shared catalog database exactly the way the existing line that defines `connString` reads the chat database's address, but for the name `modelsDb` (copy that line, change the name `chatDb` to `modelsDb` and the variable to `modelsDbUrl`), then:

```csharp
builder.Services.AddDbContext<ModelsDbContext>(o => o.UseNpgsql(modelsDbUrl));
```

- after `await app.MigrateDbContextAsync<ChatDbContext>();` add:

```csharp
await app.MigrateDbContextAsync<ModelsDbContext>();
await app.SeedModelCatalogAsync();
```

`appsettings.json` gets no address for the shared database: locally it comes from AppHost (Task 7), in the cluster from the Terraform ConfigMap.

- [ ] **Step 6: Run tests**

Run: `dotnet build && dotnet test tests/Overflow.ChatService.Tests`
Expected: new tests PASS (Docker-gated: report if skipped). `GetModelsTests` may now fail because the fake registry has a third (hidden) model — it is fixed in Task 4; list it in your report if it is the only failure.

- [ ] **Step 7: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): serve models from a refreshed catalog snapshot and seed the shared catalog"
```

---

### Task 4: Visibility and admin awareness in the chat path

**Files:**
- Create: `Overflow.ChatService/Llm/ModelResolution.cs`
- Modify: `Features/Models/Queries/GetModels.cs`, `Features/Topics/Commands/CreateTopic.cs`, `UpdateTopic.cs`, `Features/Messages/Commands/SendMessage.cs`, `RegenerateMessage.cs`, `Controllers/ModelsController.cs`, `TopicsController.cs`, `MessagesController.cs`
- Modify tests: `Unit/GetModelsTests.cs`, `Integration/TopicHandlersTests.cs`, `Integration/SendAndRegenerateTests.cs`
- Test: `tests/.../Unit/ModelResolutionTests.cs`

- [ ] **Step 1: Write the failing tests**

`Unit/ModelResolutionTests.cs`:

```csharp
using Overflow.ChatService.Llm;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class ModelResolutionTests
{
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    [Fact]
    public void ExplicitRequest_Wins() =>
        Assert.Equal(FakeModelRegistry.ModelB, ModelResolution.Resolve(_models, FakeModelRegistry.ModelB, FakeModelRegistry.ModelA, false));

    [Fact]
    public void WithoutRequest_UsesTheTopicDefault_WhenStillAvailable() =>
        Assert.Equal(FakeModelRegistry.ModelB, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelB, false));

    [Fact]
    public void WithoutRequest_FallsBackToTheCatalogDefault_WhenTheTopicModelIsHiddenOrGone()
    {
        Assert.Equal(_models.DefaultModelId, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelHidden, isAdmin: false));
        Assert.Equal(FakeModelRegistry.ModelHidden, ModelResolution.Resolve(_models, null, FakeModelRegistry.ModelHidden, isAdmin: true));
        Assert.Equal(_models.DefaultModelId, ModelResolution.Resolve(_models, null, "deleted-model", isAdmin: true));
    }
}
```

`Unit/GetModelsTests.cs` — replace the body so it covers both roles:

```csharp
    [Fact]
    public async Task NonAdmin_SeesOnlyPublicModels_WithDefaultFlagged()
    {
        var handler = new GetModelsHandler(new FakeModelRegistry(new FakeChatClient()));

        var models = await handler.Handle(new GetModelsQuery(), default);

        Assert.Equal([FakeModelRegistry.ModelA, FakeModelRegistry.ModelB], models.Select(m => m.Id));
        Assert.Equal([true, false], models.Select(m => m.IsDefault));
        Assert.Equal([false, true], models.Select(m => m.SupportsTools));
        Assert.All(models, m => Assert.Equal(8192, m.ContextWindow));
    }

    [Fact]
    public async Task Admin_AlsoSeesAdminOnlyModels()
    {
        var handler = new GetModelsHandler(new FakeModelRegistry(new FakeChatClient()));

        var models = await handler.Handle(new GetModelsQuery(IsAdmin: true), default);

        Assert.Equal([FakeModelRegistry.ModelA, FakeModelRegistry.ModelB, FakeModelRegistry.ModelHidden], models.Select(m => m.Id));
    }
```

`Integration/TopicHandlersTests.cs` — look at how the existing helper `Create(...)` builds `CreateTopicHandler` and how the update tests build `UpdateTopicHandler`, then add these tests following that exact construction pattern:

```csharp
    [DockerFact]
    public async Task Create_WithAdminOnlyModel_IsRejectedForNonAdmins_AndAllowedForAdmins()
    {
        await using var db = pg.CreateDbContext();
        var handler = new CreateTopicHandler(db, _models, new FakePublisher(),
            Microsoft.Extensions.Options.Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System);

        var denied = await handler.Handle(new CreateTopicCommand(NewUser(), FakeModelRegistry.ModelHidden), default);
        var allowed = await handler.Handle(new CreateTopicCommand(NewUser(), FakeModelRegistry.ModelHidden, IsAdmin: true), default);

        Assert.Equal("unknown_model", denied.Error.Code);
        Assert.True(allowed.IsSuccess);
    }

    [DockerFact]
    public async Task Update_DefaultModelToAdminOnlyModel_IsRejectedForNonAdmins()
    {
        var user = NewUser();
        var topic = await Create(user);
        await using var db = pg.CreateDbContext();
        var handler = new UpdateTopicHandler(db, _models, TimeProvider.System);

        var denied = await handler.Handle(new UpdateTopicCommand(user, topic.Id, null, null, FakeModelRegistry.ModelHidden), default);
        var allowed = await handler.Handle(new UpdateTopicCommand(user, topic.Id, null, null, FakeModelRegistry.ModelHidden, IsAdmin: true), default);

        Assert.Equal("unknown_model", denied.Error.Code);
        Assert.True(allowed.IsSuccess);
    }
```

`Integration/SendAndRegenerateTests.cs` — add (uses the existing `Send(db)`, `Regen(db)`, `SeedTopic`, `Drain` helpers):

```csharp
    [DockerFact]
    public async Task Send_AdminOnlyModel_IsRejectedForNonAdmins_AndAllowedForAdmins()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var denied = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", FakeModelRegistry.ModelHidden), default);
        Assert.Equal("unknown_model", denied.Error.Code);
        Assert.Equal(0, _limiter.Calls);

        var allowed = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", FakeModelRegistry.ModelHidden, IsAdmin: true), default);
        Assert.True(allowed.IsSuccess);
        await Drain(allowed.Value);
    }

    [DockerFact]
    public async Task Send_WhenTheTopicModelIsNoLongerAvailable_FallsBackToTheCatalogDefault()
    {
        var topic = await SeedTopic();
        await using (var setup = pg.CreateDbContext())
        {
            await setup.Topics.Where(t => t.Id == topic.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.DefaultModelId, FakeModelRegistry.ModelHidden));
        }

        await using var db = pg.CreateDbContext();
        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", null), default);
        await Drain(result.Value);

        await using var read = pg.CreateDbContext();
        Assert.Equal(FakeModelRegistry.ModelA, (await read.Topics.SingleAsync(t => t.Id == topic.Id)).DefaultModelId);
    }

    [DockerFact]
    public async Task Regenerate_AdminOnlyModel_IsRejectedForNonAdmins()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();
        var sent = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", null), default);
        await Drain(sent.Value);
        var userId = (await db.Messages.AsNoTracking().SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.User)).Id;

        var denied = await Regen(db).Handle(new RegenerateMessageCommand(topic.UserId, topic.Id, userId, FakeModelRegistry.ModelHidden), default);

        Assert.Equal("unknown_model", denied.Error.Code);
    }
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests`
Expected: build FAILS (`ModelResolution`, `IsAdmin` parameters not found).

- [ ] **Step 3: Implement**

Create `Llm/ModelResolution.cs`:

```csharp
namespace Overflow.ChatService.Llm;

public static class ModelResolution
{
    /// <summary>
    /// The model for a request: the explicit one, else the topic's default if it is still available to this
    /// caller (it may have been disabled, hidden or deleted since), else the catalog default.
    /// </summary>
    public static string Resolve(IModelRegistry models, string? requested, string topicDefault, bool isAdmin) =>
        requested ?? (models.FindFor(topicDefault, isAdmin) is not null ? topicDefault : models.DefaultModelId);
}
```

`Features/Models/Queries/GetModels.cs`:

```csharp
public record GetModelsQuery(bool IsAdmin = false) : IQuery<IReadOnlyList<ModelDto>>;

public class GetModelsHandler(IModelRegistry models) : IRequestHandler<GetModelsQuery, IReadOnlyList<ModelDto>>
{
    public Task<IReadOnlyList<ModelDto>> Handle(GetModelsQuery request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelDto>>(models.ModelsFor(request.IsAdmin)
            .Select(m => new ModelDto(m.Id, m.DisplayName, m.Provider, m.ContextWindow, m.Id == models.DefaultModelId, m.SupportsTools))
            .ToList());
}
```

`CreateTopic.cs`: record becomes `CreateTopicCommand(string UserId, string? ModelId, bool IsAdmin = false)`; replace `models.Find(modelId) is null` with `models.FindFor(modelId, request.IsAdmin) is null`.

`UpdateTopic.cs`: record gets a trailing `bool IsAdmin = false`; replace `models.Find(request.DefaultModelId) is null` with `models.FindFor(request.DefaultModelId, request.IsAdmin) is null`.

`SendMessage.cs` and `RegenerateMessage.cs`: add a trailing `bool IsAdmin = false` to each command record (after `WebSearch`), and replace

```csharp
        var modelId = request.ModelId ?? topic.DefaultModelId;
        var model = models.Find(modelId);
```

with

```csharp
        var modelId = ModelResolution.Resolve(models, request.ModelId, topic.DefaultModelId, request.IsAdmin);
        var model = models.FindFor(modelId, request.IsAdmin);
```

Controllers pass the caller's role (`User.IsInRole("admin")`):
- `ModelsController`: `new GetModelsQuery(User.IsInRole("admin"))`
- `TopicsController`: `CreateTopicCommand(User.GetRequiredUserId(), dto.ModelId, User.IsInRole("admin"))`; in `Update` append `User.IsInRole("admin")` as the last constructor argument of `UpdateTopicCommand`
- `MessagesController`: append `User.IsInRole("admin")` as the last argument of `SendMessageCommand` and `RegenerateMessageCommand`

- [ ] **Step 4: Run tests**

Run: `dotnet build && dotnet test tests/Overflow.ChatService.Tests`
Expected: all PASS (report Docker-skipped tests). `GetModelsTests`, which failed after Task 3, now passes.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): hide admin-only and disabled models from regular users"
```

---

### Task 5: Admin catalog API

**Files:**
- Create: `Overflow.ChatService/Features/Models/Admin/AdminModelDtos.cs`, `ListAdminModels.cs`, `CreateModel.cs`, `UpdateModel.cs`, `SetDefaultModel.cs`, `DeleteModel.cs`
- Create: `Overflow.ChatService/Controllers/AdminModelsController.cs`
- Modify: `Overflow.ChatService/Llm/Catalog/CatalogRegistration.cs`
- Modify: `tests/.../Infrastructure/Fakes.cs`
- Test: `tests/.../Integration/AdminModelHandlersTests.cs`, `tests/.../Unit/AdminControllersAuthorizationTests.cs`

- [ ] **Step 1: Write the failing tests**

Add to `Fakes.cs`:

```csharp
public sealed class FakeSnapshotRefresh : Overflow.ChatService.Llm.Catalog.IModelSnapshotRefresh
{
    public int Calls { get; private set; }

    public Task RefreshAsync(CancellationToken ct)
    {
        Calls++;
        return Task.CompletedTask;
    }
}
```

`Unit/AdminControllersAuthorizationTests.cs`:

```csharp
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Overflow.ChatService.Controllers;

namespace Overflow.ChatService.Tests.Unit;

/// <summary>Authorization is per controller here (no default-deny fallback), so a missing attribute would expose the admin API.</summary>
public class AdminControllersAuthorizationTests
{
    [Theory]
    [InlineData(typeof(AdminModelsController))]
    public void AdminControllers_RequireTheAdminRole_AndAFullAccount(Type controller)
    {
        var authorize = controller.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorize);
        Assert.Equal("admin", authorize.Roles);
        Assert.Equal(ChatPolicies.FullAccount, authorize.Policy);
    }
}
```

`Integration/AdminModelHandlersTests.cs`:

```csharp
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class AdminModelHandlersTests(PostgresFixture pg)
{
    private readonly FakeSnapshotRefresh _refresh = new();

    private static ModelCatalog Catalog(ModelsDbContext db) => new(
        db, Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions()), TimeProvider.System);

    private async Task<ModelsDbContext> FreshDb()
    {
        var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        return db;
    }

    private static CreateModelCommand Create(string id, bool enabled = true) =>
        new("admin-1", new CreateModelDto(id, id.ToUpperInvariant(), 8192, false, enabled, ModelVisibility.All));

    [DockerFact]
    public async Task Create_ReturnsTheDto_AndRefreshesTheSnapshot()
    {
        await using var db = await FreshDb();

        var result = await new CreateModelHandler(Catalog(db), _refresh).Handle(Create("a"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(("a", true, 1, "admin-1"), (result.Value.Id, result.Value.IsDefault, result.Value.Revision, result.Value.UpdatedBy));
        Assert.Equal(1, _refresh.Calls);
    }

    [DockerFact]
    public async Task FailedWrites_DoNotRefreshTheSnapshot()
    {
        await using var db = await FreshDb();
        var handler = new CreateModelHandler(Catalog(db), _refresh);
        await handler.Handle(Create("a"), default);

        var duplicate = await handler.Handle(Create("a"), default);

        Assert.Equal("model_exists", duplicate.Error.Code);
        Assert.Equal(1, _refresh.Calls);
    }

    [DockerFact]
    public async Task Update_SetDefault_Delete_AndList_Work_EndToEnd()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b"), default);

        var update = await new UpdateModelHandler(catalog, _refresh).Handle(
            new UpdateModelCommand("admin-2", new UpdateModelDto("b", "Better B", 16384, true, true, ModelVisibility.All, Revision: 1)), default);
        var setDefault = await new SetDefaultModelHandler(catalog, _refresh).Handle(new SetDefaultModelCommand("admin-2", "b"), default);
        var deleteDefault = await new DeleteModelHandler(catalog, _refresh).Handle(new DeleteModelCommand("b"), default);
        var deleteOld = await new DeleteModelHandler(catalog, _refresh).Handle(new DeleteModelCommand("a"), default);
        var list = await new ListAdminModelsHandler(catalog).Handle(new ListAdminModelsQuery(), default);

        Assert.True(update.IsSuccess);
        Assert.Equal(("Better B", true, 2), (update.Value.DisplayName, update.Value.SupportsTools, update.Value.Revision));
        Assert.True(setDefault.Value.IsDefault);
        Assert.Equal("model_is_default", deleteDefault.Error.Code);
        Assert.True(deleteOld.IsSuccess);
        Assert.Equal(["b"], list.Select(m => m.Id));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "FullyQualifiedName~AdminModelHandlersTests|FullyQualifiedName~AdminControllersAuthorizationTests"`
Expected: build FAILS (types not found).

- [ ] **Step 3: Implement**

`Features/Models/Admin/AdminModelDtos.cs`:

```csharp
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Models.Admin;

public record AdminModelDto(
    string Id, string DisplayName, string Provider, int ContextWindow, bool SupportsTools, bool Enabled,
    ModelVisibility Visibility, bool IsDefault, int SortOrder, int Revision, string? UpdatedBy, DateTime UpdatedAt)
{
    public static AdminModelDto From(CatalogModel m) => new(
        m.Id, m.DisplayName, m.Provider, m.ContextWindow, m.SupportsTools, m.Enabled,
        m.Visibility, m.IsDefault, m.SortOrder, m.Revision, m.UpdatedBy, m.UpdatedAt);
}

public record CreateModelDto(string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility);

/// <summary>The id travels in the body: model ids may contain '/' and ':' and cannot be route segments.</summary>
public record UpdateModelDto(string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility, int Revision);

public record SetDefaultModelDto(string Id);
```

`ListAdminModels.cs`:

```csharp
using CommandFlow;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Admin;

public record ListAdminModelsQuery : IQuery<IReadOnlyList<AdminModelDto>>;

public class ListAdminModelsHandler(ModelCatalog catalog) : IRequestHandler<ListAdminModelsQuery, IReadOnlyList<AdminModelDto>>
{
    public async Task<IReadOnlyList<AdminModelDto>> Handle(ListAdminModelsQuery request, CancellationToken cancellationToken) =>
        [.. (await catalog.ListAsync(cancellationToken)).Select(AdminModelDto.From)];
}
```

`CreateModel.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Admin;

public record CreateModelCommand(string UserId, CreateModelDto Model) : ICommand<Result<AdminModelDto, ChatError>>;

public class CreateModelHandler(ModelCatalog catalog, IModelSnapshotRefresh refresh)
    : IRequestHandler<CreateModelCommand, Result<AdminModelDto, ChatError>>
{
    public async Task<Result<AdminModelDto, ChatError>> Handle(CreateModelCommand request, CancellationToken cancellationToken)
    {
        var m = request.Model;
        var result = await catalog.CreateAsync(
            new ModelInput(m.Id, m.DisplayName, m.ContextWindow, m.SupportsTools, m.Enabled, m.Visibility), request.UserId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await refresh.RefreshAsync(cancellationToken);
        return AdminModelDto.From(result.Value);
    }
}
```

`UpdateModel.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Admin;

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
```

`SetDefaultModel.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Admin;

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
```

`DeleteModel.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Features.Models.Admin;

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
```

`Controllers/AdminModelsController.cs`:

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

/// <summary>Catalog management. The catalog is shared by staging and production, so every write affects both.</summary>
[ApiController]
[Route("chats/admin/models")]
[Authorize(Roles = "admin", Policy = ChatPolicies.FullAccount)]
public class AdminModelsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> List(CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListAdminModelsQuery(), ct));

    [HttpPost]
    public async Task<IResult> Create(CreateModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new CreateModelCommand(User.GetRequiredUserId(), dto), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut]
    public async Task<IResult> Update(UpdateModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new UpdateModelCommand(User.GetRequiredUserId(), dto), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut("default")]
    public async Task<IResult> SetDefault(SetDefaultModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new SetDefaultModelCommand(User.GetRequiredUserId(), dto.Id), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>The id is a query parameter because model ids contain '/' and ':'.</summary>
    [HttpDelete]
    public async Task<IResult> Delete([FromQuery] string id, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteModelCommand(id), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
```

`CatalogRegistration.AddModelCatalog()` — add before `return services;`:

```csharp
        services.AddScoped<ModelCatalog>();
```

- [ ] **Step 4: Run tests**

Run: `dotnet build && dotnet test tests/Overflow.ChatService.Tests`
Expected: all PASS (report Docker-skipped tests). If CommandFlow rejects `UnitResult<ChatError>` as a command response type, use `Result<bool, ChatError>` for `DeleteModelCommand` and adapt the controller and test; note the deviation in your report.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add admin API for the model catalog"
```

---

### Task 6: Ollama management (list, pull with persisted progress, delete)

**Files:**
- Create: `Overflow.ChatService/Llm/Ollama/IOllamaAdmin.cs`, `OllamaAdminClient.cs`, `ModelPullService.cs`
- Create: `Overflow.ChatService/Features/Models/Admin/OllamaDtos.cs`, `OllamaHandlers.cs`
- Create: `Overflow.ChatService/Controllers/AdminOllamaController.cs`
- Modify: `DomainErrors.cs`, `Http/ChatErrorHttpExtensions.cs`, `Llm/Catalog/CatalogRegistration.cs`
- Modify tests: `Infrastructure/Fakes.cs`, `Unit/ChatErrorHttpTests.cs`, `Unit/AdminControllersAuthorizationTests.cs`
- Test: `tests/.../Integration/ModelPullServiceTests.cs`, `tests/.../Integration/OllamaHandlersTests.cs`

- [ ] **Step 1: Write the failing tests**

Add to `Fakes.cs` (imports `Overflow.ChatService.Llm.Ollama`, `System.Runtime.CompilerServices`):

```csharp
public sealed class FakeOllamaAdmin : IOllamaAdmin
{
    public List<OllamaModelInfo> Installed { get; set; } = [];
    public bool ThrowOnList { get; set; }
    public bool ThrowOnPull { get; set; }
    public List<string> Deleted { get; } = [];
    public List<PullProgress> Progress { get; set; } = [new("pulling manifest", 0, 0), new("downloading", 50, 100), new("success", 100, 100)];

    /// <summary>Awaited inside the pull stream (lets tests keep a pull "running").</summary>
    public Func<CancellationToken, Task>? OnPull { get; set; }

    public Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct) =>
        ThrowOnList ? throw new HttpRequestException("ollama down") : Task.FromResult<IReadOnlyList<OllamaModelInfo>>(Installed);

    public async IAsyncEnumerable<PullProgress> PullAsync(string name, [EnumeratorCancellation] CancellationToken ct)
    {
        if (OnPull is not null)
        {
            await OnPull(ct);
        }

        if (ThrowOnPull)
        {
            throw new HttpRequestException("pull failed");
        }

        foreach (var p in Progress)
        {
            yield return p;
        }
    }

    public Task DeleteAsync(string name, CancellationToken ct)
    {
        Deleted.Add(name);
        return Task.CompletedTask;
    }
}

public sealed class FakeHostLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
{
    private readonly CancellationTokenSource _stopping = new();
    public CancellationToken ApplicationStarted => CancellationToken.None;
    public CancellationToken ApplicationStopping => _stopping.Token;
    public CancellationToken ApplicationStopped => CancellationToken.None;
    public void StopApplication() => _stopping.Cancel();
}
```

Add to `Unit/ChatErrorHttpTests.cs`:

```csharp
    [Fact]
    public async Task Unavailable_Maps503()
    {
        Assert.Equal(503, (await Execute(DomainErrors.OllamaUnavailable)).Response.StatusCode);
    }
```

Add to `Unit/AdminControllersAuthorizationTests.cs` — extend the `InlineData` list with `[InlineData(typeof(AdminOllamaController))]`.

`Integration/ModelPullServiceTests.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelPullServiceTests(PostgresFixture pg)
{
    private (ModelPullService Service, FakeOllamaAdmin Ollama) Create()
    {
        var ollama = new FakeOllamaAdmin();
        // Each scope gets its own context against the fixture's database; the container disposes it with the scope.
        var services = new ServiceCollection()
            .AddScoped<ModelsDbContext>(_ => pg.CreateModelsDbContext())
            .BuildServiceProvider();
        var service = new ModelPullService(
            services.GetRequiredService<IServiceScopeFactory>(), ollama, TimeProvider.System,
            new FakeHostLifetime(), new FakeLogger<ModelPullService>());
        return (service, ollama);
    }

    private async Task Reset()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
    }

    [DockerFact]
    public async Task Pull_RunsInTheBackground_AndEndsCompleted()
    {
        await Reset();
        var (service, _) = Create();

        var started = await service.StartAsync("qwen3:8b", default);
        await service.RunOf("qwen3:8b")!;

        Assert.True(started.IsSuccess);
        await using var db = pg.CreateModelsDbContext();
        var pull = await db.Pulls.AsNoTracking().SingleAsync(p => p.Name == "qwen3:8b");
        Assert.Equal((ModelPullStatus.Completed, 100L, 100L), (pull.Status, pull.Completed, pull.Total));
        Assert.Null(pull.Error);
    }

    [DockerFact]
    public async Task Pull_Failure_IsStoredAsFailed_WithASafeMessage()
    {
        await Reset();
        var (service, ollama) = Create();
        ollama.ThrowOnPull = true;

        await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        await using var db = pg.CreateModelsDbContext();
        var pull = await db.Pulls.AsNoTracking().SingleAsync();
        Assert.Equal(ModelPullStatus.Failed, pull.Status);
        Assert.DoesNotContain("ollama down", pull.Error);
        Assert.False(string.IsNullOrWhiteSpace(pull.Error));
    }

    [DockerFact]
    public async Task SecondPull_OfTheSameModel_WhileRunning_IsRejected()
    {
        await Reset();
        var (service, ollama) = Create();
        var release = new TaskCompletionSource();
        ollama.OnPull = _ => release.Task;

        var first = await service.StartAsync("slow:1", default);
        var second = await service.StartAsync("slow:1", default);
        release.SetResult();
        await service.RunOf("slow:1")!;

        Assert.True(first.IsSuccess);
        Assert.Equal("pull_in_progress", second.Error.Code);
    }

    [DockerFact]
    public async Task AFinishedPull_CanBeStartedAgain()
    {
        await Reset();
        var (service, _) = Create();
        await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        var again = await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        Assert.True(again.IsSuccess);
    }

    [DockerFact]
    public async Task InvalidName_IsRejected_AndNothingIsStored()
    {
        await Reset();
        var (service, _) = Create();

        var result = await service.StartAsync("bad name;", default);

        Assert.Equal("model_invalid", result.Error.Code);
        await using var db = pg.CreateModelsDbContext();
        Assert.Equal(0, await db.Pulls.CountAsync());
    }

    [Fact]
    public void AStaleRunningPull_IsReportedAsInterrupted()
    {
        var now = DateTime.UtcNow;
        var fresh = new ModelPull { Name = "a", Status = ModelPullStatus.Running, UpdatedAt = now.AddSeconds(-30) };
        var stale = new ModelPull { Name = "b", Status = ModelPullStatus.Running, UpdatedAt = now - ModelPullService.StaleAfter - TimeSpan.FromSeconds(1) };
        var done = new ModelPull { Name = "c", Status = ModelPullStatus.Completed, UpdatedAt = now.AddDays(-1) };

        Assert.Equal(ModelPullStatus.Running, ModelPullService.EffectiveStatus(fresh, now));
        Assert.Equal(ModelPullStatus.Interrupted, ModelPullService.EffectiveStatus(stale, now));
        Assert.Equal(ModelPullStatus.Completed, ModelPullService.EffectiveStatus(done, now));
    }

    [DockerFact]
    public async Task AnInterruptedPull_CanBeRestarted()
    {
        await Reset();
        await using (var db = pg.CreateModelsDbContext())
        {
            var old = DateTime.UtcNow - ModelPullService.StaleAfter - TimeSpan.FromMinutes(1);
            db.Pulls.Add(new ModelPull { Name = "m:1", Status = ModelPullStatus.Running, StartedAt = old, UpdatedAt = old });
            await db.SaveChangesAsync();
        }

        var (service, _) = Create();
        var result = await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        Assert.True(result.IsSuccess);
    }
}
```

`Integration/OllamaHandlersTests.cs`:

```csharp
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class OllamaHandlersTests(PostgresFixture pg)
{
    [DockerFact]
    public async Task ListInstalled_MapsTheOllamaModels()
    {
        var ollama = new FakeOllamaAdmin { Installed = [new OllamaModelInfo("qwen3:8b", 5_000_000_000, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))] };

        var result = await new ListInstalledModelsHandler(ollama).Handle(new ListInstalledModelsQuery(), default);

        var m = Assert.Single(result.Value);
        Assert.Equal(("qwen3:8b", 5_000_000_000), (m.Name, m.Size));
    }

    [DockerFact]
    public async Task ListInstalled_WhenOllamaIsDown_ReturnsUnavailable()
    {
        var result = await new ListInstalledModelsHandler(new FakeOllamaAdmin { ThrowOnList = true }).Handle(new ListInstalledModelsQuery(), default);

        Assert.Equal("ollama_unavailable", result.Error.Code);
    }

    [DockerFact]
    public async Task DeleteWeights_IsRefused_WhileTheModelIsEnabledInTheCatalog()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.Add(new CatalogModel { Id = "live:1", DisplayName = "Live", ContextWindow = 8192, Enabled = true, IsDefault = true, UpdatedAt = DateTime.UtcNow });
        db.Catalog.Add(new CatalogModel { Id = "off:1", DisplayName = "Off", ContextWindow = 8192, Enabled = false, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var ollama = new FakeOllamaAdmin();
        var handler = new DeleteOllamaModelHandler(db, ollama);

        var refused = await handler.Handle(new DeleteOllamaModelCommand("live:1"), default);
        var allowedDisabled = await handler.Handle(new DeleteOllamaModelCommand("off:1"), default);
        var allowedUnknown = await handler.Handle(new DeleteOllamaModelCommand("not-in-catalog:1"), default);

        Assert.Equal("model_enabled", refused.Error.Code);
        Assert.True(allowedDisabled.IsSuccess);
        Assert.True(allowedUnknown.IsSuccess);
        Assert.Equal(["off:1", "not-in-catalog:1"], ollama.Deleted);
    }

    [DockerFact]
    public async Task DeleteWeights_RejectsInvalidNames()
    {
        await using var db = pg.CreateModelsDbContext();
        var ollama = new FakeOllamaAdmin();

        var result = await new DeleteOllamaModelHandler(db, ollama).Handle(new DeleteOllamaModelCommand("bad name;"), default);

        Assert.Equal("model_invalid", result.Error.Code);
        Assert.Empty(ollama.Deleted);
    }

    [DockerFact]
    public async Task ListPulls_ReturnsRecentPulls_WithTheEffectiveStatus()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var now = DateTime.UtcNow;
        db.Pulls.Add(new ModelPull { Name = "fresh:1", Status = ModelPullStatus.Running, StartedAt = now, UpdatedAt = now });
        db.Pulls.Add(new ModelPull { Name = "stale:1", Status = ModelPullStatus.Running, StartedAt = now.AddMinutes(-10), UpdatedAt = now.AddMinutes(-10) });
        db.Pulls.Add(new ModelPull { Name = "ancient:1", Status = ModelPullStatus.Completed, StartedAt = now.AddDays(-3), UpdatedAt = now.AddDays(-3) });
        await db.SaveChangesAsync();

        var result = await new ListPullsHandler(db, TimeProvider.System).Handle(new ListPullsQuery(), default);

        Assert.Equal(["fresh:1", "stale:1"], result.Select(p => p.Name));
        Assert.Equal([ModelPullStatus.Running, ModelPullStatus.Interrupted], result.Select(p => p.Status));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests`
Expected: build FAILS (`IOllamaAdmin`, `ModelPullService`, `DomainErrors.OllamaUnavailable`, handlers not found).

- [ ] **Step 3: Errors and HTTP mapping**

`DomainErrors.cs`: add `Unavailable` to the enum and three errors:

```csharp
public enum ChatErrorKind { Validation, NotFound, Conflict, RateLimited, Unavailable }
```

```csharp
    public static readonly ChatError PullInProgress = new(ChatErrorKind.Conflict, "pull_in_progress", "This model is already being pulled.");
    public static readonly ChatError ModelStillEnabled = new(ChatErrorKind.Validation, "model_enabled", "Disable the model in the catalog before deleting its weights.");
    public static readonly ChatError OllamaUnavailable = new(ChatErrorKind.Unavailable, "ollama_unavailable", "Ollama is not reachable right now.");
```

`Http/ChatErrorHttpExtensions.cs` — add a case before `default`:

```csharp
            case ChatErrorKind.Unavailable:
                return Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
```

- [ ] **Step 4: Ollama client and pull service**

`Llm/Ollama/IOllamaAdmin.cs`:

```csharp
namespace Overflow.ChatService.Llm.Ollama;

public sealed record OllamaModelInfo(string Name, long Size, DateTime ModifiedAt);

public sealed record PullProgress(string Status, long Completed, long Total);

/// <summary>Administration of the shared Ollama server (list installed models, pull, delete).</summary>
public interface IOllamaAdmin
{
    Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct);
    IAsyncEnumerable<PullProgress> PullAsync(string name, CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}
```

`Llm/Ollama/OllamaAdminClient.cs` (verify the OllamaSharp 5.5.2 signatures compile; `ListLocalModelsAsync`, the `PullModelAsync(string, ct)` and `DeleteModelAsync(string, ct)` extension methods and `Model.Name/Size/ModifiedAt`, `PullModelResponse.Status/Completed/Total` exist per its XML docs; adapt member types if the compiler disagrees):

```csharp
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Ollama;

public sealed class OllamaAdminClient : IOllamaAdmin, IDisposable
{
    private readonly HttpClient _http;
    private readonly OllamaApiClient _client;

    public OllamaAdminClient(IOptions<OllamaProviderOptions> ollama)
    {
        // Pulls take minutes: no HttpClient timeout (same reasoning as ModelRegistry).
        _http = new HttpClient { BaseAddress = new Uri(ollama.Value.Url), Timeout = Timeout.InfiniteTimeSpan };
        _client = new OllamaApiClient(_http);
    }

    public async Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct) =>
        [.. (await _client.ListLocalModelsAsync(ct)).Select(m => new OllamaModelInfo(m.Name, m.Size, m.ModifiedAt))];

    public async IAsyncEnumerable<PullProgress> PullAsync(string name, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var response in _client.PullModelAsync(name, ct))
        {
            if (response is not null)
            {
                yield return new PullProgress(response.Status ?? "", response.Completed, response.Total);
            }
        }
    }

    public Task DeleteAsync(string name, CancellationToken ct) => _client.DeleteModelAsync(name, ct);

    public void Dispose() => _http.Dispose();
}
```

`Llm/Ollama/ModelPullService.cs`:

```csharp
using System.Collections.Concurrent;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm.Ollama;

/// <summary>
/// Runs Ollama pulls as background tasks (not tied to the HTTP request) and persists their progress in the
/// shared database, so every pod and both environments see the same state.
/// </summary>
public sealed class ModelPullService(
    IServiceScopeFactory scopes,
    IOllamaAdmin ollama,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<ModelPullService> logger)
{
    /// <summary>A Running row not updated for this long is reported as Interrupted (the pod died mid-pull).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<string, Task> _runs = new();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    internal Task? RunOf(string name) => _runs.TryGetValue(name, out var run) ? run : null;

    public static ModelPullStatus EffectiveStatus(ModelPull pull, DateTime now) =>
        pull.Status == ModelPullStatus.Running && now - pull.UpdatedAt > StaleAfter ? ModelPullStatus.Interrupted : pull.Status;

    public async Task<Result<ModelPull, ChatError>> StartAsync(string name, CancellationToken ct)
    {
        if (!ModelRules.IsValidId(name))
        {
            return DomainErrors.ModelInvalid("Invalid model name.");
        }

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;

        var pull = await db.Pulls.FirstOrDefaultAsync(p => p.Name == name, ct);
        if (pull is not null && EffectiveStatus(pull, now) == ModelPullStatus.Running)
        {
            return DomainErrors.PullInProgress;
        }

        if (pull is null)
        {
            pull = new ModelPull { Name = name };
            db.Pulls.Add(pull);
        }

        pull.Status = ModelPullStatus.Running;
        pull.Completed = 0;
        pull.Total = 0;
        pull.Error = null;
        pull.StartedAt = now;
        pull.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost a race with another start (possibly from the other environment).
            return DomainErrors.PullInProgress;
        }

        _runs[name] = Task.Run(() => RunAsync(name), CancellationToken.None);
        return pull;
    }

    private async Task RunAsync(string name)
    {
        var stopping = lifetime.ApplicationStopping;
        try
        {
            var lastWrite = time.GetTimestamp();
            await foreach (var progress in ollama.PullAsync(name, stopping))
            {
                if (time.GetElapsedTime(lastWrite) < WriteEvery)
                {
                    continue;
                }

                lastWrite = time.GetTimestamp();
                await WriteProgressAsync(name, progress);
            }

            await FinishAsync(name, ModelPullStatus.Completed, null);
        }
        catch (OperationCanceledException)
        {
            // Shutting down: the row stays Running and is reported as Interrupted once it goes stale.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Pull of {Model} failed", name);
            await FinishAsync(name, ModelPullStatus.Failed, "The pull failed. Check the Ollama logs.");
        }
    }

    private async Task WriteProgressAsync(string name, PullProgress progress)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;
        // Status lines without a size ("pulling manifest") only keep the row fresh.
        if (progress.Total <= 0)
        {
            await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, now));
            return;
        }

        await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Completed, progress.Completed)
            .SetProperty(p => p.Total, progress.Total)
            .SetProperty(p => p.UpdatedAt, now));
    }

    private async Task FinishAsync(string name, ModelPullStatus status, string? error)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;
        await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, status)
            .SetProperty(p => p.Error, error)
            .SetProperty(p => p.Completed, p => status == ModelPullStatus.Completed ? p.Total : p.Completed)
            .SetProperty(p => p.UpdatedAt, now));
    }
}
```

- [ ] **Step 5: Handlers, DTOs, controller, registration**

`Features/Models/Admin/OllamaDtos.cs`:

```csharp
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Models.Admin;

public record OllamaModelDto(string Name, long Size, DateTime ModifiedAt);

public record PullDto(string Name, ModelPullStatus Status, long Completed, long Total, string? Error, DateTime StartedAt, DateTime UpdatedAt);

public record StartPullDto(string Name);
```

`Features/Models/Admin/OllamaHandlers.cs`:

```csharp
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
```

`Controllers/AdminOllamaController.cs`:

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Http;

namespace Overflow.ChatService.Controllers;

/// <summary>Management of the shared Ollama server (used by both environments).</summary>
[ApiController]
[Route("chats/admin/ollama")]
[Authorize(Roles = "admin", Policy = ChatPolicies.FullAccount)]
public class AdminOllamaController(ISender sender) : ControllerBase
{
    [HttpGet("models")]
    public async Task<IResult> Installed(CancellationToken ct)
    {
        var result = await sender.Send(new ListInstalledModelsQuery(), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPost("pull")]
    public async Task<IResult> Pull(StartPullDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new StartPullCommand(dto.Name), ct);
        return result.IsSuccess ? Results.Accepted(value: result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpGet("pulls")]
    public async Task<IResult> Pulls(CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListPullsQuery(), ct));

    /// <summary>The name is a query parameter because model names contain '/' and ':'.</summary>
    [HttpDelete("models")]
    public async Task<IResult> Delete([FromQuery] string name, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteOllamaModelCommand(name), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
```

`CatalogRegistration.AddModelCatalog()` — add before `return services;`:

```csharp
        services.AddSingleton<IOllamaAdmin, OllamaAdminClient>();
        services.AddSingleton<ModelPullService>();
```

(add `using Overflow.ChatService.Llm.Ollama;`).

- [ ] **Step 6: Run tests**

Run: `dotnet build && dotnet test tests/Overflow.ChatService.Tests`
Expected: all PASS (report Docker-skipped tests).

- [ ] **Step 7: Commit**

```bash
git add Overflow.ChatService tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add Ollama list, pull and delete management with persisted progress"
```

---

### Task 7: Infrastructure (Terraform database + ConfigMap key, AppHost)

**Files:**
- Modify: `terraform/data.tf`, `terraform/main.tf`, `Overflow.AppHost/AppHost.cs`

- [ ] **Step 1: AppHost**

In `Overflow.AppHost/AppHost.cs`, after `var chatDb = postgres.AddDatabase("chatDb");` add:

```csharp
var modelsDb = postgres.AddDatabase("modelsDb");
```

and in the `chatService` definition add `.WithReference(modelsDb)` next to `.WithReference(chatDb)` and `.WaitFor(modelsDb)` next to `.WaitFor(chatDb)`.

Run: `dotnet build Overflow.AppHost`
Expected: build succeeds.

- [ ] **Step 2: Terraform — create the shared database and expose its address to both environments**

`terraform/data.tf`: after the `pg_production_dbs` map add:

```hcl
  # Shared by BOTH environments: the model catalog is one database (no staging_/production_ prefix).
  pg_shared_dbs = {
    models = "shared_chat_models"
  }
```

`terraform/main.tf`:
- In `null_resource.create_postgres_databases`, change the `databases` trigger to include the shared DB:

```hcl
    databases = join(",", sort(concat(
      values(local.pg_staging_dbs),
      values(local.pg_production_dbs),
      values(local.pg_shared_dbs)
    )))
```

- In the `for DB in ...` loop replace the list with `${join(" ", concat(values(local.pg_staging_dbs), values(local.pg_production_dbs), values(local.pg_shared_dbs)))}`.
- In BOTH ConfigMaps (`overflow_config_staging` and `overflow_config_production`) add, next to the line for the estimation database, an entry built exactly like its neighbours (same prefix expression, same credentials part), for the database `local.pg_shared_dbs.models`. The key is `ConnectionStrings__modelsDb` (not `CONNECTION_STRINGS__MODELS_DB`): ConfigMap env vars are not converted by Infisical's key mapping, so only this spelling resolves to `GetConnectionString("modelsDb")`:

```hcl
    "ConnectionStrings__modelsDb" = "${local.postgres_connection_string};Database=${local.pg_shared_dbs.models};Password=${var.pg_password}"
```

- Update the header comment line `PostgreSQL → 8 databases (staging + production × 4 services)` to `PostgreSQL → 9 databases (staging + production × 4 services, plus 1 shared model catalog)`.

- [ ] **Step 3: Verify**

Run: `terraform fmt -check -recursive terraform` (if `terraform` is installed; otherwise say it was not available).
Run: `grep -n "ConnectionStrings__modelsDb\|pg_shared_dbs\|shared_chat_models" terraform/*.tf`
Expected: `pg_shared_dbs` defined once in `data.tf`, used in the trigger, the loop and both ConfigMaps; `ConnectionStrings__modelsDb` appears twice as a key (staging, production).

Check that the key matches the name Program.cs reads: the ConfigMap is injected as plain environment variables, and `ConnectionStrings__modelsDb` becomes `ConnectionStrings:modelsDb`, which is what `GetConnectionString("modelsDb")` reads. Do NOT use `CONNECTION_STRINGS__MODELS_DB` here: it would become `CONNECTION_STRINGS:MODELS_DB` and never be read.

Do NOT run `terraform apply` (CI does it on merge; the DB must exist before the new ChatService version starts, and the pipeline runs terraform before deploy).

- [ ] **Step 4: Commit**

```bash
git add terraform Overflow.AppHost
git commit -m "feat(infra): create the shared model catalog database and wire it for both environments"
```

---

### Task 8: Webapp types, schemas, helpers and server actions

**Files:**
- Create: `webapp/src/lib/types/admin-models.ts`, `webapp/src/lib/schemas/admin-models.ts`, `webapp/src/lib/chat/admin-models.ts`, `webapp/src/lib/actions/admin-models-actions.ts`
- Test: `webapp/src/lib/schemas/admin-models.test.ts`, `webapp/src/lib/chat/admin-models.test.ts`

- [ ] **Step 1: Write the failing tests**

`webapp/src/lib/schemas/admin-models.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {MODEL_ID_PATTERN, modelFormSchema} from "./admin-models";

const valid = {id: "qwen3:8b", displayName: "Qwen 3 8B", contextWindow: 32768, supportsTools: true, enabled: true, visibility: "all" as const};

describe("modelFormSchema", () => {
    it("accepts a valid model", () => {
        expect(modelFormSchema.safeParse(valid).success).toBe(true);
    });

    it("trims id and display name", () => {
        const r = modelFormSchema.safeParse({...valid, id: "  qwen3:8b ", displayName: "  Qwen  "});
        expect(r.data).toMatchObject({id: "qwen3:8b", displayName: "Qwen"});
    });

    it.each(["", "-bad", "has space", "semi;colon", "a".repeat(101)])("rejects the id %j", (id) => {
        expect(modelFormSchema.safeParse({...valid, id}).success).toBe(false);
    });

    it("accepts registry-style ids with slashes", () => {
        expect(MODEL_ID_PATTERN.test("hf.co/org/model:Q4-K-M")).toBe(true);
    });

    it.each([0, 511, 2_000_001, 1.5, Number.NaN])("rejects the context window %s", (contextWindow) => {
        expect(modelFormSchema.safeParse({...valid, contextWindow}).success).toBe(false);
    });

    it("rejects an empty or too long display name and an unknown visibility", () => {
        expect(modelFormSchema.safeParse({...valid, displayName: "  "}).success).toBe(false);
        expect(modelFormSchema.safeParse({...valid, displayName: "x".repeat(101)}).success).toBe(false);
        expect(modelFormSchema.safeParse({...valid, visibility: "everyone"}).success).toBe(false);
    });
});
```

`webapp/src/lib/chat/admin-models.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {formatBytes, hasRunningPull, installedNames, pullFor, pullPercent} from "./admin-models";
import type {ModelPull} from "@/lib/types/admin-models";

const pull = (over: Partial<ModelPull> = {}): ModelPull => ({
    name: "m:1", status: "running", completed: 0, total: 0, error: null,
    startedAt: "2026-12-09T10:00:00Z", updatedAt: "2026-12-09T10:00:01Z", ...over,
});

describe("formatBytes", () => {
    it.each([
        [0, "0 B"], [512, "512 B"], [1536, "1.5 KB"], [5_000_000_000, "4.7 GB"],
    ])("formats %d as %s", (n, expected) => expect(formatBytes(n)).toBe(expected));
});

describe("pullPercent", () => {
    it("is 0 until the total is known and caps at 100", () => {
        expect(pullPercent(pull())).toBe(0);
        expect(pullPercent(pull({completed: 50, total: 200}))).toBe(25);
        expect(pullPercent(pull({completed: 300, total: 200}))).toBe(100);
    });

    it("is 100 for a completed pull", () => {
        expect(pullPercent(pull({status: "completed", completed: 0, total: 0}))).toBe(100);
    });
});

describe("pull helpers", () => {
    it("hasRunningPull is true only for running pulls", () => {
        expect(hasRunningPull([pull({status: "completed"}), pull({status: "interrupted"})])).toBe(false);
        expect(hasRunningPull([pull({status: "completed"}), pull()])).toBe(true);
        expect(hasRunningPull([])).toBe(false);
    });

    it("pullFor finds the pull of a model", () => {
        const pulls = [pull({name: "a"}), pull({name: "b", status: "failed"})];
        expect(pullFor(pulls, "b")?.status).toBe("failed");
        expect(pullFor(pulls, "zzz")).toBeUndefined();
    });

    it("installedNames builds a lookup set", () => {
        const set = installedNames([{name: "a", size: 1, modifiedAt: "x"}]);
        expect(set.has("a")).toBe(true);
        expect(set.has("b")).toBe(false);
        expect(installedNames(null).size).toBe(0);
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `cd webapp && npx vitest run src/lib/schemas/admin-models.test.ts src/lib/chat/admin-models.test.ts`
Expected: FAIL (modules do not exist).

- [ ] **Step 3: Implement types, schema, helpers**

`webapp/src/lib/types/admin-models.ts`:

```ts
export type ModelVisibility = "all" | "adminsOnly";

/** One row of the shared model catalog (`GET /chats/admin/models`). */
export type AdminModel = {
    id: string;
    displayName: string;
    provider: string;
    contextWindow: number;
    supportsTools: boolean;
    enabled: boolean;
    visibility: ModelVisibility;
    isDefault: boolean;
    sortOrder: number;
    /** Optimistic-concurrency token: send it back on update. */
    revision: number;
    updatedBy: string | null;
    updatedAt: string;
};

export type OllamaModel = {
    name: string;
    size: number;
    modifiedAt: string;
};

export type PullStatus = "running" | "completed" | "failed" | "interrupted";

export type ModelPull = {
    name: string;
    status: PullStatus;
    completed: number;
    total: number;
    error: string | null;
    startedAt: string;
    updatedAt: string;
};
```

`webapp/src/lib/schemas/admin-models.ts`:

```ts
import {z} from "zod";

export const MODEL_ID_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$/;
export const MIN_CONTEXT_WINDOW = 512;
export const MAX_CONTEXT_WINDOW = 2_000_000;

/** Mirrors the server rules (`ModelRules`); the server stays the authority. */
export const modelFormSchema = z.object({
    id: z.string().trim().regex(MODEL_ID_PATTERN, "Use letters, digits and . _ : / - (max 100 characters, starting with a letter or digit)"),
    displayName: z.string().trim().min(1, "Enter a name").max(100, "Name is too long (max 100)"),
    contextWindow: z.number({error: "Enter a number"}).int("Must be a whole number")
        .min(MIN_CONTEXT_WINDOW, `At least ${MIN_CONTEXT_WINDOW}`)
        .max(MAX_CONTEXT_WINDOW, `At most ${MAX_CONTEXT_WINDOW}`),
    supportsTools: z.boolean(),
    enabled: z.boolean(),
    visibility: z.enum(["all", "adminsOnly"]),
});
export type ModelFormInput = z.infer<typeof modelFormSchema>;
```

`webapp/src/lib/chat/admin-models.ts`:

```ts
import type {ModelPull, OllamaModel} from "@/lib/types/admin-models";

const UNITS = ["B", "KB", "MB", "GB", "TB"];

export function formatBytes(bytes: number): string {
    if (!Number.isFinite(bytes) || bytes <= 0) return "0 B";
    let value = bytes;
    let unit = 0;
    while (value >= 1024 && unit < UNITS.length - 1) {
        value /= 1024;
        unit++;
    }
    return unit === 0 ? `${Math.round(value)} B` : `${value.toFixed(1)} ${UNITS[unit]}`;
}

export function pullPercent(pull: ModelPull): number {
    if (pull.status === "completed") return 100;
    if (pull.total <= 0) return 0;
    return Math.min(100, Math.max(0, Math.round((pull.completed / pull.total) * 100)));
}

export const hasRunningPull = (pulls: ModelPull[]): boolean => pulls.some(p => p.status === "running");

export const pullFor = (pulls: ModelPull[], name: string): ModelPull | undefined => pulls.find(p => p.name === name);

export const installedNames = (installed: OllamaModel[] | null): Set<string> => new Set((installed ?? []).map(m => m.name));
```

- [ ] **Step 4: Implement server actions**

`webapp/src/lib/actions/admin-models-actions.ts`:

```ts
'use server';

import {revalidatePath} from "next/cache";
import {fetchClient} from "@/lib/fetchClient";
import {createLogger} from "@/lib/logger";
import type {FetchResponse} from "@/lib/types";
import type {AdminModel, ModelPull, OllamaModel} from "@/lib/types/admin-models";
import {MODEL_ID_PATTERN, modelFormSchema, type ModelFormInput} from "@/lib/schemas/admin-models";

const logger = createLogger('admin-models-actions');

const invalid = (message: string): FetchResponse<never> => ({data: null, error: {message, status: 400}});

/** The catalog feeds the chat model selector too, so both views are refreshed after a change. */
function refresh() {
    revalidatePath('/admin/models');
    revalidatePath('/chat', 'layout');
}

export async function listAdminModels() {
    return fetchClient<AdminModel[]>('/chats/admin/models', 'GET');
}

export async function listOllamaModels() {
    return fetchClient<OllamaModel[]>('/chats/admin/ollama/models', 'GET');
}

export async function listPulls() {
    return fetchClient<ModelPull[]>('/chats/admin/ollama/pulls', 'GET');
}

export async function createAdminModel(input: ModelFormInput) {
    const parsed = modelFormSchema.safeParse(input);
    if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid model');
    const result = await fetchClient<AdminModel>('/chats/admin/models', 'POST', {body: parsed.data});
    if (result.error) logger.warn({id: parsed.data.id, error: result.error}, 'Model create failed');
    else {
        logger.info({id: parsed.data.id}, 'Model created');
        refresh();
    }
    return result;
}

export async function updateAdminModel(input: ModelFormInput, revision: number) {
    const parsed = modelFormSchema.safeParse(input);
    if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid model');
    const result = await fetchClient<AdminModel>('/chats/admin/models', 'PUT', {body: {...parsed.data, revision}});
    if (result.error) logger.warn({id: parsed.data.id, error: result.error}, 'Model update failed');
    else {
        logger.info({id: parsed.data.id}, 'Model updated');
        refresh();
    }
    return result;
}

export async function setDefaultAdminModel(id: string) {
    if (!MODEL_ID_PATTERN.test(id)) return invalid('Invalid model id');
    const result = await fetchClient<AdminModel>('/chats/admin/models/default', 'PUT', {body: {id}});
    if (result.error) logger.warn({id, error: result.error}, 'Set default model failed');
    else {
        logger.info({id}, 'Default model changed');
        refresh();
    }
    return result;
}

export async function deleteAdminModel(id: string) {
    if (!MODEL_ID_PATTERN.test(id)) return invalid('Invalid model id');
    const result = await fetchClient<void>(`/chats/admin/models?id=${encodeURIComponent(id)}`, 'DELETE');
    if (result.error) logger.warn({id, error: result.error}, 'Model delete failed');
    else {
        logger.info({id}, 'Model deleted from the catalog');
        refresh();
    }
    return result;
}

export async function startPull(name: string) {
    if (!MODEL_ID_PATTERN.test(name)) return invalid('Invalid model name');
    const result = await fetchClient<ModelPull>('/chats/admin/ollama/pull', 'POST', {body: {name}});
    if (result.error) logger.warn({name, error: result.error}, 'Pull start failed');
    else logger.info({name}, 'Pull started');
    return result;
}

export async function deleteOllamaModel(name: string) {
    if (!MODEL_ID_PATTERN.test(name)) return invalid('Invalid model name');
    const result = await fetchClient<void>(`/chats/admin/ollama/models?name=${encodeURIComponent(name)}`, 'DELETE');
    if (result.error) logger.warn({name, error: result.error}, 'Ollama delete failed');
    else {
        logger.info({name}, 'Model weights deleted from Ollama');
        revalidatePath('/admin/models');
    }
    return result;
}
```

- [ ] **Step 5: Run tests**

Run: `cd webapp && npx vitest run && npx tsc --noEmit && npm run lint`
Expected: PASS and clean. `fetchClient` returns `data: null` for 204 responses; if the `DELETE` typing complains about `void`, use `fetchClient<null>` — mirror how `adminDeleteUser` in `admin-actions.ts` types it.

- [ ] **Step 6: Commit**

```bash
git add webapp/src
git commit -m "feat(webapp): add model admin types, schemas, helpers and server actions"
```

---

### Task 9: Webapp page `/admin/models`

**Files:**
- Modify: `webapp/src/app/(main)/admin/AdminNav.tsx`
- Create: `webapp/src/app/(main)/admin/models/page.tsx`, `ModelsAdmin.tsx`, `ModelFormDialog.tsx`

Styling rules: semantic tokens only (no hex colors); use `Surface`, `Button`, `Switch`, `TextInput`, `SelectField`, `Dialog`, `ConfirmDeleteDialog` from the existing wrappers; `npm run lint:design` must pass.

- [ ] **Step 1: Add the tab**

In `AdminNav.tsx` change the lucide import to `import {Users, Shield, Activity, Cpu} from "lucide-react";` and the tabs array to:

```tsx
const tabs = [
    {key: '/admin/users', label: 'Users', icon: Users},
    {key: '/admin/models', label: 'Models', icon: Cpu},
    {key: '/admin/stats', label: 'Stats', icon: Activity},
];
```

- [ ] **Step 2: Server page**

`webapp/src/app/(main)/admin/models/page.tsx`:

```tsx
import {listAdminModels, listOllamaModels, listPulls} from "@/lib/actions/admin-models-actions";
import ModelsAdmin from "./ModelsAdmin";

export default async function AdminModelsPage() {
    const [models, installed, pulls] = await Promise.all([listAdminModels(), listOllamaModels(), listPulls()]);

    if (models.error) {
        return <p className="text-sm text-foreground-600">{models.error.message}</p>;
    }

    return (
        <ModelsAdmin
            models={models.data ?? []}
            installed={installed.data}
            installedError={installed.error?.message ?? null}
            initialPulls={pulls.data ?? []}
        />
    );
}
```

- [ ] **Step 3: The form dialog**

`webapp/src/app/(main)/admin/models/ModelFormDialog.tsx` — one dialog for add and edit (the id is read-only when editing); validation with the shared zod schema, plain `useState` (no extra form library):

```tsx
'use client';

import {useState} from "react";
import {Button} from "@/components/ui/Button";
import Dialog from "@/components/ui/Dialog";
import {TextInput} from "@/components/ui/Field";
import {SelectField} from "@/components/ui/SelectField";
import {Switch} from "@/components/ui/Switch";
import {modelFormSchema, type ModelFormInput} from "@/lib/schemas/admin-models";
import type {AdminModel, OllamaModel} from "@/lib/types/admin-models";

const EMPTY: ModelFormInput = {id: "", displayName: "", contextWindow: 32768, supportsTools: false, enabled: true, visibility: "all"};

export type ModelFormSubmit = {values: ModelFormInput; pullNow: boolean};

type Props = {
    isOpen: boolean;
    /** The model being edited, or null to add a new one. */
    editing: AdminModel | null;
    installed: OllamaModel[];
    isSaving: boolean;
    onClose: () => void;
    onSubmit: (submit: ModelFormSubmit) => void;
};

export default function ModelFormDialog({isOpen, editing, installed, isSaving, onClose, onSubmit}: Props) {
    // The parent remounts this component (key) whenever it opens, so state starts from props.
    const [values, setValues] = useState<ModelFormInput>(editing ? {
        id: editing.id, displayName: editing.displayName, contextWindow: editing.contextWindow,
        supportsTools: editing.supportsTools, enabled: editing.enabled, visibility: editing.visibility,
    } : EMPTY);
    const [pullNow, setPullNow] = useState(false);
    const [touched, setTouched] = useState(false);

    const parsed = modelFormSchema.safeParse(values);
    const error = (field: keyof ModelFormInput) =>
        touched && !parsed.success ? parsed.error.issues.find(i => i.path[0] === field)?.message : undefined;
    const set = <K extends keyof ModelFormInput>(key: K, value: ModelFormInput[K]) => setValues(v => ({...v, [key]: value}));

    function submit() {
        setTouched(true);
        if (parsed.success) onSubmit({values: parsed.data, pullNow});
    }

    return (
        <Dialog
            isOpen={isOpen}
            onClose={onClose}
            title={editing ? `Edit ${editing.displayName}` : "Add model"}
            footer={<>
                <Button variant="secondary" onPress={onClose}>Cancel</Button>
                <Button isLoading={isSaving} onPress={submit}>{editing ? "Save" : "Add"}</Button>
            </>}
        >
            <div className="flex flex-col gap-4">
                <TextInput
                    label="Model id (Ollama tag)"
                    description="For example qwen3:8b"
                    value={values.id}
                    onValueChange={(v) => set("id", v)}
                    isDisabled={editing !== null}
                    isInvalid={!!error("id")}
                    errorMessage={error("id")}
                />
                {editing === null && installed.length > 0 && (
                    <div className="flex flex-wrap gap-2" aria-label="Installed models">
                        {installed.map(m => (
                            <Button key={m.name} size="sm" variant="ghost" onPress={() => setValues(v => ({
                                ...v, id: m.name, displayName: v.displayName || m.name,
                            }))}>{m.name}</Button>
                        ))}
                    </div>
                )}
                <TextInput
                    label="Display name"
                    value={values.displayName}
                    onValueChange={(v) => set("displayName", v)}
                    isInvalid={!!error("displayName")}
                    errorMessage={error("displayName")}
                />
                <TextInput
                    label="Context window (tokens)"
                    inputMode="numeric"
                    value={Number.isNaN(values.contextWindow) ? "" : String(values.contextWindow)}
                    onValueChange={(v) => set("contextWindow", v.trim() === "" ? Number.NaN : Number(v))}
                    isInvalid={!!error("contextWindow")}
                    errorMessage={error("contextWindow")}
                />
                <SelectField
                    label="Visibility"
                    options={[{id: "all", label: "Everyone"}, {id: "adminsOnly", label: "Admins only"}]}
                    value={values.visibility}
                    onChange={(v) => set("visibility", v as ModelFormInput["visibility"])}
                />
                <Switch isSelected={values.supportsTools} onValueChange={(v) => set("supportsTools", v)}>
                    Supports tool calling (required for web search)
                </Switch>
                <Switch isSelected={values.enabled} onValueChange={(v) => set("enabled", v)}>Enabled</Switch>
                {editing === null && (
                    <Switch isSelected={pullNow} onValueChange={setPullNow}>Pull the model into Ollama now</Switch>
                )}
            </div>
        </Dialog>
    );
}
```

- [ ] **Step 4: The main client component**

`webapp/src/app/(main)/admin/models/ModelsAdmin.tsx`:

```tsx
'use client';

import {useEffect, useState, useTransition} from "react";
import {useRouter} from "next/navigation";
import {Chip} from "@heroui/react";
import {AlertTriangle, Download, Pencil, Plus, Trash2} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";
import {Switch} from "@/components/ui/Switch";
import ConfirmDeleteDialog from "../_components/ConfirmDeleteDialog";
import ModelFormDialog, {type ModelFormSubmit} from "./ModelFormDialog";
import {
    createAdminModel, deleteAdminModel, deleteOllamaModel, listPulls, setDefaultAdminModel, startPull, updateAdminModel,
} from "@/lib/actions/admin-models-actions";
import {formatBytes, hasRunningPull, installedNames, pullFor, pullPercent} from "@/lib/chat/admin-models";
import {addToast} from "@/lib/toast";
import type {AdminModel, ModelPull, OllamaModel} from "@/lib/types/admin-models";

type Pending =
    | {kind: "delete-model"; model: AdminModel}
    | {kind: "delete-weights"; model: AdminModel}
    | {kind: "disable-model"; model: AdminModel};

export default function ModelsAdmin({models, installed, installedError, initialPulls}: {
    models: AdminModel[];
    installed: OllamaModel[] | null;
    installedError: string | null;
    initialPulls: ModelPull[];
}) {
    const router = useRouter();
    const [isPending, startTransition] = useTransition();
    const [pulls, setPulls] = useState(initialPulls);
    const [formKey, setFormKey] = useState(0);
    const [formOpen, setFormOpen] = useState(false);
    const [editing, setEditing] = useState<AdminModel | null>(null);
    const [pending, setPending] = useState<Pending | null>(null);

    const installedSet = installedNames(installed);
    const running = hasRunningPull(pulls);

    // New server data (after router.refresh) replaces local state.
    useEffect(() => setPulls(initialPulls), [initialPulls]);

    // Poll the shared pull progress while any pull is running; refresh the page when the last one ends.
    useEffect(() => {
        if (!running) return;
        const timer = setInterval(async () => {
            const {data} = await listPulls();
            if (!data) return;
            setPulls(data);
            if (!hasRunningPull(data)) router.refresh();
        }, 2000);
        return () => clearInterval(timer);
    }, [running, router]);

    function notify(title: string, description: string | undefined, color: "success" | "danger" | "warning" = "danger") {
        addToast({title, description, color});
    }

    function run(action: () => Promise<{error?: {message: string}} | void>, success?: string) {
        startTransition(async () => {
            const result = await action();
            if (result && result.error) notify("Action failed", result.error.message);
            else {
                if (success) notify(success, undefined, "success");
                router.refresh();
            }
        });
    }

    function openForm(model: AdminModel | null) {
        setEditing(model);
        setFormKey(k => k + 1);
        setFormOpen(true);
    }

    function submitForm({values, pullNow}: ModelFormSubmit) {
        startTransition(async () => {
            const result = editing ? await updateAdminModel(values, editing.revision) : await createAdminModel(values);
            if (result.error) {
                notify(editing ? "Could not save the model" : "Could not add the model", result.error.message);
                return;
            }
            if (!editing && pullNow) {
                const pull = await startPull(values.id);
                if (pull.error) notify("Model added, but the pull did not start", pull.error.message, "warning");
                else setPulls(p => [pull.data!, ...p.filter(x => x.name !== values.id)]);
            }
            setFormOpen(false);
            router.refresh();
        });
    }

    function confirm() {
        if (!pending) return;
        const {kind, model} = pending;
        setPending(null);
        if (kind === "delete-model") run(() => deleteAdminModel(model.id), "Model removed from the catalog");
        if (kind === "delete-weights") run(() => deleteOllamaModel(model.id), "Model weights deleted from Ollama");
        if (kind === "disable-model") run(() => updateAdminModel(toForm(model, {enabled: false}), model.revision));
    }

    return (
        <div className="flex flex-col gap-4">
            <div role="note" className="flex items-start gap-2 rounded-lg bg-content3 px-4 py-3 text-sm text-foreground-700">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden/>
                <p>This list is shared by staging and production. Changes apply to both within about 30 seconds.</p>
            </div>

            {installedError && (
                <p role="alert" className="text-sm text-danger">Could not read Ollama: {installedError}</p>
            )}

            <div className="flex justify-end">
                <Button startContent={<Plus className="h-4 w-4"/>} onPress={() => openForm(null)}>Add model</Button>
            </div>

            <Surface className="overflow-x-auto">
                <table className="w-full min-w-[900px] text-left text-sm">
                    <thead>
                        <tr className="text-foreground-500">
                            {["Model", "Ollama", "Tools", "Visibility", "Enabled", "Default", ""].map(h =>
                                <th key={h} className="px-4 py-3 font-medium">{h}</th>)}
                        </tr>
                    </thead>
                    <tbody>
                        {models.length === 0 ? (
                            <tr><td colSpan={7} className="px-4 py-6 text-center text-foreground-500">No models yet</td></tr>
                        ) : models.map(m => {
                            const pull = pullFor(pulls, m.id);
                            const isInstalled = installedSet.has(m.id);
                            return (
                                <tr key={m.id} className="odd:bg-content3/40">
                                    <td className="px-4 py-3">
                                        <div className="font-medium text-foreground-800">{m.displayName}</div>
                                        <div className="text-xs text-foreground-500">{m.id} · {m.contextWindow.toLocaleString()} tokens</div>
                                    </td>
                                    <td className="px-4 py-3">
                                        {pull?.status === "running" ? (
                                            <PullBar pull={pull}/>
                                        ) : isInstalled ? (
                                            <Chip size="sm" variant="soft" color="success">Installed</Chip>
                                        ) : (
                                            <div className="flex items-center gap-2">
                                                <Chip size="sm" variant="soft" color="warning">
                                                    {pull?.status === "failed" ? "Pull failed" : pull?.status === "interrupted" ? "Interrupted" : "Not installed"}
                                                </Chip>
                                                <Button size="sm" variant="ghost" isDisabled={isPending || installedError !== null}
                                                    startContent={<Download className="h-3.5 w-3.5"/>}
                                                    onPress={() => run(async () => {
                                                        const r = await startPull(m.id);
                                                        if (!r.error && r.data) setPulls(p => [r.data!, ...p.filter(x => x.name !== m.id)]);
                                                        return r;
                                                    })}>Pull</Button>
                                            </div>
                                        )}
                                    </td>
                                    <td className="px-4 py-3">{m.supportsTools ? "Yes" : "No"}</td>
                                    <td className="px-4 py-3">{m.visibility === "all" ? "Everyone" : "Admins only"}</td>
                                    <td className="px-4 py-3">
                                        <Switch
                                            aria-label={`Enable ${m.displayName}`}
                                            isSelected={m.enabled}
                                            isDisabled={isPending || (m.isDefault && m.enabled)}
                                            onValueChange={(on) => on
                                                ? run(() => updateAdminModel(toForm(m, {enabled: true}), m.revision))
                                                : setPending({kind: "disable-model", model: m})}
                                        />
                                    </td>
                                    <td className="px-4 py-3">
                                        <input
                                            type="radio"
                                            name="default-model"
                                            aria-label={`Make ${m.displayName} the default`}
                                            checked={m.isDefault}
                                            disabled={isPending || !m.enabled || m.visibility !== "all"}
                                            onChange={() => run(() => setDefaultAdminModel(m.id), "Default model changed")}
                                        />
                                    </td>
                                    <td className="px-4 py-3">
                                        <div className="flex justify-end gap-1">
                                            <Button isIconOnly size="sm" variant="ghost" aria-label={`Edit ${m.displayName}`} onPress={() => openForm(m)}>
                                                <Pencil className="h-4 w-4"/>
                                            </Button>
                                            {isInstalled && !m.enabled && (
                                                <Button size="sm" variant="ghost" isDisabled={isPending}
                                                    onPress={() => setPending({kind: "delete-weights", model: m})}>Delete weights</Button>
                                            )}
                                            <Button isIconOnly size="sm" variant="ghost" aria-label={`Remove ${m.displayName}`}
                                                isDisabled={isPending || m.isDefault}
                                                onPress={() => setPending({kind: "delete-model", model: m})}>
                                                <Trash2 className="h-4 w-4"/>
                                            </Button>
                                        </div>
                                    </td>
                                </tr>
                            );
                        })}
                    </tbody>
                </table>
            </Surface>

            {installed && installed.length > 0 && (
                <p className="text-xs text-foreground-500">
                    Installed in Ollama: {installed.map(m => `${m.name} (${formatBytes(m.size)})`).join(", ")}
                </p>
            )}

            <ModelFormDialog
                key={formKey}
                isOpen={formOpen}
                editing={editing}
                installed={installed ?? []}
                isSaving={isPending}
                onClose={() => setFormOpen(false)}
                onSubmit={submitForm}
            />

            <ConfirmDeleteDialog
                isOpen={pending !== null}
                onClose={() => setPending(null)}
                title={pending?.kind === "delete-weights" ? "Delete model weights?" : pending?.kind === "disable-model" ? "Disable model?" : "Remove model?"}
                isLoading={isPending}
                confirmLabel={pending?.kind === "disable-model" ? "Disable" : "Delete"}
                onConfirm={confirm}
            >
                {pending?.kind === "delete-weights"
                    ? `Deletes ${pending.model.id} from the shared Ollama for staging and production. It must be pulled again to use it.`
                    : pending?.kind === "disable-model"
                        ? `${pending?.model.displayName} disappears from the model selector in staging and production.`
                        : `Removes ${pending?.model.displayName} from the catalog in staging and production. Existing chats keep their history.`}
            </ConfirmDeleteDialog>
        </div>
    );
}

function toForm(m: AdminModel, over: Partial<{enabled: boolean}>) {
    return {
        id: m.id, displayName: m.displayName, contextWindow: m.contextWindow,
        supportsTools: m.supportsTools, enabled: over.enabled ?? m.enabled, visibility: m.visibility,
    };
}

function PullBar({pull}: {pull: ModelPull}) {
    const percent = pullPercent(pull);
    return (
        <div className="w-40" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent} aria-label={`Pulling ${pull.name}`}>
            <div className="h-2 overflow-hidden rounded-full bg-content3">
                <div className="h-full rounded-full bg-primary motion-reduce:transition-none" style={{width: `${percent}%`}}/>
            </div>
            <div className="mt-1 text-xs tabular-nums text-foreground-500">
                {percent}%{pull.total > 0 ? ` · ${formatBytes(pull.completed)} / ${formatBytes(pull.total)}` : ""}
            </div>
        </div>
    );
}
```

- [ ] **Step 5: Verify**

Run: `cd webapp && npx tsc --noEmit && npm run lint && npm run lint:design && npm test && npm run build`
Expected: all clean/PASS. Fix reported typing issues against the real local wrapper props (for example if `Button` does not accept `startContent`/`isIconOnly` combinations used above, mirror how `Composer.tsx` and `UserRow.tsx` call it). `lint:design` rejects hard-coded colors and raw surfaces: use the semantic tokens already used elsewhere in the admin pages (`bg-content3`, `text-foreground-*`, `text-primary`, `text-danger`); if `bg-primary` is rejected, use the token the lint accepts for filled accents.

- [ ] **Step 6: Commit**

```bash
git add webapp/src
git commit -m "feat(webapp): add the admin models page"
```

---

### Task 10: Docs and final verification

**Files:**
- Modify: `CLAUDE.md`

- [ ] **Step 1: Full automated check**

```bash
dotnet build
dotnet test tests/Overflow.ChatService.Tests
dotnet test tests/Overflow.StatsService.Tests
cd webapp && npm test && npm run lint && npm run lint:design && npx tsc --noEmit && npm run build
```

Expected: everything green. Record the actual counts. **List every skipped test** (Docker-gated) and whether Docker was available.

- [ ] **Step 2: Update `CLAUDE.md`**

- Architecture table, ChatService row: append `; model catalog in a database SHARED by staging and production (admin page /admin/models, Ollama pull/delete from the admin panel)`.
- "Local dev": replace the sentence about pulling the default model so it says: models are managed in the admin page (`/admin/models`); on a fresh local database the catalog is seeded once from `ChatModelsSeed` in `appsettings` (default `qwen3.5:4b`, plus `qwen3:8b` in Development); pull weights from the admin page instead of `docker exec ... ollama pull`. Also update the web-search sentence that says staging/production must add the `qwen3:8b` entry to their appsettings: it is now added from the admin page.
- Backend section, ChatService bullet: add one sentence: the model catalog lives in `ModelsDbContext` (database `shared_chat_models`, tables `chat_models` and `model_pulls`), `IModelRegistry` serves an in-memory snapshot refreshed every 30 s, admin endpoints are under `/chats/admin/*` (role `admin`); model ids travel in bodies or query strings because they contain `/` and `:`.
- "EF migrations" bullet: add the second context command `dotnet ef migrations add <Name> --project Overflow.ChatService --context ModelsDbContext --output-dir Data/ModelsMigrations` and the rule: **migrations of the shared `ModelsDbContext` must be additive only** (add columns/tables; never drop, rename or narrow), because staging may run a newer schema than production.
- Infra section: `shared_chat_models` is created by Terraform and exposed as `ConnectionStrings__modelsDb` in both environments' `overflow-infra-config`.

- [ ] **Step 3: Manual end-to-end (needs Docker + Ollama; if unavailable say so and do not claim it passed)**

1. `cd Overflow.AppHost && dotnet run`, `cd webapp && npm run dev`, sign in as an admin (Keycloak role `admin`).
2. Open Admin → Models: the seed models (`qwen3.5:4b`, and `qwen3:8b` in Development) are listed; the banner about the shared catalog is visible.
3. Add a small model (for example `qwen3:0.6b`) with "Pull the model into Ollama now": the progress bar advances (updates every 2 s) and the badge becomes "Installed" when done.
4. Make it the default; disable another model; confirm the chat model selector (`/chat`) reflects it within ~30 s (immediately for the pod that handled the write).
5. Set a model to "Admins only": it appears in the selector for an admin and not for a regular user; sending to it as a regular user fails with `unknown_model`.
6. Try to disable, hide or delete the default model: the UI and API refuse.
7. Try "Delete weights" on an enabled model: not offered / refused; disable it first, then it works.
8. Edit a model in two tabs: the second save shows the conflict message instead of overwriting.
9. Point the shared catalog database setting at a wrong host (or stop its access) and confirm chat still works from the last snapshot.

- [ ] **Step 4: Prerequisites for staging/production (report to the owner, do NOT run)**

- Merging triggers CI: the Terraform job creates `shared_chat_models` and adds `ConnectionStrings__modelsDb` to both ConfigMaps before the deploy jobs run. Verify after the first deploy that both ChatService pods start and log "Migration complete for ModelsDbContext".
- The first environment to start seeds the empty shared catalog from its own `ChatModelsSeed` (identical in both); afterwards the admin page is the source of truth. Removing `ChatModelsSeed` from the repo is a later follow-up.
- To enable web search, pull `qwen3:8b` from the admin page and add it with "Supports tool calling".

- [ ] **Step 5: Commit**

```bash
git add CLAUDE.md
git commit -m "docs: document the shared model catalog and admin models page"
```

---

## Self-review against the spec

- Shared database, `chat_models` and `model_pulls`, partial unique index for the single default, `Revision` concurrency → Task 1. Additive-only migration rule recorded → Task 10.
- Catalog rules (default invariants, reserve vs context window, first-model rule, optimistic conflict) → Task 2. "At least one visible model remains" follows from the default rules (default must be enabled and public, cannot be disabled/hidden/deleted).
- Snapshot registry refreshed every 30 s and after local writes, last-good fallback on failure, seed once into an empty catalog, client cache keyed by id plus `SupportsTools` → Task 3.
- Visibility: filtered `GET /chats/models`, rejection in Send/Regenerate/CreateTopic/UpdateTopic, history never broken, default fallback → Task 4.
- Admin API for the catalog → Task 5; Ollama list/pull/delete with persisted progress, stale pulls reported as interrupted, weights delete refused while enabled → Task 6.
- Webapp page with banner, table, add dialog with optional pull, progress polling every 2 s, confirmation dialogs → Tasks 8–9.
- Infrastructure (Terraform database and ConfigMap key, AppHost) → Task 7. No readiness check on the shared database (decided, see "Differences").
- Testing section of the spec: unit rules, Docker-gated catalog/seed/snapshot tests, pull state machine with a fake Ollama, webapp vitest, manual check → Tasks 1–10.
- Spec differences (Terraform instead of Infisical, ids in body/query, no "installed" flag in the list, `ChatModelsSeed` rename, no readiness check) are listed at the top and are corrected in the spec as part of the same commit.

Type consistency check: `ModelInput`, `ModelRules.Validate/IsValidId`, `ModelCatalog` method names, `IModelSnapshotLoader`, `IModelSnapshotRefresh`, `ModelSnapshotHolder.Current/Set`, `IModelRegistry.FindFor/ModelsFor`, `CatalogModel` property names (`Catalog` DbSet, `Pulls` DbSet), `IOllamaAdmin` members, `ModelPullService.StartAsync/RunOf/EffectiveStatus/StaleAfter`, DTO names (`AdminModelDto`, `CreateModelDto`, `UpdateModelDto`, `SetDefaultModelDto`, `PullDto`, `StartPullDto`, `OllamaModelDto`) are defined in the earliest task that needs them and used with the same names later. Webapp: `AdminModel`, `OllamaModel`, `ModelPull`, `PullStatus`, `ModelFormInput`, `modelFormSchema`, and the action names are defined in Task 8 and consumed unchanged in Task 9. Status and visibility enums serialize as camelCase strings (`running`, `adminsOnly`), matching the webapp types.
