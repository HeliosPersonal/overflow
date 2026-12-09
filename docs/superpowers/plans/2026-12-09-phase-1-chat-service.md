# Phase 1 — ChatService Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship `Overflow.ChatService`: private per-user chat topics with LLM replies streamed over SSE, persisted with token/latency metrics, and published as integration events. Infra (Aspire, k8s, terraform, CI) is wired too. The existing Q&A stays untouched in this phase.

**Architecture:** A new ASP.NET Core service follows the house pattern: CommandFlow handlers behind thin controllers, EF Core + Postgres (`chatDb`), Wolverine with a durable EF outbox. LLM access goes through `Microsoft.Extensions.AI.IChatClient`, resolved per model by an `IModelRegistry` (Ollama only for now). Streaming endpoints return a validated `IAsyncEnumerable<ChatStreamEvent>` that `GenerationRunner` produces and the controller emits with `TypedResults.ServerSentEvents`. The final assistant message and its `ChatMessageCompleted` event are committed atomically. Redis provides the sliding-window quotas and the one-generation-per-user lock.

**Tech Stack:** .NET 11, ASP.NET Core, EF Core 11 + Npgsql (tsvector full-text), WolverineFx 6.68 (RabbitMQ + Postgres outbox), Microsoft.Extensions.AI 10.8 + OllamaSharp 5.5.2, StackExchange.Redis, CommandFlow, CSharpFunctionalExtensions, xUnit + Testcontainers.

**Spec:** §3 of [`2026-12-09-chat-rework-design.md`](../specs/2026-12-09-chat-rework-design.md), plus the ingress/AppHost parts of §7.

**Clarifications of the spec made here (intentional):**
- **Sidebar pagination:** `GET /chats/topics` returns all pinned topics (max 50) on the first page plus cursor-paged unpinned topics. The cursor is `UpdatedAt` ticks; Postgres stores µs precision, so identical-timestamp ties are not a practical concern.
- **Regenerate scope:** only the latest user turn of a topic can be regenerated (`not_latest_turn` otherwise).
- **Stopped/failed with empty text:** no assistant row is stored, but `ChatMessageCompleted` is still published so stats count it.
- **Completed but empty response:** treated as `failed` with code `empty_response`.
- **SSE test scope:** the SSE path is verified at handler + runner level (Testcontainers Postgres, fake `IChatClient`) and by executing the SSE `IResult` against a `DefaultHttpContext`. A full `WebApplicationFactory` test is not used, because `Program` needs RabbitMQ and Keycloak at startup.
- **Ollama HTTP client:** built directly, not from `IHttpClientFactory`, because `AddServiceDefaults()` attaches a standard resilience handler (30 s total timeout) to factory clients, which would cut long streams.

---

## File Structure

```
Overflow.Contracts/
  ChatTopicCreated.cs, ChatTopicDeleted.cs, ChatMessageCompleted.cs, ChatMessageRated.cs, ChatEnums.cs
Overflow.Common/
  AuthConstants.cs                                   anonymous-email domain
  CommonExtensions/ClaimsPrincipalExtensions.cs      + IsAnonymousGuest()
Overflow.ChatService/
  Overflow.ChatService.csproj, Program.cs, Dockerfile, README.md
  appsettings.json (+ .Development/.Staging/.Production), Properties/launchSettings.json
  ChatPolicies.cs                                    "FullAccount" policy name
  DomainErrors.cs                                    ChatError, ChatErrorKind, DomainErrors
  Options/ChatServiceOptions.cs, ChatModelsOptions.cs, OllamaProviderOptions.cs, OptionsRegistration.cs
  Models/Topic.cs, Message.cs, Enums.cs
  Data/ChatDbContext.cs, DesignTimeDbContextFactory.cs, Migrations/*
  Llm/IModelRegistry.cs, ModelRegistry.cs, TokenEstimator.cs, ContextBuilder.cs, TitlePrompt.cs
  Infrastructure/ITransactionalPublisher.cs, WolverineTransactionalPublisher.cs
  Infrastructure/IRateLimiter.cs, RedisRateLimiter.cs, IGenerationLock.cs, RedisGenerationLock.cs, RedisKeys.cs
  Http/ChatErrorHttpExtensions.cs, SseResults.cs
  DTOs/TopicDtos.cs, MessageDtos.cs, ModelDto.cs
  Features/Models/Queries/GetModels.cs
  Features/Topics/TopicCursor.cs
  Features/Topics/Commands/CreateTopic.cs, UpdateTopic.cs, DeleteTopic.cs
  Features/Topics/Queries/ListTopics.cs
  Features/Messages/Queries/GetMessages.cs
  Features/Messages/Commands/RateMessage.cs, SendMessage.cs, RegenerateMessage.cs
  Features/Messages/Generation/ChatStreamEvent.cs, GenerationRequest.cs, GenerationRunner.cs
  Controllers/ModelsController.cs, TopicsController.cs, MessagesController.cs
  MessageHandlers/UserDeletedHandler.cs, TopicTitleHandler.cs
tests/Overflow.ChatService.Tests/
  Overflow.ChatService.Tests.csproj, Usings.cs
  Infrastructure/DockerFactAttribute.cs, PostgresFixture.cs, RedisFixture.cs, Fakes.cs
  Unit/*Tests.cs
  Integration/*Tests.cs
tests/Overflow.UnitTests/ClaimsPrincipalExtensionsTests.cs
Overflow.AppHost/AppHost.cs                          chatDb, chat-svc, YARP /chats
k8s/base/chat-svc/*, k8s/overlays/{staging,production}/{kustomization,ingress}.yaml
terraform/data.tf, terraform/main.tf                 chat databases + CONNECTION_STRINGS__CHAT_DB
.github/workflows/ci-cd.yml                          image matrix + rollout
CLAUDE.md                                            route table, markdown-content note
```

---

### Task 1: Contracts and the anonymous-guest helper

**Files:**
- Create: `Overflow.Contracts/ChatEnums.cs`, `ChatTopicCreated.cs`, `ChatTopicDeleted.cs`, `ChatMessageCompleted.cs`, `ChatMessageRated.cs`
- Create: `Overflow.Common/AuthConstants.cs`
- Modify: `Overflow.Common/CommonExtensions/ClaimsPrincipalExtensions.cs`
- Modify: `Overflow.ProfileService/Services/KeycloakAdminClient.cs:17`
- Test: `tests/Overflow.UnitTests/ClaimsPrincipalExtensionsTests.cs`

- [ ] **Step 1: Write the failing test**

`tests/Overflow.UnitTests/ClaimsPrincipalExtensionsTests.cs`:

```csharp
using System.Security.Claims;
using Overflow.Common.CommonExtensions;

namespace Overflow.UnitTests;

public class ClaimsPrincipalExtensionsTests
{
    private static ClaimsPrincipal WithClaim(string type, string value) =>
        new(new ClaimsIdentity([new Claim(type, value)], "test"));

    [Theory]
    [InlineData(ClaimTypes.Email)]
    [InlineData("email")]
    public void IsAnonymousGuest_TrueForAnonymousDomain(string claimType)
    {
        Assert.True(WithClaim(claimType, "anon_abc@anonymous.overflow.local").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_IsCaseInsensitive()
    {
        Assert.True(WithClaim("email", "ANON_X@ANONYMOUS.OVERFLOW.LOCAL").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_FalseForRealEmail()
    {
        Assert.False(WithClaim("email", "dev@example.com").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_FalseWithoutEmail()
    {
        Assert.False(new ClaimsPrincipal(new ClaimsIdentity()).IsAnonymousGuest());
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Overflow.UnitTests --filter ClaimsPrincipalExtensionsTests`
Expected: build error `'ClaimsPrincipal' does not contain a definition for 'IsAnonymousGuest'`.

- [ ] **Step 3: Implement the constant and the extension**

`Overflow.Common/AuthConstants.cs`:

```csharp
namespace Overflow.Common;

public static class AuthConstants
{
    /// <summary>Email domain of auto-created guest accounts (see webapp `createGuestAndSignIn`).</summary>
    public const string AnonymousEmailDomain = "@anonymous.overflow.local";
}
```

Append inside `ClaimsPrincipalExtensions` in `Overflow.Common/CommonExtensions/ClaimsPrincipalExtensions.cs`:

```csharp
    /// <summary>
    /// True when the principal is an auto-created guest account (email in the anonymous domain).
    /// Checks both the mapped <see cref="ClaimTypes.Email"/> and the raw Keycloak <c>email</c> claim.
    /// </summary>
    public static bool IsAnonymousGuest(this ClaimsPrincipal user)
    {
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
        return email is not null
               && email.EndsWith(AuthConstants.AnonymousEmailDomain, StringComparison.OrdinalIgnoreCase);
    }
```

In `Overflow.ProfileService/Services/KeycloakAdminClient.cs` change line 17 to reuse the shared constant:

```csharp
    public const string AnonymousEmailDomain = Overflow.Common.AuthConstants.AnonymousEmailDomain;
```

- [ ] **Step 4: Add the contracts**

`Overflow.Contracts/ChatEnums.cs`:

```csharp
namespace Overflow.Contracts;

public enum ChatMessageStatus { Completed, Stopped, Failed }

public enum ChatRating { Up, Down }
```

`Overflow.Contracts/ChatTopicCreated.cs`:

```csharp
namespace Overflow.Contracts;

public record ChatTopicCreated(Guid TopicId, string UserId, string ModelId, DateTime Created);
```

`Overflow.Contracts/ChatTopicDeleted.cs`:

```csharp
namespace Overflow.Contracts;

public record ChatTopicDeleted(Guid TopicId, string UserId, DateTime Deleted);
```

`Overflow.Contracts/ChatMessageCompleted.cs`:

```csharp
namespace Overflow.Contracts;

/// <summary>Published once per assistant generation, whatever its outcome.</summary>
public record ChatMessageCompleted(
    Guid MessageId,
    Guid TopicId,
    string UserId,
    string ModelId,
    ChatMessageStatus Status,
    int PromptTokens,
    int CompletionTokens,
    bool TokensEstimated,
    int LatencyMs,
    int? TtftMs,
    bool IsRegenerate,
    bool IsFirstExchange,
    DateTime Completed);
```

`Overflow.Contracts/ChatMessageRated.cs`:

```csharp
namespace Overflow.Contracts;

public record ChatMessageRated(
    Guid MessageId,
    string UserId,
    string ModelId,
    ChatRating? Previous,
    ChatRating? Current,
    DateTime Rated);
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Overflow.UnitTests --filter ClaimsPrincipalExtensionsTests`
Expected: `Passed! - Failed: 0, Passed: 5`.

Run: `dotnet build Overflow.slnx`
Expected: `Build succeeded` (ProfileService compiles with the shared constant).

- [ ] **Step 6: Commit**

```bash
git add Overflow.Contracts Overflow.Common Overflow.ProfileService/Services/KeycloakAdminClient.cs tests/Overflow.UnitTests/ClaimsPrincipalExtensionsTests.cs
git commit -m "feat(contracts): add chat events and anonymous-guest claim helper"
```

---

### Task 2: Scaffold `Overflow.ChatService`

**Files:**
- Modify: `Directory.Packages.props`, `Overflow.slnx`
- Create: `Overflow.ChatService/Overflow.ChatService.csproj`, `Program.cs`, `ChatPolicies.cs`, `appsettings*.json`, `Properties/launchSettings.json`, `Dockerfile`

- [ ] **Step 1: Add package versions to `Directory.Packages.props`**

Inside the `<ItemGroup>`, next to `OllamaSharp`:

```xml
    <PackageVersion Include="Microsoft.Extensions.AI" Version="10.8.0" />
    <PackageVersion Include="Microsoft.Extensions.AI.Abstractions" Version="10.8.0" />
```

(10.8.0 is what OllamaSharp 5.5.2 already resolves transitively. Verify with `dotnet nuget why Overflow.DataSeederService/Overflow.DataSeederService.csproj Microsoft.Extensions.AI.Abstractions`.)

- [ ] **Step 2: Create `Overflow.ChatService/Overflow.ChatService.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
    <PropertyGroup>
        <UserSecretsId>5d1c7f0e-2b8a-4f61-9a3e-6c0f3c9b7a21</UserSecretsId>
    </PropertyGroup>

    <ItemGroup>
        <PackageReference Include="CommandFlow"/>
        <PackageReference Include="CommandFlow.DependencyInjection"/>
        <PackageReference Include="CSharpFunctionalExtensions"/>
        <PackageReference Include="Microsoft.AspNetCore.OpenApi"/>
        <PackageReference Include="Microsoft.EntityFrameworkCore.Design">
            <PrivateAssets>all</PrivateAssets>
            <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
        </PackageReference>
        <PackageReference Include="Microsoft.Extensions.AI"/>
        <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL"/>
        <PackageReference Include="OllamaSharp"/>
        <PackageReference Include="WolverineFx.EntityFrameworkCore"/>
        <PackageReference Include="WolverineFx.Postgresql"/>
    </ItemGroup>

    <ItemGroup>
        <ProjectReference Include="..\Overflow.Common\Overflow.Common.csproj"/>
        <ProjectReference Include="..\Overflow.Contracts\Overflow.Contracts.csproj"/>
        <ProjectReference Include="..\Overflow.ServiceDefaults\Overflow.ServiceDefaults.csproj"/>
    </ItemGroup>

    <ItemGroup>
        <InternalsVisibleTo Include="Overflow.ChatService.Tests"/>
    </ItemGroup>

    <ItemGroup>
        <Content Update="appsettings.Development.json"><DependentUpon>appsettings.json</DependentUpon></Content>
        <Content Update="appsettings.Production.json"><DependentUpon>appsettings.json</DependentUpon></Content>
        <Content Update="appsettings.Staging.json"><DependentUpon>appsettings.json</DependentUpon></Content>
    </ItemGroup>
</Project>
```

- [ ] **Step 3: Create a minimal `Overflow.ChatService/Program.cs` (completed in Task 16)**

```csharp
using Overflow.Common.CommonExtensions;
using Overflow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddCommandFlow(typeof(Program).Assembly);

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

app.Run();

public partial class Program;
```

- [ ] **Step 4: Create `Overflow.ChatService/ChatPolicies.cs`**

```csharp
namespace Overflow.ChatService;

public static class ChatPolicies
{
    /// <summary>Authenticated, non-guest user (guests must upgrade their account first).</summary>
    public const string FullAccount = "FullAccount";
}
```

- [ ] **Step 5: Create the settings files**

`Overflow.ChatService/appsettings.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "Chat": {
    "MaxMessageChars": 16000,
    "ReserveTokens": 2048,
    "MaxOutputTokens": 2048,
    "TtftTimeoutSeconds": 60,
    "TotalTimeoutSeconds": 300,
    "MessagesPerMinute": 20,
    "MessagesPerDay": 500,
    "SystemPrompt": "You are a helpful assistant. Answer in the language the user writes in. Format answers with Markdown."
  },
  "ChatModels": {
    "Default": "qwen3.5:4b",
    "Models": [
      { "Id": "qwen3.5:4b", "Provider": "ollama", "DisplayName": "Qwen 3.5 4B", "ContextWindow": 32768 }
    ]
  },
  "ChatProviders": {
    "Ollama": { "Url": "http://localhost:11434" }
  },
  "FusionCache": {
    "ConnectionStringName": "chat-redis",
    "DurationSeconds": 30,
    "IsFailSafeEnabled": true,
    "FailSafeMaxDurationSeconds": 300,
    "FailSafeThrottleDurationSeconds": 5
  },
  "KeycloakOptions": {
    "Url": "http://localhost:6001",
    "ServiceName": "overflow-service",
    "Realm": "overflow",
    "Audience": "overflow",
    "ValidIssuers": [
      "http://localhost:6001/realms/overflow"
    ]
  },
  "EnvironmentVariables": {
    "Values": {
      "OTEL_SERVICE_NAME": "chat-service"
    }
  }
}
```

`Overflow.ChatService/appsettings.Development.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

`Overflow.ChatService/appsettings.Staging.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft": "Warning",
      "Microsoft.Hosting.Lifetime": "Information"
    }
  },
  "ChatProviders": {
    "Ollama": { "Url": "http://ollama.infra-production.svc.cluster.local:11434" }
  },
  "FusionCache": {
    "ConnectionStringName": "redis"
  },
  "KeycloakOptions": {
    "Url": "http://keycloak.infra-production.svc.cluster.local:8080",
    "ServiceName": "overflow-staging",
    "Realm": "overflow-staging",
    "Audience": "overflow-staging",
    "ValidIssuers": [
      "http://keycloak.infra-production.svc.cluster.local:8080/realms/overflow-staging",
      "https://keycloak.devoverflow.org/realms/overflow-staging"
    ]
  }
}
```

`Overflow.ChatService/appsettings.Production.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft": "Warning",
      "Microsoft.Hosting.Lifetime": "Information"
    }
  },
  "ChatProviders": {
    "Ollama": { "Url": "http://ollama.infra-production.svc.cluster.local:11434" }
  },
  "FusionCache": {
    "ConnectionStringName": "redis"
  },
  "KeycloakOptions": {
    "Url": "http://keycloak.infra-production.svc.cluster.local:8080",
    "ServiceName": "overflow",
    "Realm": "overflow",
    "Audience": "overflow",
    "ValidIssuers": [
      "http://keycloak.infra-production.svc.cluster.local:8080/realms/overflow",
      "https://keycloak.devoverflow.org/realms/overflow"
    ]
  }
}
```

`Overflow.ChatService/Properties/launchSettings.json`:

```json
{
  "$schema": "https://json.schemastore.org/launchsettings.json",
  "profiles": {
    "http": {
      "commandName": "Project",
      "dotnetRunMessages": true,
      "launchBrowser": false,
      "applicationUrl": "http://localhost:7008",
      "environmentVariables": {
        "ASPNETCORE_ENVIRONMENT": "Development"
      }
    }
  }
}
```

- [ ] **Step 6: Create `Overflow.ChatService/Dockerfile`**

```dockerfile
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Overflow.ChatService/Overflow.ChatService.csproj", "Overflow.ChatService/"]
COPY ["Overflow.Common/Overflow.Common.csproj", "Overflow.Common/"]
COPY ["Overflow.Contracts/Overflow.Contracts.csproj", "Overflow.Contracts/"]
COPY ["Overflow.ServiceDefaults/Overflow.ServiceDefaults.csproj", "Overflow.ServiceDefaults/"]
RUN dotnet restore "Overflow.ChatService/Overflow.ChatService.csproj"

COPY . .
RUN dotnet publish "Overflow.ChatService/Overflow.ChatService.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "Overflow.ChatService.dll"]
```

- [ ] **Step 7: Register in `Overflow.slnx`**

In the `/services/` folder, add (alphabetically, before DataSeeder):

```xml
    <Project Path="Overflow.ChatService/Overflow.ChatService.csproj" />
```

- [ ] **Step 8: Build**

Run: `dotnet build Overflow.slnx`
Expected: `Build succeeded`.

- [ ] **Step 9: Commit**

```bash
git add Directory.Packages.props Overflow.slnx Overflow.ChatService
git commit -m "feat(chat): scaffold ChatService project"
```

---

### Task 3: Test project and Docker-gated fixtures

**Files:**
- Modify: `Directory.Packages.props`, `Overflow.slnx`
- Create: `tests/Overflow.ChatService.Tests/Overflow.ChatService.Tests.csproj`, `Usings.cs`
- Create: `tests/Overflow.ChatService.Tests/Infrastructure/DockerFactAttribute.cs`, `RedisFixture.cs`

- [ ] **Step 1: Look up latest stable versions**

Run:

```bash
dotnet package search Testcontainers.PostgreSql --exact-match --format json | head -40
dotnet package search Testcontainers.Redis --exact-match --format json | head -40
dotnet package search Microsoft.Extensions.Diagnostics.Testing --exact-match --format json | head -40
```

Note the highest non-prerelease version of each.

- [ ] **Step 2: Add them to `Directory.Packages.props`** (next to the xunit entries, using the versions found)

```xml
    <PackageVersion Include="Testcontainers.PostgreSql" Version="<latest>" />
    <PackageVersion Include="Testcontainers.Redis" Version="<latest>" />
    <PackageVersion Include="Microsoft.Extensions.Diagnostics.Testing" Version="<latest>" />
```

- [ ] **Step 3: Create `tests/Overflow.ChatService.Tests/Overflow.ChatService.Tests.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <IsPackable>false</IsPackable>
        <IsTestProject>true</IsTestProject>
    </PropertyGroup>

    <ItemGroup>
        <PackageReference Include="Microsoft.NET.Test.Sdk"/>
        <PackageReference Include="xunit"/>
        <PackageReference Include="xunit.runner.visualstudio"/>
        <PackageReference Include="Testcontainers.PostgreSql"/>
        <PackageReference Include="Testcontainers.Redis"/>
        <PackageReference Include="Microsoft.Extensions.Diagnostics.Testing"/>
    </ItemGroup>

    <ItemGroup>
        <ProjectReference Include="..\..\Overflow.ChatService\Overflow.ChatService.csproj"/>
    </ItemGroup>
</Project>
```

`tests/Overflow.ChatService.Tests/Usings.cs`:

```csharp
global using Xunit;
```

- [ ] **Step 4: Create `Infrastructure/DockerFactAttribute.cs`**

```csharp
using System.Diagnostics;

namespace Overflow.ChatService.Tests.Infrastructure;

/// <summary>A [Fact] that is skipped (and reported as skipped) when Docker is unavailable.</summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!DockerAvailability.IsAvailable)
        {
            Skip = "Docker is not available: integration test skipped";
        }
    }
}

public static class DockerAvailability
{
    public static readonly bool IsAvailable = Check();

    private static bool Check()
    {
        if (Environment.GetEnvironmentVariable("SKIP_DOCKER_TESTS") == "1")
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(10_000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
```

- [ ] **Step 5: Create `Infrastructure/RedisFixture.cs`**

```csharp
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class RedisFixture : IAsyncLifetime
{
    private RedisContainer? _container;
    public IConnectionMultiplexer Redis { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new RedisBuilder().WithImage("redis:7-alpine").Build();
        await _container.StartAsync();
        Redis = await ConnectionMultiplexer.ConnectAsync(_container.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_container is null)
        {
            return;
        }

        Redis.Dispose();
        await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class RedisCollection : ICollectionFixture<RedisFixture>
{
    public const string Name = "redis";
}
```

(`PostgresFixture` comes in Task 4, because it needs `ChatDbContext`.)

- [ ] **Step 6: Register in `Overflow.slnx`** under `/tests/`:

```xml
    <Project Path="tests/Overflow.ChatService.Tests/Overflow.ChatService.Tests.csproj" />
```

- [ ] **Step 7: Build**

Run: `dotnet build Overflow.slnx`
Expected: `Build succeeded`.

- [ ] **Step 8: Commit**

```bash
git add Directory.Packages.props Overflow.slnx tests/Overflow.ChatService.Tests
git commit -m "test(chat): add ChatService test project with Docker-gated fixtures"
```

---

### Task 4: Domain model, `ChatDbContext`, migration

**Files:**
- Create: `Overflow.ChatService/Models/Enums.cs`, `Topic.cs`, `Message.cs`
- Create: `Overflow.ChatService/Data/ChatDbContext.cs`, `DesignTimeDbContextFactory.cs`
- Create: `tests/Overflow.ChatService.Tests/Infrastructure/PostgresFixture.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/ChatDbContextTests.cs`

- [ ] **Step 1: Create the entities**

`Overflow.ChatService/Models/Enums.cs`:

```csharp
namespace Overflow.ChatService.Models;

public enum MessageRole { User, Assistant, System }

public enum TitleSource { Default, Auto, User }
```

`Overflow.ChatService/Models/Topic.cs`:

```csharp
using NpgsqlTypes;

namespace Overflow.ChatService.Models;

public class Topic
{
    public const string DefaultTitle = "New chat";
    public const int MaxTitleLength = 120;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }
    public string Title { get; set; } = DefaultTitle;
    public TitleSource TitleSource { get; set; } = TitleSource.Default;
    public bool IsPinned { get; set; }
    public DateTime? PinnedAt { get; set; }
    public required string DefaultModelId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public NpgsqlTsVector SearchVector { get; set; } = null!;
    public List<Message> Messages { get; set; } = [];
}
```

`Overflow.ChatService/Models/Message.cs`:

```csharp
using NpgsqlTypes;
using Overflow.Contracts;

namespace Overflow.ChatService.Models;

public class Message
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TopicId { get; set; }
    public MessageRole Role { get; set; }
    public required string Content { get; set; }
    public string? ModelId { get; set; }
    public ChatMessageStatus Status { get; set; } = ChatMessageStatus.Completed;
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public bool TokensEstimated { get; set; }
    public int? LatencyMs { get; set; }
    public int? TtftMs { get; set; }
    public ChatRating? Rating { get; set; }
    /// <summary>For assistant messages: the user message this answers. Regenerations share it.</summary>
    public Guid? ParentMessageId { get; set; }
    public DateTime CreatedAt { get; set; }
    public NpgsqlTsVector SearchVector { get; set; } = null!;
}
```

- [ ] **Step 2: Create `Overflow.ChatService/Data/ChatDbContext.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Data;

public class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    // "simple" keeps search language-agnostic (users write in English and Ukrainian).
    public const string SearchConfig = "simple";

    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Topic>(e =>
        {
            e.Property(t => t.UserId).HasMaxLength(64).IsRequired();
            e.Property(t => t.Title).HasMaxLength(Topic.MaxTitleLength).IsRequired();
            e.Property(t => t.DefaultModelId).HasMaxLength(100).IsRequired();
            e.Property(t => t.TitleSource).HasConversion<string>().HasMaxLength(16);

            e.HasIndex(t => new { t.UserId, t.IsPinned, t.PinnedAt, t.UpdatedAt })
                .IsDescending(false, true, true, true);

            e.HasGeneratedTsVectorColumn(t => t.SearchVector, SearchConfig, t => new { t.Title })
                .HasIndex(t => t.SearchVector)
                .HasMethod("GIN");

            e.HasMany(t => t.Messages)
                .WithOne()
                .HasForeignKey(m => m.TopicId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.Property(m => m.Role).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.Rating).HasConversion<string>().HasMaxLength(8);
            e.Property(m => m.ModelId).HasMaxLength(100);

            e.HasIndex(m => new { m.TopicId, m.CreatedAt });

            e.HasGeneratedTsVectorColumn(m => m.SearchVector, SearchConfig, m => new { m.Content })
                .HasIndex(m => m.SearchVector)
                .HasMethod("GIN");
        });
    }
}
```

`Overflow.ChatService/Data/DesignTimeDbContextFactory.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Overflow.ChatService.Data;

public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ChatDbContext>
{
    public ChatDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ChatDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Database=chat_design;");
        return new ChatDbContext(optionsBuilder.Options);
    }
}
```

- [ ] **Step 3: Generate the migration**

Run (repo root): `dotnet ef migrations add Init --project Overflow.ChatService --context ChatDbContext --output-dir Data/Migrations`
Expected: `Done.` and three files under `Overflow.ChatService/Data/Migrations/`. Open `*_Init.cs` and confirm it contains generated `tsvector` columns, GIN indexes, and `onDelete: ReferentialAction.Cascade` on `Messages.TopicId`.

- [ ] **Step 4: Create `tests/Overflow.ChatService.Tests/Infrastructure/PostgresFixture.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Testcontainers.PostgreSql;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("Docker unavailable");

    public ChatDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ChatDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build();
        await _container.StartAsync();

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
```

- [ ] **Step 5: Write the integration test**

`tests/Overflow.ChatService.Tests/Integration/ChatDbContextTests.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ChatDbContextTests(PostgresFixture pg)
{
    [DockerFact]
    public async Task FullTextSearch_MatchesTitleAndMessageContent()
    {
        var user = $"u-{Guid.NewGuid():N}";
        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            var topic = new Topic { UserId = user, DefaultModelId = "m", Title = "Kubernetes ingress", CreatedAt = now, UpdatedAt = now };
            topic.Messages.Add(new Message { Role = MessageRole.User, Content = "How do I tune Postgres vacuum?", CreatedAt = now });
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var byTitle = await read.Topics.CountAsync(t => t.UserId == user &&
            t.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, "ingress")));
        var byMessage = await read.Messages.CountAsync(m =>
            m.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, "vacuum")));

        Assert.Equal(1, byTitle);
        Assert.True(byMessage >= 1);
    }

    [DockerFact]
    public async Task DeletingTopic_CascadesToMessages()
    {
        var user = $"u-{Guid.NewGuid():N}";
        Guid topicId;
        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            var topic = new Topic { UserId = user, DefaultModelId = "m", CreatedAt = now, UpdatedAt = now };
            topic.Messages.Add(new Message { Role = MessageRole.User, Content = "hi", CreatedAt = now });
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
            topicId = topic.Id;
        }

        await using (var db = pg.CreateDbContext())
        {
            await db.Topics.Where(t => t.Id == topicId).ExecuteDeleteAsync();
        }

        await using var read = pg.CreateDbContext();
        Assert.Equal(0, await read.Messages.CountAsync(m => m.TopicId == topicId));
    }
}
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter ChatDbContextTests`
Expected with Docker running: `Passed: 2`. Without Docker: `Skipped: 2`. Report the skip explicitly in that case.

- [ ] **Step 7: Commit**

```bash
git add Overflow.ChatService/Models Overflow.ChatService/Data tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add topic/message model with full-text search and migration"
```

---

### Task 5: Options and `ModelRegistry`

**Files:**
- Create: `Overflow.ChatService/Options/ChatServiceOptions.cs`, `ChatModelsOptions.cs`, `OllamaProviderOptions.cs`, `OptionsRegistration.cs`
- Create: `Overflow.ChatService/Llm/IModelRegistry.cs`, `ModelRegistry.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/ModelRegistryTests.cs`

- [ ] **Step 1: Write the failing tests**

`tests/Overflow.ChatService.Tests/Unit/ModelRegistryTests.cs`:

```csharp
using Overflow.ChatService.Llm;
using Overflow.ChatService.Options;
using OllamaSharp.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ModelRegistryTests
{
    private static ModelRegistry Create() => new(
        Microsoft.Extensions.Options.Options.Create(new ChatModelsOptions
        {
            Default = "qwen3.5:4b",
            Models =
            [
                new ChatModelOptions { Id = "qwen3.5:4b", Provider = "ollama", DisplayName = "Qwen", ContextWindow = 32768 },
                new ChatModelOptions { Id = "llama3.2:3b", Provider = "ollama", DisplayName = "Llama", ContextWindow = 8192 },
            ],
        }),
        Microsoft.Extensions.Options.Options.Create(new OllamaProviderOptions { Url = "http://localhost:11434" }));

    [Fact]
    public void Find_ReturnsConfiguredModel_OrNull()
    {
        using var registry = Create();
        Assert.Equal(8192, registry.Find("llama3.2:3b")!.ContextWindow);
        Assert.Null(registry.Find("gpt-x"));
    }

    [Fact]
    public void GetClient_IsCachedPerModel()
    {
        using var registry = Create();
        Assert.Same(registry.GetClient("qwen3.5:4b"), registry.GetClient("qwen3.5:4b"));
    }

    [Fact]
    public void GetClient_ThrowsForUnknownModel()
    {
        using var registry = Create();
        Assert.Throws<ArgumentException>(() => registry.GetClient("gpt-x"));
    }

    [Fact]
    public void CreateOptions_SetsModel_MaxTokens_AndDisablesThinking()
    {
        using var registry = Create();
        var options = registry.CreateOptions("qwen3.5:4b", 512);

        Assert.Equal("qwen3.5:4b", options.ModelId);
        Assert.Equal(512, options.MaxOutputTokens);
        Assert.NotNull(options.AdditionalProperties);
        Assert.Equal(false, options.AdditionalProperties![OllamaOption.Think.Name]);
    }

    [Fact]
    public void Validator_RejectsDefaultNotInList()
    {
        var result = new ChatModelsOptionsValidator().Validate(null, new ChatModelsOptions
        {
            Default = "missing",
            Models = [new ChatModelOptions { Id = "a", Provider = "ollama", DisplayName = "A", ContextWindow = 1000 }],
        });
        Assert.True(result.Failed);
    }

    [Fact]
    public void Validator_RejectsUnsupportedProvider()
    {
        var result = new ChatModelsOptionsValidator().Validate(null, new ChatModelsOptions
        {
            Default = "a",
            Models = [new ChatModelOptions { Id = "a", Provider = "openai", DisplayName = "A", ContextWindow = 1000 }],
        });
        Assert.True(result.Failed);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter ModelRegistryTests`
Expected: build errors (types not found).

- [ ] **Step 3: Implement the options**

`Overflow.ChatService/Options/ChatServiceOptions.cs`:

```csharp
using System.ComponentModel.DataAnnotations;

namespace Overflow.ChatService.Options;

public sealed class ChatServiceOptions
{
    public const string SectionName = "Chat";

    [Range(1, 200_000)] public int MaxMessageChars { get; set; } = 16_000;
    [Range(0, 100_000)] public int ReserveTokens { get; set; } = 2048;
    [Range(16, 32_000)] public int MaxOutputTokens { get; set; } = 2048;
    [Range(1, 600)] public int TtftTimeoutSeconds { get; set; } = 60;
    [Range(1, 3600)] public int TotalTimeoutSeconds { get; set; } = 300;
    [Range(1, 10_000)] public int MessagesPerMinute { get; set; } = 20;
    [Range(1, 100_000)] public int MessagesPerDay { get; set; } = 500;
    [Required] public string SystemPrompt { get; set; } = "You are a helpful assistant.";
}
```

`Overflow.ChatService/Options/ChatModelsOptions.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Overflow.ChatService.Options;

public sealed class ChatModelsOptions
{
    public const string SectionName = "ChatModels";

    [Required] public string Default { get; set; } = "";
    [MinLength(1)] public List<ChatModelOptions> Models { get; set; } = [];
}

public sealed class ChatModelOptions
{
    [Required] public string Id { get; set; } = "";
    [Required] public string Provider { get; set; } = "";
    [Required] public string DisplayName { get; set; } = "";
    [Range(512, 2_000_000)] public int ContextWindow { get; set; }
}

public static class ChatProviders
{
    public const string Ollama = "ollama";
    public static readonly IReadOnlySet<string> Supported = new HashSet<string> { Ollama };
}

public sealed class ChatModelsOptionsValidator : IValidateOptions<ChatModelsOptions>
{
    public ValidateOptionsResult Validate(string? name, ChatModelsOptions options)
    {
        if (options.Models.All(m => m.Id != options.Default))
        {
            return ValidateOptionsResult.Fail($"ChatModels:Default '{options.Default}' is not in ChatModels:Models.");
        }

        var unsupported = options.Models.Where(m => !ChatProviders.Supported.Contains(m.Provider)).Select(m => m.Id).ToList();
        if (unsupported.Count > 0)
        {
            return ValidateOptionsResult.Fail($"Unsupported provider for model(s): {string.Join(", ", unsupported)}.");
        }

        var duplicates = options.Models.GroupBy(m => m.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        return duplicates.Count > 0
            ? ValidateOptionsResult.Fail($"Duplicate model id(s): {string.Join(", ", duplicates)}.")
            : ValidateOptionsResult.Success;
    }
}
```

`Overflow.ChatService/Options/OllamaProviderOptions.cs`:

```csharp
using System.ComponentModel.DataAnnotations;

namespace Overflow.ChatService.Options;

public sealed class OllamaProviderOptions
{
    public const string SectionName = "ChatProviders:Ollama";

    [Required, Url] public string Url { get; set; } = "";
}
```

`Overflow.ChatService/Options/OptionsRegistration.cs`:

```csharp
using Microsoft.Extensions.Options;

namespace Overflow.ChatService.Options;

public static class OptionsRegistration
{
    public static IServiceCollection AddChatOptions(this IServiceCollection services)
    {
        services.AddOptions<ChatServiceOptions>().BindConfiguration(ChatServiceOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ChatModelsOptions>().BindConfiguration(ChatModelsOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IValidateOptions<ChatModelsOptions>, ChatModelsOptionsValidator>();
        services.AddOptions<OllamaProviderOptions>().BindConfiguration(OllamaProviderOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        return services;
    }
}
```

- [ ] **Step 4: Implement the registry**

`Overflow.ChatService/Llm/IModelRegistry.cs`:

```csharp
using Microsoft.Extensions.AI;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public interface IModelRegistry
{
    string DefaultModelId { get; }
    IReadOnlyList<ChatModelOptions> Models { get; }
    ChatModelOptions? Find(string modelId);
    IChatClient GetClient(string modelId);
    ChatOptions CreateOptions(string modelId, int maxOutputTokens);
}
```

`Overflow.ChatService/Llm/ModelRegistry.cs`:

```csharp
using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public sealed class ModelRegistry : IModelRegistry, IDisposable
{
    private readonly ChatModelsOptions _options;
    private readonly HttpClient _ollamaHttp;
    private readonly ConcurrentDictionary<string, IChatClient> _clients = new();

    public ModelRegistry(IOptions<ChatModelsOptions> models, IOptions<OllamaProviderOptions> ollama)
    {
        _options = models.Value;
        // Deliberately NOT from IHttpClientFactory: AddServiceDefaults() attaches the standard
        // resilience handler (30 s total timeout) to factory clients, which would cut long streams.
        // Timeouts are enforced per generation by GenerationRunner instead.
        _ollamaHttp = new HttpClient
        {
            BaseAddress = new Uri(ollama.Value.Url),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public string DefaultModelId => _options.Default;

    public IReadOnlyList<ChatModelOptions> Models => _options.Models;

    public ChatModelOptions? Find(string modelId) => _options.Models.FirstOrDefault(m => m.Id == modelId);

    public IChatClient GetClient(string modelId)
    {
        var model = Find(modelId) ?? throw new ArgumentException($"Unknown model '{modelId}'.", nameof(modelId));
        return _clients.GetOrAdd(model.Id, id => model.Provider switch
        {
            ChatProviders.Ollama => new OllamaApiClient(_ollamaHttp, id),
            _ => throw new InvalidOperationException($"Unsupported provider '{model.Provider}'."),
        });
    }

    public ChatOptions CreateOptions(string modelId, int maxOutputTokens)
    {
        var options = new ChatOptions { ModelId = modelId, MaxOutputTokens = maxOutputTokens };
        // Reasoning models (qwen3.x) otherwise spend the whole budget "thinking" and return empty content.
        options.AddOllamaOption(OllamaOption.Think, false);
        return options;
    }

    public void Dispose() => _ollamaHttp.Dispose();
}
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter ModelRegistryTests`
Expected: `Passed: 6`. If `CreateOptions_…DisablesThinking` fails because the key differs, inspect `options.AdditionalProperties.Keys` and assert on the key that OllamaSharp writes. The point of the test is that thinking is switched off.

- [ ] **Step 6: Commit**

```bash
git add Overflow.ChatService/Options Overflow.ChatService/Llm tests/Overflow.ChatService.Tests/Unit/ModelRegistryTests.cs
git commit -m "feat(chat): add model registry and options"
```

---

### Task 6: `TokenEstimator` and `ContextBuilder`

**Files:**
- Create: `Overflow.ChatService/Llm/TokenEstimator.cs`, `ContextBuilder.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/ContextBuilderTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ContextBuilderTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Message User(string text, int minute) =>
        new() { Role = MessageRole.User, Content = text, CreatedAt = T0.AddMinutes(minute) };

    private static Message Assistant(string text, Guid parent, int minute) =>
        new() { Role = MessageRole.Assistant, Content = text, ParentMessageId = parent, CreatedAt = T0.AddMinutes(minute) };

    [Fact]
    public void TokenEstimator_UsesFourCharsPerToken_RoundingUp()
    {
        Assert.Equal(0, TokenEstimator.Estimate(""));
        Assert.Equal(1, TokenEstimator.Estimate("abc"));
        Assert.Equal(2, TokenEstimator.Estimate("abcde"));
    }

    [Fact]
    public void Build_StartsWithSystemPrompt_ThenHistoryInOrder()
    {
        var u1 = User("hi", 0);
        var a1 = Assistant("hello", u1.Id, 1);
        var u2 = User("how are you?", 2);

        var ctx = ContextBuilder.Build([u1, a1, u2], "SYS", contextWindow: 10_000, reserveTokens: 0);

        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User], ctx.Select(m => m.Role));
        Assert.Equal(["SYS", "hi", "hello", "how are you?"], ctx.Select(m => m.Text));
    }

    [Fact]
    public void Build_KeepsOnlyLatestVariantOfRegeneratedAnswer()
    {
        var u1 = User("q", 0);
        var old = Assistant("first try", u1.Id, 1);
        var latest = Assistant("second try", u1.Id, 2);
        var u2 = User("follow-up", 3);

        var ctx = ContextBuilder.Build([u1, old, latest, u2], "S", 10_000, 0);

        Assert.DoesNotContain(ctx, m => m.Text == "first try");
        Assert.Contains(ctx, m => m.Text == "second try");
    }

    [Fact]
    public void Build_DropsEmptyAssistantMessages()
    {
        var u1 = User("q", 0);
        var empty = Assistant("", u1.Id, 1);
        var u2 = User("again", 2);

        var ctx = ContextBuilder.Build([u1, empty, u2], "S", 10_000, 0);

        Assert.Equal(3, ctx.Count); // system + 2 users
    }

    [Fact]
    public void Build_TrimsOldestMessagesToFitBudget()
    {
        var old = User(new string('a', 400), 0);   // 100 tokens + 4 overhead
        var recent = User(new string('b', 40), 1); // 10 tokens + 4 overhead

        // window 40, reserve 0, system "S" = 1 + 4 → budget 35: only `recent` (14) fits
        var ctx = ContextBuilder.Build([old, recent], "S", contextWindow: 40, reserveTokens: 0);

        Assert.Equal(2, ctx.Count);
        Assert.Equal(recent.Content, ctx[1].Text);
    }

    [Fact]
    public void Build_AlwaysKeepsTheLatestMessage_EvenIfOverBudget()
    {
        var huge = User(new string('x', 10_000), 0);

        var ctx = ContextBuilder.Build([huge], "S", contextWindow: 100, reserveTokens: 50);

        Assert.Equal(2, ctx.Count);
        Assert.Equal(huge.Content, ctx[1].Text);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter ContextBuilderTests`
Expected: build errors (types not found).

- [ ] **Step 3: Implement**

`Overflow.ChatService/Llm/TokenEstimator.cs`:

```csharp
namespace Overflow.ChatService.Llm;

/// <summary>Cheap provider-agnostic token estimate (~4 characters per token).</summary>
public static class TokenEstimator
{
    public static int Estimate(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / 4.0);
}
```

`Overflow.ChatService/Llm/ContextBuilder.cs`:

```csharp
using Microsoft.Extensions.AI;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm;

public static class ContextBuilder
{
    public const int PerMessageOverheadTokens = 4;

    /// <param name="history">Topic messages ordered by CreatedAt, ending with the user message to answer.</param>
    public static IReadOnlyList<ChatMessage> Build(
        IReadOnlyList<Message> history, string systemPrompt, int contextWindow, int reserveTokens)
    {
        var turns = CollapseVariants(history);
        var budget = contextWindow - reserveTokens - TokenEstimator.Estimate(systemPrompt) - PerMessageOverheadTokens;

        var picked = new List<Message>();
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            var cost = TokenEstimator.Estimate(turns[i].Content) + PerMessageOverheadTokens;
            if (picked.Count > 0 && cost > budget)
            {
                break;
            }

            picked.Add(turns[i]);
            budget -= cost;
        }

        picked.Reverse();

        var result = new List<ChatMessage>(picked.Count + 1) { new(ChatRole.System, systemPrompt) };
        result.AddRange(picked.Select(m =>
            new ChatMessage(m.Role == MessageRole.Assistant ? ChatRole.Assistant : ChatRole.User, m.Content)));
        return result;
    }

    /// <summary>User messages plus, per user message, only the latest non-empty assistant reply.</summary>
    internal static List<Message> CollapseVariants(IReadOnlyList<Message> history)
    {
        var latestReplyByParent = history
            .Where(m => m.Role == MessageRole.Assistant && m.ParentMessageId is not null && !string.IsNullOrWhiteSpace(m.Content))
            .GroupBy(m => m.ParentMessageId!.Value)
            .ToDictionary(g => g.Key, g => g.MaxBy(m => m.CreatedAt)!.Id);

        return history
            .Where(m => m.Role == MessageRole.User
                        || (m.Role == MessageRole.Assistant
                            && m.ParentMessageId is { } parent
                            && latestReplyByParent.TryGetValue(parent, out var keepId)
                            && keepId == m.Id))
            .OrderBy(m => m.CreatedAt)
            .ToList();
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter ContextBuilderTests`
Expected: `Passed: 6`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/Llm/TokenEstimator.cs Overflow.ChatService/Llm/ContextBuilder.cs tests/Overflow.ChatService.Tests/Unit/ContextBuilderTests.cs
git commit -m "feat(chat): build LLM context with variant collapsing and token budget"
```

---

### Task 7: `TitlePrompt`

**Files:**
- Create: `Overflow.ChatService/Llm/TitlePrompt.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/TitlePromptTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;

namespace Overflow.ChatService.Tests.Unit;

public class TitlePromptTests
{
    [Theory]
    [InlineData("\"Fixing EF migrations.\"", "Fixing EF migrations")]
    [InlineData("Title: Docker networking basics", "Docker networking basics")]
    [InlineData("**Kubernetes probes**", "Kubernetes probes")]
    [InlineData("Line one\nLine two", "Line one")]
    [InlineData("  spaced    out   title  ", "spaced out title")]
    public void Clean_NormalisesModelOutput(string raw, string expected)
    {
        Assert.Equal(expected, TitlePrompt.Clean(raw));
    }

    [Fact]
    public void Clean_CapsWordCount()
    {
        Assert.Equal("one two three four five six seven eight",
            TitlePrompt.Clean("one two three four five six seven eight nine ten"));
    }

    [Fact]
    public void Clean_CapsLength()
    {
        var title = TitlePrompt.Clean(new string('a', 200));
        Assert.Equal(TitlePrompt.MaxLength, title!.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void Clean_ReturnsNullForEmpty(string? raw)
    {
        Assert.Null(TitlePrompt.Clean(raw));
    }

    [Fact]
    public void Build_ProducesSystemAndUserMessages_WithTruncatedInputs()
    {
        var messages = TitlePrompt.Build(new string('q', 5000), "answer");

        Assert.Equal([ChatRole.System, ChatRole.User], messages.Select(m => m.Role));
        Assert.True(messages[1].Text.Length < 2500);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter TitlePromptTests`
Expected: build error (`TitlePrompt` not found).

- [ ] **Step 3: Implement `Overflow.ChatService/Llm/TitlePrompt.cs`**

```csharp
using Microsoft.Extensions.AI;

namespace Overflow.ChatService.Llm;

public static class TitlePrompt
{
    public const int MaxWords = 8;
    public const int MaxLength = 60;
    private const int MaxInputChars = 1000;

    private static readonly char[] QuoteChars = ['"', '\'', '`', '*', '«', '»', '“', '”'];
    private static readonly char[] TrailingPunctuation = ['.', '!', '?', ':', ';', ','];

    public static IReadOnlyList<ChatMessage> Build(string userText, string assistantText) =>
    [
        new(ChatRole.System,
            "You write short chat titles. Reply with a title of at most 8 words, in the language of the " +
            "conversation, with no quotes and no trailing punctuation. Reply with the title only."),
        new(ChatRole.User,
            $"User: {Truncate(userText)}\nAssistant: {Truncate(assistantText)}\n\nTitle:"),
    ];

    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var line = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "";
        if (line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase))
        {
            line = line["Title:".Length..];
        }

        line = line.Trim().Trim(QuoteChars).TrimEnd(TrailingPunctuation).Trim(QuoteChars).Trim();

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return null;
        }

        var title = string.Join(' ', words.Take(MaxWords));
        return title.Length > MaxLength ? title[..MaxLength].TrimEnd() : title;
    }

    private static string Truncate(string text) =>
        text.Length <= MaxInputChars ? text : text[..MaxInputChars] + "…";
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter TitlePromptTests`
Expected: `Passed: 12`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/Llm/TitlePrompt.cs tests/Overflow.ChatService.Tests/Unit/TitlePromptTests.cs
git commit -m "feat(chat): add title prompt and output normaliser"
```

---

### Task 8: Errors, HTTP mapping, cursor

**Files:**
- Create: `Overflow.ChatService/DomainErrors.cs`, `Http/ChatErrorHttpExtensions.cs`, `Features/Topics/TopicCursor.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/ChatErrorHttpTests.cs`, `Unit/TopicCursorTests.cs`

- [ ] **Step 1: Write the failing tests**

`Unit/ChatErrorHttpTests.cs`:

```csharp
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Http;

namespace Overflow.ChatService.Tests.Unit;

public class ChatErrorHttpTests
{
    private static async Task<HttpContext> Execute(ChatError error)
    {
        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        ctx.Response.Body = new MemoryStream();
        await error.ToHttpResult(ctx.Response).ExecuteAsync(ctx);
        return ctx;
    }

    [Fact]
    public async Task NotFound_Maps404()
    {
        Assert.Equal(404, (await Execute(DomainErrors.TopicNotFound)).Response.StatusCode);
    }

    [Fact]
    public async Task Validation_Maps400()
    {
        Assert.Equal(400, (await Execute(DomainErrors.UnknownModel)).Response.StatusCode);
    }

    [Fact]
    public async Task Conflict_Maps409()
    {
        Assert.Equal(409, (await Execute(DomainErrors.GenerationInProgress)).Response.StatusCode);
    }

    [Fact]
    public async Task RateLimited_Maps429_WithRetryAfterRoundedUp()
    {
        var ctx = await Execute(DomainErrors.RateLimited(TimeSpan.FromMilliseconds(1500)));
        Assert.Equal(429, ctx.Response.StatusCode);
        Assert.Equal("2", ctx.Response.Headers.RetryAfter.ToString());
    }
}
```

`Unit/TopicCursorTests.cs`:

```csharp
using Overflow.ChatService.Features.Topics;

namespace Overflow.ChatService.Tests.Unit;

public class TopicCursorTests
{
    [Fact]
    public void RoundTrips()
    {
        var at = new DateTime(2026, 12, 9, 10, 11, 12, DateTimeKind.Utc).AddTicks(1230);
        Assert.Equal(at, TopicCursor.Decode(TopicCursor.Encode(at)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("-5")]
    public void Decode_ReturnsNullForInvalid(string? cursor)
    {
        Assert.Null(TopicCursor.Decode(cursor));
    }

    [Fact]
    public void Decode_ReturnsUtcKind()
    {
        Assert.Equal(DateTimeKind.Utc, TopicCursor.Decode(TopicCursor.Encode(DateTime.UtcNow))!.Value.Kind);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "ChatErrorHttpTests|TopicCursorTests"`
Expected: build errors.

- [ ] **Step 3: Implement**

`Overflow.ChatService/DomainErrors.cs`:

```csharp
namespace Overflow.ChatService;

public enum ChatErrorKind { Validation, NotFound, Conflict, RateLimited }

public sealed record ChatError(ChatErrorKind Kind, string Code, string Message, TimeSpan? RetryAfter = null);

public static class DomainErrors
{
    public static readonly ChatError TopicNotFound = new(ChatErrorKind.NotFound, "topic_not_found", "Topic not found.");
    public static readonly ChatError MessageNotFound = new(ChatErrorKind.NotFound, "message_not_found", "Message not found.");
    public static readonly ChatError UnknownModel = new(ChatErrorKind.Validation, "unknown_model", "Unknown model.");
    public static readonly ChatError ContentRequired = new(ChatErrorKind.Validation, "content_required", "Message cannot be empty.");
    public static readonly ChatError ContentTooLong = new(ChatErrorKind.Validation, "content_too_long", "Message is too long.");
    public static readonly ChatError TitleInvalid = new(ChatErrorKind.Validation, "title_invalid", "Title must be 1–120 characters.");
    public static readonly ChatError NotLatestTurn = new(ChatErrorKind.Validation, "not_latest_turn", "Only the latest answer can be regenerated.");
    public static readonly ChatError NotAssistantMessage = new(ChatErrorKind.Validation, "not_assistant_message", "Only assistant messages can be rated.");
    public static readonly ChatError GenerationInProgress = new(ChatErrorKind.Conflict, "generation_in_progress", "A reply is already being generated.");

    public static ChatError RateLimited(TimeSpan retryAfter) =>
        new(ChatErrorKind.RateLimited, "rate_limited", "Too many messages. Try again later.", retryAfter);
}
```

`Overflow.ChatService/Http/ChatErrorHttpExtensions.cs`:

```csharp
using System.Globalization;

namespace Overflow.ChatService.Http;

public static class ChatErrorHttpExtensions
{
    public static IResult ToHttpResult(this ChatError error, HttpResponse response)
    {
        var body = new { code = error.Code, message = error.Message };
        switch (error.Kind)
        {
            case ChatErrorKind.NotFound:
                return Results.NotFound(body);
            case ChatErrorKind.Conflict:
                return Results.Conflict(body);
            case ChatErrorKind.RateLimited:
                if (error.RetryAfter is { } retry)
                {
                    var seconds = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds));
                    response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }
                return Results.Json(body, statusCode: StatusCodes.Status429TooManyRequests);
            default:
                return Results.BadRequest(body);
        }
    }
}
```

`Overflow.ChatService/Features/Topics/TopicCursor.cs`:

```csharp
using System.Globalization;

namespace Overflow.ChatService.Features.Topics;

/// <summary>Opaque keyset cursor over Topic.UpdatedAt (descending).</summary>
public static class TopicCursor
{
    public static string Encode(DateTime updatedAt) =>
        updatedAt.Ticks.ToString(CultureInfo.InvariantCulture);

    public static DateTime? Decode(string? cursor)
    {
        if (!long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new DateTime(ticks, DateTimeKind.Utc);
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter "ChatErrorHttpTests|TopicCursorTests"`
Expected: `Passed: 10`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/DomainErrors.cs Overflow.ChatService/Http Overflow.ChatService/Features/Topics/TopicCursor.cs tests/Overflow.ChatService.Tests/Unit
git commit -m "feat(chat): add domain errors, HTTP mapping and topic cursor"
```

---

### Task 9: Transactional publisher and test fakes

**Files:**
- Create: `Overflow.ChatService/Infrastructure/ITransactionalPublisher.cs`, `WolverineTransactionalPublisher.cs`
- Create: `tests/Overflow.ChatService.Tests/Infrastructure/Fakes.cs`

- [ ] **Step 1: Create the abstraction**

`Overflow.ChatService/Infrastructure/ITransactionalPublisher.cs`:

```csharp
using Microsoft.EntityFrameworkCore;

namespace Overflow.ChatService.Infrastructure;

/// <summary>Saves pending EF changes and publishes integration events in one transaction (outbox).</summary>
public interface ITransactionalPublisher
{
    Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct);
}
```

`Overflow.ChatService/Infrastructure/WolverineTransactionalPublisher.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace Overflow.ChatService.Infrastructure;

public sealed class WolverineTransactionalPublisher(IDbContextOutbox outbox) : ITransactionalPublisher
{
    public async Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct)
    {
        outbox.Enroll(db);
        foreach (var @event in events)
        {
            await outbox.PublishAsync(@event);
        }

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
    }
}
```

Build: `dotnet build Overflow.ChatService`. If WolverineFx 6.68 does not expose the non-generic `IDbContextOutbox.Enroll(DbContext)`, switch to the generic form: inject `IDbContextOutbox<ChatDbContext> outbox`, change the parameter type to `ChatDbContext db`, and drop `Enroll`, because the generic outbox owns its context. Then register `ChatDbContext` resolution in handlers through `outbox.DbContext`. Keep the interface signature the same so the rest of the plan is unaffected.

- [ ] **Step 2: Create shared test fakes**

`tests/Overflow.ChatService.Tests/Infrastructure/Fakes.cs`:

```csharp
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class FakePublisher : ITransactionalPublisher
{
    public List<object> Published { get; } = [];

    public async Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        Published.AddRange(events);
    }
}

public sealed class FakeChatClient : IChatClient
{
    public Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> Stream { get; set; } =
        ct => Updates(ct, "Hello");

    public string ResponseText { get; set; } = "Fake title";

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText)));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) => Stream(cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }

    public static async IAsyncEnumerable<ChatResponseUpdate> Updates(
        [EnumeratorCancellation] CancellationToken ct, params string[] chunks)
    {
        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
        }
    }

    public static ChatResponseUpdate Usage(long input, long output) =>
        new() { Contents = [new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output })] };
}

public sealed class FakeModelRegistry(FakeChatClient client) : IModelRegistry
{
    public const string ModelA = "model-a";
    public const string ModelB = "model-b";

    public string DefaultModelId => ModelA;

    public IReadOnlyList<ChatModelOptions> Models { get; } =
    [
        new() { Id = ModelA, Provider = "ollama", DisplayName = "A", ContextWindow = 8192 },
        new() { Id = ModelB, Provider = "ollama", DisplayName = "B", ContextWindow = 8192 },
    ];

    public ChatModelOptions? Find(string modelId) => Models.FirstOrDefault(m => m.Id == modelId);

    public IChatClient GetClient(string modelId) =>
        Find(modelId) is null ? throw new ArgumentException(modelId) : client;

    public ChatOptions CreateOptions(string modelId, int maxOutputTokens) =>
        new() { ModelId = modelId, MaxOutputTokens = maxOutputTokens };
}
```

(`IRateLimiter`/`IGenerationLock` fakes are added to this file in Task 10.)

- [ ] **Step 3: Build**

Run: `dotnet build Overflow.slnx`
Expected: `Build succeeded`.

- [ ] **Step 4: Commit**

```bash
git add Overflow.ChatService/Infrastructure tests/Overflow.ChatService.Tests/Infrastructure/Fakes.cs
git commit -m "feat(chat): add transactional publisher over Wolverine EF outbox"
```

---

### Task 10: Redis rate limiter and generation lock

**Files:**
- Create: `Overflow.ChatService/Infrastructure/RedisKeys.cs`, `IRateLimiter.cs`, `RedisRateLimiter.cs`, `IGenerationLock.cs`, `RedisGenerationLock.cs`
- Modify: `tests/Overflow.ChatService.Tests/Infrastructure/Fakes.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/RedisLimitsTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.Extensions.Hosting.Internal;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(RedisCollection.Name)]
public class RedisLimitsTests(RedisFixture redis)
{
    private static readonly HostingEnvironment Env = new() { EnvironmentName = "Test" };

    private RedisRateLimiter Limiter(int perMinute, int perDay) => new(
        redis.Redis,
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { MessagesPerMinute = perMinute, MessagesPerDay = perDay }),
        TimeProvider.System,
        new RedisKeys(Env));

    [DockerFact]
    public async Task RateLimiter_AllowsUpToMinuteLimit_ThenDeniesWithRetryAfter()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var limiter = Limiter(perMinute: 2, perDay: 100);

        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        var third = await limiter.TryAcquireAsync(user, default);

        Assert.False(third.Allowed);
        Assert.InRange(third.RetryAfter, TimeSpan.FromMilliseconds(1), TimeSpan.FromMinutes(1));
    }

    [DockerFact]
    public async Task RateLimiter_EnforcesDayLimit()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var limiter = Limiter(perMinute: 100, perDay: 1);

        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        var second = await limiter.TryAcquireAsync(user, default);

        Assert.False(second.Allowed);
        Assert.True(second.RetryAfter > TimeSpan.FromHours(23));
    }

    [DockerFact]
    public async Task RateLimiter_IsPerUser()
    {
        var limiter = Limiter(perMinute: 1, perDay: 100);
        Assert.True((await limiter.TryAcquireAsync($"a-{Guid.NewGuid():N}", default)).Allowed);
        Assert.True((await limiter.TryAcquireAsync($"b-{Guid.NewGuid():N}", default)).Allowed);
    }

    [DockerFact]
    public async Task GenerationLock_IsExclusive_AndReleasedOnDispose()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var gate = new RedisGenerationLock(redis.Redis,
            Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { TotalTimeoutSeconds = 60 }),
            new RedisKeys(Env));

        var first = await gate.TryAcquireAsync(user, default);
        Assert.NotNull(first);
        Assert.Null(await gate.TryAcquireAsync(user, default));

        await first!.DisposeAsync();
        var again = await gate.TryAcquireAsync(user, default);
        Assert.NotNull(again);
        await again!.DisposeAsync();
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter RedisLimitsTests`
Expected: build errors.

- [ ] **Step 3: Implement**

`Overflow.ChatService/Infrastructure/RedisKeys.cs`:

```csharp
namespace Overflow.ChatService.Infrastructure;

/// <summary>Environment-prefixed keys so staging and production never collide on the shared Redis.</summary>
public sealed class RedisKeys(IHostEnvironment env)
{
    private readonly string _prefix = $"{env.EnvironmentName.ToLowerInvariant()}:chat:";

    public string MinuteWindow(string userId) => $"{_prefix}rl:min:{userId}";
    public string DayWindow(string userId) => $"{_prefix}rl:day:{userId}";
    public string GenerationLock(string userId) => $"{_prefix}lock:{userId}";
}
```

`Overflow.ChatService/Infrastructure/IRateLimiter.cs`:

```csharp
namespace Overflow.ChatService.Infrastructure;

public readonly record struct RateLimitDecision(bool Allowed, TimeSpan RetryAfter);

public interface IRateLimiter
{
    /// <summary>Counts one message against the user's minute and day windows if both have room.</summary>
    Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct);
}
```

`Overflow.ChatService/Infrastructure/RedisRateLimiter.cs`:

```csharp
using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;
using StackExchange.Redis;

namespace Overflow.ChatService.Infrastructure;

public sealed class RedisRateLimiter(
    IConnectionMultiplexer redis,
    IOptions<ChatServiceOptions> options,
    TimeProvider time,
    RedisKeys keys) : IRateLimiter
{
    private const long DayMs = 86_400_000;

    // Sliding windows as sorted sets (score = epoch ms). Atomic check-and-add.
    private const string Script = """
        local now = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], 0, now - 60000)
        redis.call('ZREMRANGEBYSCORE', KEYS[2], 0, now - 86400000)
        if redis.call('ZCARD', KEYS[1]) >= tonumber(ARGV[3]) then
          local oldest = redis.call('ZRANGE', KEYS[1], 0, 0, 'WITHSCORES')
          return {0, tonumber(oldest[2]) + 60000 - now}
        end
        if redis.call('ZCARD', KEYS[2]) >= tonumber(ARGV[4]) then
          local oldest = redis.call('ZRANGE', KEYS[2], 0, 0, 'WITHSCORES')
          return {0, tonumber(oldest[2]) + 86400000 - now}
        end
        redis.call('ZADD', KEYS[1], now, ARGV[2])
        redis.call('ZADD', KEYS[2], now, ARGV[2])
        redis.call('PEXPIRE', KEYS[1], 60000)
        redis.call('PEXPIRE', KEYS[2], 86400000)
        return {1, 0}
        """;

    public async Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct)
    {
        var opts = options.Value;
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var member = $"{now}:{Guid.NewGuid():N}";

        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(
            Script,
            [keys.MinuteWindow(userId), keys.DayWindow(userId)],
            [now, member, opts.MessagesPerMinute, opts.MessagesPerDay]))!;

        var allowed = (long)result[0] == 1;
        var retryMs = Math.Clamp((long)result[1], 0, DayMs);
        return new RateLimitDecision(allowed, TimeSpan.FromMilliseconds(allowed ? 0 : Math.Max(retryMs, 1)));
    }
}
```

`Overflow.ChatService/Infrastructure/IGenerationLock.cs`:

```csharp
namespace Overflow.ChatService.Infrastructure;

public interface IGenerationLock
{
    /// <summary>Returns a lease (dispose to release) or null if the user already has a generation running.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct);
}
```

`Overflow.ChatService/Infrastructure/RedisGenerationLock.cs`:

```csharp
using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;
using StackExchange.Redis;

namespace Overflow.ChatService.Infrastructure;

public sealed class RedisGenerationLock(
    IConnectionMultiplexer redis,
    IOptions<ChatServiceOptions> options,
    RedisKeys keys) : IGenerationLock
{
    private const string ReleaseScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
          return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    public async Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct)
    {
        var key = keys.GenerationLock(userId);
        var token = Guid.NewGuid().ToString("N");
        // TTL slightly above the generation timeout so a crashed pod never blocks a user forever.
        var ttl = TimeSpan.FromSeconds(options.Value.TotalTimeoutSeconds + 30);

        var acquired = await redis.GetDatabase().StringSetAsync(key, token, ttl, When.NotExists);
        return acquired ? new Lease(redis, key, token) : null;
    }

    private sealed class Lease(IConnectionMultiplexer redis, string key, string token) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            await redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, [key], [token]);
        }
    }
}
```

Append the fakes to `tests/Overflow.ChatService.Tests/Infrastructure/Fakes.cs`:

```csharp
public sealed class FakeRateLimiter : IRateLimiter
{
    public RateLimitDecision Next { get; set; } = new(true, TimeSpan.Zero);
    public Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct) => Task.FromResult(Next);
}

public sealed class FakeGenerationLock : IGenerationLock
{
    public bool Busy { get; set; }
    public int Released { get; private set; }

    public Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct) =>
        Task.FromResult<IAsyncDisposable?>(Busy ? null : new Lease(this));

    private sealed class Lease(FakeGenerationLock owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            owner.Released++;
            return ValueTask.CompletedTask;
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter RedisLimitsTests`
Expected with Docker: `Passed: 4`. Without Docker: `Skipped: 4`. Report the skip explicitly.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/Infrastructure tests/Overflow.ChatService.Tests
git commit -m "feat(chat): add Redis sliding-window quotas and per-user generation lock"
```

---

### Task 11: Topic commands and queries

**Files:**
- Create: `Overflow.ChatService/DTOs/TopicDtos.cs`
- Create: `Overflow.ChatService/Features/Topics/Commands/CreateTopic.cs`, `UpdateTopic.cs`, `DeleteTopic.cs`
- Create: `Overflow.ChatService/Features/Topics/Queries/ListTopics.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/TopicHandlersTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class TopicHandlersTests(PostgresFixture pg)
{
    private static string NewUser() => $"u-{Guid.NewGuid():N}";
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    private async Task<TopicDto> Create(string user, string? modelId = null, FakePublisher? publisher = null)
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, publisher ?? new FakePublisher(), TimeProvider.System)
            .Handle(new CreateTopicCommand(user, modelId), default);
        return result.Value;
    }

    [DockerFact]
    public async Task Create_UsesDefaultModel_AndPublishesEvent()
    {
        var publisher = new FakePublisher();
        var topic = await Create(NewUser(), publisher: publisher);

        Assert.Equal(Topic.DefaultTitle, topic.Title);
        Assert.Equal(FakeModelRegistry.ModelA, topic.DefaultModelId);
        Assert.IsType<ChatTopicCreated>(Assert.Single(publisher.Published));
    }

    [DockerFact]
    public async Task Create_RejectsUnknownModel()
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, new FakePublisher(), TimeProvider.System)
            .Handle(new CreateTopicCommand(NewUser(), "nope"), default);
        Assert.Equal(DomainErrors.UnknownModel, result.Error);
    }

    [DockerFact]
    public async Task Update_RenamesPinsAndChangesModel()
    {
        var user = NewUser();
        var topic = await Create(user);

        await using var db = pg.CreateDbContext();
        var result = await new UpdateTopicHandler(db, _models, TimeProvider.System).Handle(
            new UpdateTopicCommand(user, topic.Id, "  Renamed  ", true, FakeModelRegistry.ModelB), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Renamed", result.Value.Title);
        Assert.True(result.Value.IsPinned);
        Assert.Equal(FakeModelRegistry.ModelB, result.Value.DefaultModelId);
        var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal(TitleSource.User, stored.TitleSource);
        Assert.NotNull(stored.PinnedAt);
    }

    [DockerFact]
    public async Task Update_RejectsBlankTitle()
    {
        var user = NewUser();
        var topic = await Create(user);
        await using var db = pg.CreateDbContext();
        var result = await new UpdateTopicHandler(db, _models, TimeProvider.System)
            .Handle(new UpdateTopicCommand(user, topic.Id, "   ", null, null), default);
        Assert.Equal(DomainErrors.TitleInvalid, result.Error);
    }

    [DockerFact]
    public async Task ForeignTopic_IsNotFound_ForUpdateAndDelete()
    {
        var topic = await Create(NewUser());
        var stranger = NewUser();

        await using var db = pg.CreateDbContext();
        var update = await new UpdateTopicHandler(db, _models, TimeProvider.System)
            .Handle(new UpdateTopicCommand(stranger, topic.Id, "x", null, null), default);
        var delete = await new DeleteTopicHandler(db, new FakePublisher(), TimeProvider.System)
            .Handle(new DeleteTopicCommand(stranger, topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, update.Error);
        Assert.Equal(DomainErrors.TopicNotFound, delete.Error);
    }

    [DockerFact]
    public async Task Delete_RemovesTopic_AndPublishesEvent()
    {
        var user = NewUser();
        var topic = await Create(user);
        var publisher = new FakePublisher();

        await using var db = pg.CreateDbContext();
        var result = await new DeleteTopicHandler(db, publisher, TimeProvider.System)
            .Handle(new DeleteTopicCommand(user, topic.Id), default);

        Assert.True(result.IsSuccess);
        Assert.False(await db.Topics.AnyAsync(t => t.Id == topic.Id));
        Assert.IsType<ChatTopicDeleted>(Assert.Single(publisher.Published));
    }

    [DockerFact]
    public async Task List_ReturnsPinnedSeparately_AndPagesUnpinnedByCursor()
    {
        var user = NewUser();
        var pinned = await Create(user);
        var others = new List<TopicDto>();
        for (var i = 0; i < 3; i++)
        {
            others.Add(await Create(user));
            await Task.Delay(5);
        }

        await using (var db = pg.CreateDbContext())
        {
            await new UpdateTopicHandler(db, _models, TimeProvider.System)
                .Handle(new UpdateTopicCommand(user, pinned.Id, null, true, null), default);
        }

        await using var read = pg.CreateDbContext();
        var handler = new ListTopicsHandler(read);
        var page1 = await handler.Handle(new ListTopicsQuery(user, null, null, PageSize: 2), default);
        var page2 = await handler.Handle(new ListTopicsQuery(user, page1.NextCursor, null, PageSize: 2), default);

        Assert.Equal([pinned.Id], page1.Pinned.Select(t => t.Id));
        Assert.Equal([others[2].Id, others[1].Id], page1.Items.Select(t => t.Id));
        Assert.NotNull(page1.NextCursor);
        Assert.Empty(page2.Pinned);
        Assert.Equal([others[0].Id], page2.Items.Select(t => t.Id));
        Assert.Null(page2.NextCursor);
    }

    [DockerFact]
    public async Task List_WithQuery_SearchesTitlesAndMessages_ForOwnerOnly()
    {
        var user = NewUser();
        var byTitle = await Create(user);
        var byMessage = await Create(user);
        var foreign = await Create(NewUser());

        await using (var db = pg.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            (await db.Topics.SingleAsync(t => t.Id == byTitle.Id)).Title = "Terraform state locking";
            db.Messages.Add(new Message { TopicId = byMessage.Id, Role = MessageRole.User, Content = "terraform import question", CreatedAt = now });
            (await db.Topics.SingleAsync(t => t.Id == foreign.Id)).Title = "terraform elsewhere";
            await db.SaveChangesAsync();
        }

        await using var read = pg.CreateDbContext();
        var result = await new ListTopicsHandler(read).Handle(new ListTopicsQuery(user, null, "terraform"), default);

        Assert.Equal(
            new[] { byTitle.Id, byMessage.Id }.OrderBy(x => x),
            result.Items.Select(t => t.Id).OrderBy(x => x));
        Assert.Null(result.NextCursor);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter TopicHandlersTests`
Expected: build errors.

- [ ] **Step 3: Implement the DTOs**

`Overflow.ChatService/DTOs/TopicDtos.cs`:

```csharp
using Overflow.ChatService.Models;

namespace Overflow.ChatService.DTOs;

public record TopicDto(Guid Id, string Title, bool IsPinned, string DefaultModelId, DateTime UpdatedAt)
{
    public static TopicDto From(Topic t) => new(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt);
}

public record TopicListDto(IReadOnlyList<TopicDto> Pinned, IReadOnlyList<TopicDto> Items, string? NextCursor);

public record CreateTopicDto(string? ModelId);

public record UpdateTopicDto(string? Title, bool? IsPinned, string? DefaultModelId);
```

- [ ] **Step 4: Implement the commands**

`Overflow.ChatService/Features/Topics/Commands/CreateTopic.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Topics.Commands;

public record CreateTopicCommand(string UserId, string? ModelId) : ICommand<Result<TopicDto, ChatError>>;

public class CreateTopicHandler(
    ChatDbContext db,
    IModelRegistry models,
    ITransactionalPublisher publisher,
    TimeProvider time) : IRequestHandler<CreateTopicCommand, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(CreateTopicCommand request, CancellationToken cancellationToken)
    {
        var modelId = request.ModelId ?? models.DefaultModelId;
        if (models.Find(modelId) is null)
        {
            return DomainErrors.UnknownModel;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var topic = new Topic { UserId = request.UserId, DefaultModelId = modelId, CreatedAt = now, UpdatedAt = now };
        db.Topics.Add(topic);

        await publisher.SaveAndPublishAsync(db,
            [new ChatTopicCreated(topic.Id, topic.UserId, modelId, now)], cancellationToken);

        return TopicDto.From(topic);
    }
}
```

`Overflow.ChatService/Features/Topics/Commands/UpdateTopic.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Topics.Commands;

public record UpdateTopicCommand(string UserId, Guid TopicId, string? Title, bool? IsPinned, string? DefaultModelId)
    : ICommand<Result<TopicDto, ChatError>>;

public class UpdateTopicHandler(ChatDbContext db, IModelRegistry models, TimeProvider time)
    : IRequestHandler<UpdateTopicCommand, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(UpdateTopicCommand request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        if (request.Title is not null)
        {
            var title = request.Title.Trim();
            if (title.Length is 0 or > Topic.MaxTitleLength)
            {
                return DomainErrors.TitleInvalid;
            }

            topic.Title = title;
            topic.TitleSource = TitleSource.User;
        }

        if (request.IsPinned is { } pinned && pinned != topic.IsPinned)
        {
            topic.IsPinned = pinned;
            topic.PinnedAt = pinned ? time.GetUtcNow().UtcDateTime : null;
        }

        if (request.DefaultModelId is not null)
        {
            if (models.Find(request.DefaultModelId) is null)
            {
                return DomainErrors.UnknownModel;
            }

            topic.DefaultModelId = request.DefaultModelId;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TopicDto.From(topic);
    }
}
```

`Overflow.ChatService/Features/Topics/Commands/DeleteTopic.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Topics.Commands;

public record DeleteTopicCommand(string UserId, Guid TopicId) : ICommand<UnitResult<ChatError>>;

public class DeleteTopicHandler(ChatDbContext db, ITransactionalPublisher publisher, TimeProvider time)
    : IRequestHandler<DeleteTopicCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(DeleteTopicCommand request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        db.Topics.Remove(topic); // messages cascade in the database
        await publisher.SaveAndPublishAsync(db,
            [new ChatTopicDeleted(topic.Id, topic.UserId, time.GetUtcNow().UtcDateTime)], cancellationToken);

        return UnitResult.Success<ChatError>();
    }
}
```

- [ ] **Step 5: Implement the list/search query**

`Overflow.ChatService/Features/Topics/Queries/ListTopics.cs`:

```csharp
using CommandFlow;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Topics.Queries;

public record ListTopicsQuery(string UserId, string? Cursor, string? Query, int PageSize = ListTopicsQuery.DefaultPageSize)
    : IQuery<TopicListDto>
{
    public const int DefaultPageSize = 30;
    public const int MaxPageSize = 50;
}

public class ListTopicsHandler(ChatDbContext db) : IRequestHandler<ListTopicsQuery, TopicListDto>
{
    public async Task<TopicListDto> Handle(ListTopicsQuery request, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, ListTopicsQuery.MaxPageSize);
        var mine = db.Topics.AsNoTracking().Where(t => t.UserId == request.UserId);

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            var q = request.Query.Trim();
            var found = await mine
                .Where(t => t.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, q))
                            || db.Messages.Any(m => m.TopicId == t.Id
                                && m.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, q))))
                .OrderByDescending(t => t.UpdatedAt)
                .Take(ListTopicsQuery.MaxPageSize)
                .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
                .ToListAsync(cancellationToken);
            return new TopicListDto([], found, null);
        }

        var cursor = TopicCursor.Decode(request.Cursor);

        var pinned = cursor is null
            ? await mine.Where(t => t.IsPinned)
                .OrderByDescending(t => t.PinnedAt)
                .Take(ListTopicsQuery.MaxPageSize)
                .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
                .ToListAsync(cancellationToken)
            : [];

        var unpinned = mine.Where(t => !t.IsPinned);
        if (cursor is { } before)
        {
            unpinned = unpinned.Where(t => t.UpdatedAt < before);
        }

        var page = await unpinned
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .Take(pageSize + 1)
            .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > pageSize;
        var items = hasMore ? page[..pageSize] : page;
        var next = hasMore ? TopicCursor.Encode(items[^1].UpdatedAt) : null;

        return new TopicListDto(pinned, items, next);
    }
}
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter TopicHandlersTests`
Expected with Docker: `Passed: 8`. Without Docker: `Skipped: 8`.

- [ ] **Step 7: Commit**

```bash
git add Overflow.ChatService/DTOs Overflow.ChatService/Features/Topics tests/Overflow.ChatService.Tests/Integration/TopicHandlersTests.cs
git commit -m "feat(chat): add topic CRUD, cursor paging and full-text search"
```

---

### Task 12: Message history and rating

**Files:**
- Create: `Overflow.ChatService/DTOs/MessageDtos.cs`
- Create: `Overflow.ChatService/Features/Messages/Queries/GetMessages.cs`, `Commands/RateMessage.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/MessageHandlersTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Queries;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class MessageHandlersTests(PostgresFixture pg)
{
    private async Task<(string User, Topic Topic, Message UserMsg, Message Reply)> Seed()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = user, DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var userMsg = new Message { Role = MessageRole.User, Content = "q", CreatedAt = now };
        var reply = new Message
        {
            Role = MessageRole.Assistant, Content = "a", ModelId = FakeModelRegistry.ModelA,
            ParentMessageId = userMsg.Id, CreatedAt = now.AddSeconds(1),
        };
        topic.Messages.AddRange([userMsg, reply]);

        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return (user, topic, userMsg, reply);
    }

    [DockerFact]
    public async Task GetMessages_ReturnsHistoryInOrder_ForOwner()
    {
        var (user, topic, userMsg, reply) = await Seed();
        await using var db = pg.CreateDbContext();

        var result = await new GetMessagesHandler(db).Handle(new GetMessagesQuery(user, topic.Id), default);

        Assert.Equal([userMsg.Id, reply.Id], result.Value.Select(m => m.Id));
    }

    [DockerFact]
    public async Task GetMessages_ForeignTopic_IsNotFound()
    {
        var (_, topic, _, _) = await Seed();
        await using var db = pg.CreateDbContext();

        var result = await new GetMessagesHandler(db).Handle(new GetMessagesQuery("stranger", topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, result.Error);
    }

    [DockerFact]
    public async Task Rate_SetsRating_AndPublishesPreviousAndCurrent()
    {
        var (user, _, _, reply) = await Seed();
        var publisher = new FakePublisher();

        await using (var db = pg.CreateDbContext())
        {
            await new RateMessageHandler(db, publisher, TimeProvider.System)
                .Handle(new RateMessageCommand(user, reply.Id, ChatRating.Up), default);
        }
        await using (var db = pg.CreateDbContext())
        {
            await new RateMessageHandler(db, publisher, TimeProvider.System)
                .Handle(new RateMessageCommand(user, reply.Id, ChatRating.Down), default);
        }

        var events = publisher.Published.Cast<ChatMessageRated>().ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(((ChatRating?)null, (ChatRating?)ChatRating.Up), (events[0].Previous, events[0].Current));
        Assert.Equal(((ChatRating?)ChatRating.Up, (ChatRating?)ChatRating.Down), (events[1].Previous, events[1].Current));
    }

    [DockerFact]
    public async Task Rate_SameValue_PublishesNothing()
    {
        var (user, _, _, reply) = await Seed();
        var publisher = new FakePublisher();
        await using var db = pg.CreateDbContext();

        await new RateMessageHandler(db, publisher, TimeProvider.System)
            .Handle(new RateMessageCommand(user, reply.Id, null), default);

        Assert.Empty(publisher.Published);
    }

    [DockerFact]
    public async Task Rate_UserMessage_IsRejected_AndForeignIsNotFound()
    {
        var (user, _, userMsg, reply) = await Seed();
        await using var db = pg.CreateDbContext();
        var handler = new RateMessageHandler(db, new FakePublisher(), TimeProvider.System);

        var own = await handler.Handle(new RateMessageCommand(user, userMsg.Id, ChatRating.Up), default);
        var foreign = await handler.Handle(new RateMessageCommand("stranger", reply.Id, ChatRating.Up), default);

        Assert.Equal(DomainErrors.NotAssistantMessage, own.Error);
        Assert.Equal(DomainErrors.MessageNotFound, foreign.Error);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter MessageHandlersTests`
Expected: build errors.

- [ ] **Step 3: Implement**

`Overflow.ChatService/DTOs/MessageDtos.cs`:

```csharp
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.DTOs;

public record MessageDto(
    Guid Id,
    MessageRole Role,
    string Content,
    string? ModelId,
    ChatMessageStatus Status,
    ChatRating? Rating,
    Guid? ParentMessageId,
    int? PromptTokens,
    int? CompletionTokens,
    DateTime CreatedAt);

public record SendMessageDto(string Content, string? ModelId);

public record RegenerateDto(string? ModelId);

public record RateMessageDto(ChatRating? Rating);
```

`Overflow.ChatService/Features/Messages/Queries/GetMessages.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Messages.Queries;

public record GetMessagesQuery(string UserId, Guid TopicId) : IQuery<Result<IReadOnlyList<MessageDto>, ChatError>>;

public class GetMessagesHandler(ChatDbContext db)
    : IRequestHandler<GetMessagesQuery, Result<IReadOnlyList<MessageDto>, ChatError>>
{
    public async Task<Result<IReadOnlyList<MessageDto>, ChatError>> Handle(
        GetMessagesQuery request, CancellationToken cancellationToken)
    {
        var owns = await db.Topics.AnyAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (!owns)
        {
            return DomainErrors.TopicNotFound;
        }

        var messages = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == request.TopicId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new MessageDto(m.Id, m.Role, m.Content, m.ModelId, m.Status, m.Rating,
                m.ParentMessageId, m.PromptTokens, m.CompletionTokens, m.CreatedAt))
            .ToListAsync(cancellationToken);

        return messages;
    }
}
```

`Overflow.ChatService/Features/Messages/Commands/RateMessage.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Messages.Commands;

public record RateMessageCommand(string UserId, Guid MessageId, ChatRating? Rating) : ICommand<UnitResult<ChatError>>;

public class RateMessageHandler(ChatDbContext db, ITransactionalPublisher publisher, TimeProvider time)
    : IRequestHandler<RateMessageCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(RateMessageCommand request, CancellationToken cancellationToken)
    {
        var message = await db.Messages
            .Where(m => m.Id == request.MessageId
                        && db.Topics.Any(t => t.Id == m.TopicId && t.UserId == request.UserId))
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return DomainErrors.MessageNotFound;
        }

        if (message.Role != MessageRole.Assistant)
        {
            return DomainErrors.NotAssistantMessage;
        }

        if (message.Rating == request.Rating)
        {
            return UnitResult.Success<ChatError>();
        }

        var previous = message.Rating;
        message.Rating = request.Rating;

        await publisher.SaveAndPublishAsync(db,
            [new ChatMessageRated(message.Id, request.UserId, message.ModelId ?? "", previous, request.Rating,
                time.GetUtcNow().UtcDateTime)],
            cancellationToken);

        return UnitResult.Success<ChatError>();
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter MessageHandlersTests`
Expected with Docker: `Passed: 5`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/DTOs/MessageDtos.cs Overflow.ChatService/Features/Messages tests/Overflow.ChatService.Tests/Integration/MessageHandlersTests.cs
git commit -m "feat(chat): add message history and rating"
```

---

### Task 13: `GenerationRunner` (the streaming core)

**Files:**
- Create: `Overflow.ChatService/Features/Messages/Generation/ChatStreamEvent.cs`, `GenerationRequest.cs`, `GenerationRunner.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/GenerationRunnerTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class GenerationRunnerTests(PostgresFixture pg)
{
    private async Task<(Topic Topic, Message UserMsg)> Seed()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var userMsg = new Message { Role = MessageRole.User, Content = "hi", CreatedAt = now };
        topic.Messages.Add(userMsg);
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return (topic, userMsg);
    }

    private static GenerationRequest Request(Topic topic, Message userMsg) => new(
        topic.Id, topic.UserId, FakeModelRegistry.ModelA, userMsg.Id,
        IsRegenerate: false, IsFirstExchange: true,
        Context: [new ChatMessage(ChatRole.User, userMsg.Content)]);

    private static GenerationRunner Runner(ChatDbContext db, FakeChatClient client, FakePublisher publisher,
        int ttftSeconds = 60) => new(
        db, new FakeModelRegistry(client), publisher,
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { TtftTimeoutSeconds = ttftSeconds, TotalTimeoutSeconds = 300 }),
        TimeProvider.System, new FakeLogger<GenerationRunner>());

    private static async IAsyncEnumerable<ChatResponseUpdate> Then(
        IAsyncEnumerable<ChatResponseUpdate> first, Func<CancellationToken, Task> after,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var u in first.WithCancellation(ct))
        {
            yield return u;
        }

        await after(ct);
    }

    private static async Task<List<ChatStreamEvent>> Run(GenerationRunner runner, GenerationRequest request,
        FakeGenerationLock? gate = null, CancellationTokenSource? cancelOnFirstDelta = null)
    {
        var lease = (await (gate ?? new FakeGenerationLock()).TryAcquireAsync("x", default))!;
        var events = new List<ChatStreamEvent>();
        await foreach (var e in runner.RunAsync(request, lease, cancelOnFirstDelta?.Token ?? default))
        {
            events.Add(e);
            if (e.Event == "delta" && cancelOnFirstDelta is not null)
            {
                await cancelOnFirstDelta.CancelAsync();
            }
        }
        return events;
    }

    [DockerFact]
    public async Task Completed_StreamsDeltas_PersistsReply_AndPublishesEvent()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => FakeChatClient.Updates(ct, "Hel", "lo").Append(FakeChatClient.Usage(10, 2)),
        };
        var publisher = new FakePublisher();
        var gate = new FakeGenerationLock();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg), gate);
        }

        Assert.Equal(["start", "delta", "delta", "done"], events.Select(e => e.Event));
        Assert.Equal(1, gate.Released);

        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal("Hello", reply.Content);
        Assert.Equal(ChatMessageStatus.Completed, reply.Status);
        Assert.Equal(10, reply.PromptTokens);
        Assert.Equal(2, reply.CompletionTokens);
        Assert.False(reply.TokensEstimated);
        Assert.Equal(userMsg.Id, reply.ParentMessageId);

        var evt = Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published));
        Assert.Equal(ChatMessageStatus.Completed, evt.Status);
        Assert.True(evt.IsFirstExchange);
    }

    [DockerFact]
    public async Task ClientAbort_PersistsPartialAsStopped_AndEmitsNothingAfter()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct, "Par"), c => Task.Delay(Timeout.Infinite, c), ct),
        };
        var publisher = new FakePublisher();
        using var cts = new CancellationTokenSource();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg), cancelOnFirstDelta: cts);
        }

        Assert.Equal(["start", "delta"], events.Select(e => e.Event));
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal(("Par", ChatMessageStatus.Stopped), (reply.Content, reply.Status));
        Assert.Equal(ChatMessageStatus.Stopped, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task ProviderError_PersistsPartialAsFailed_AndEmitsError()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct, "Pa"), _ => throw new HttpRequestException("boom"), ct),
        };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher), Request(topic, userMsg));
        }

        Assert.Equal(["start", "delta", "error"], events.Select(e => e.Event));
        Assert.Equal("provider_error", ((ErrorData)events[^1].Data).Code);
        await using var read = pg.CreateDbContext();
        var reply = await read.Messages.SingleAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant);
        Assert.Equal(("Pa", ChatMessageStatus.Failed), (reply.Content, reply.Status));
    }

    [DockerFact]
    public async Task NoFirstToken_WithinTtft_FailsWithTimeout_AndStoresNoReply()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient
        {
            Stream = ct => Then(FakeChatClient.Updates(ct), c => Task.Delay(Timeout.Infinite, c), ct),
        };
        var publisher = new FakePublisher();

        List<ChatStreamEvent> events;
        await using (var db = pg.CreateDbContext())
        {
            events = await Run(Runner(db, client, publisher, ttftSeconds: 1), Request(topic, userMsg));
        }

        Assert.Equal(["start", "error"], events.Select(e => e.Event));
        Assert.Equal("timeout", ((ErrorData)events[^1].Data).Code);
        await using var read = pg.CreateDbContext();
        Assert.False(await read.Messages.AnyAsync(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant));
        Assert.Equal(ChatMessageStatus.Failed, Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published)).Status);
    }

    [DockerFact]
    public async Task MissingUsage_IsEstimated()
    {
        var (topic, userMsg) = await Seed();
        var client = new FakeChatClient { Stream = ct => FakeChatClient.Updates(ct, "abcdefgh") };
        var publisher = new FakePublisher();

        await using (var db = pg.CreateDbContext())
        {
            await Run(Runner(db, client, publisher), Request(topic, userMsg));
        }

        var evt = Assert.IsType<ChatMessageCompleted>(Assert.Single(publisher.Published));
        Assert.True(evt.TokensEstimated);
        Assert.Equal(2, evt.CompletionTokens);
    }
}
```

`Append` on `IAsyncEnumerable` comes from `System.Linq.AsyncEnumerable` (part of the .NET 10+ BCL).

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter GenerationRunnerTests`
Expected: build errors.

- [ ] **Step 3: Implement the event and request types**

`Overflow.ChatService/Features/Messages/Generation/ChatStreamEvent.cs`:

```csharp
namespace Overflow.ChatService.Features.Messages.Generation;

/// <summary>One SSE frame: <see cref="Event"/> becomes the SSE event name, <see cref="Data"/> the JSON payload.</summary>
public sealed record ChatStreamEvent(string Event, object Data)
{
    public static ChatStreamEvent Start(Guid userMessageId, Guid assistantMessageId, string modelId) =>
        new("start", new StartData(userMessageId, assistantMessageId, modelId));

    public static ChatStreamEvent Delta(string text) => new("delta", new DeltaData(text));

    public static ChatStreamEvent Done(int promptTokens, int completionTokens, bool estimated, int latencyMs, int? ttftMs) =>
        new("done", new DoneData(new UsageData(promptTokens, completionTokens, estimated), latencyMs, ttftMs));

    public static ChatStreamEvent Error(string code, string message) => new("error", new ErrorData(code, message));
}

public sealed record StartData(Guid UserMessageId, Guid AssistantMessageId, string ModelId);
public sealed record DeltaData(string Text);
public sealed record UsageData(int PromptTokens, int CompletionTokens, bool Estimated);
public sealed record DoneData(UsageData Usage, int LatencyMs, int? TtftMs);
public sealed record ErrorData(string Code, string Message);
```

`Overflow.ChatService/Features/Messages/Generation/GenerationRequest.cs`:

```csharp
using Microsoft.Extensions.AI;

namespace Overflow.ChatService.Features.Messages.Generation;

public sealed record GenerationRequest(
    Guid TopicId,
    string UserId,
    string ModelId,
    Guid UserMessageId,
    bool IsRegenerate,
    bool IsFirstExchange,
    IReadOnlyList<ChatMessage> Context);
```

- [ ] **Step 4: Implement `GenerationRunner`**

`Overflow.ChatService/Features/Messages/Generation/GenerationRunner.cs`:

```csharp
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Messages.Generation;

public sealed class GenerationRunner(
    ChatDbContext db,
    IModelRegistry models,
    ITransactionalPublisher publisher,
    IOptions<ChatServiceOptions> options,
    TimeProvider time,
    ILogger<GenerationRunner> logger)
{
    /// <summary>
    /// Streams one assistant reply. Always persists the outcome (completed / stopped / failed) and publishes
    /// <see cref="ChatMessageCompleted"/>; releases <paramref name="lease"/> when the stream ends.
    /// Cancelling <paramref name="ct"/> means the client went away (status = stopped).
    /// </summary>
    public async IAsyncEnumerable<ChatStreamEvent> RunAsync(
        GenerationRequest request,
        IAsyncDisposable lease,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var leaseScope = lease;
        var opts = options.Value;
        var assistantId = Guid.CreateVersion7();

        yield return ChatStreamEvent.Start(request.UserMessageId, assistantId, request.ModelId);

        var started = time.GetTimestamp();
        long? firstTokenAt = null;
        var text = new StringBuilder();
        UsageDetails? usage = null;
        var status = ChatMessageStatus.Completed;
        string? errorCode = null;
        string? errorMessage = null;

        using var ttftCts = new CancellationTokenSource(TimeSpan.FromSeconds(opts.TtftTimeoutSeconds), time);
        using var totalCts = new CancellationTokenSource(TimeSpan.FromSeconds(opts.TotalTimeoutSeconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ttftCts.Token, totalCts.Token);

        var client = models.GetClient(request.ModelId);
        var chatOptions = models.CreateOptions(request.ModelId, opts.MaxOutputTokens);
        await using var stream = client
            .GetStreamingResponseAsync(request.Context, chatOptions, linked.Token)
            .GetAsyncEnumerator(linked.Token);

        while (true)
        {
            string? delta;
            try
            {
                if (!await stream.MoveNextAsync())
                {
                    break;
                }

                foreach (var content in stream.Current.Contents)
                {
                    if (content is UsageContent u)
                    {
                        usage = u.Details;
                    }
                }

                delta = stream.Current.Text;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                status = ChatMessageStatus.Stopped;
                break;
            }
            catch (OperationCanceledException)
            {
                status = ChatMessageStatus.Failed;
                errorCode = "timeout";
                errorMessage = "The model took too long to respond.";
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Generation failed for topic {TopicId} with model {ModelId}",
                    request.TopicId, request.ModelId);
                status = ChatMessageStatus.Failed;
                errorCode = "provider_error";
                errorMessage = "The model is unavailable. Try again later.";
                break;
            }

            if (string.IsNullOrEmpty(delta))
            {
                continue;
            }

            if (firstTokenAt is null)
            {
                firstTokenAt = time.GetTimestamp();
                ttftCts.CancelAfter(Timeout.InfiniteTimeSpan);
            }

            text.Append(delta);
            yield return ChatStreamEvent.Delta(delta);
        }

        var content = text.ToString();
        if (status == ChatMessageStatus.Completed && content.Length == 0)
        {
            status = ChatMessageStatus.Failed;
            errorCode = "empty_response";
            errorMessage = "The model returned an empty response.";
        }

        var latencyMs = (int)time.GetElapsedTime(started).TotalMilliseconds;
        int? ttftMs = firstTokenAt is { } first ? (int)time.GetElapsedTime(started, first).TotalMilliseconds : null;
        var estimated = usage?.InputTokenCount is null || usage.OutputTokenCount is null;
        var promptTokens = (int)(usage?.InputTokenCount ?? request.Context.Sum(m => TokenEstimator.Estimate(m.Text)));
        var completionTokens = (int)(usage?.OutputTokenCount ?? TokenEstimator.Estimate(content));
        var now = time.GetUtcNow().UtcDateTime;

        // The client may be gone: finalise with CancellationToken.None so the outcome is never lost.
        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == request.TopicId, CancellationToken.None);
        if (topic is null)
        {
            logger.LogInformation("Topic {TopicId} was deleted during generation; reply discarded", request.TopicId);
            yield break;
        }

        topic.UpdatedAt = now;
        if (content.Length > 0)
        {
            db.Messages.Add(new Message
            {
                Id = assistantId,
                TopicId = request.TopicId,
                Role = MessageRole.Assistant,
                Content = content,
                ModelId = request.ModelId,
                Status = status,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TokensEstimated = estimated,
                LatencyMs = latencyMs,
                TtftMs = ttftMs,
                ParentMessageId = request.UserMessageId,
                CreatedAt = now,
            });
        }

        await publisher.SaveAndPublishAsync(db,
        [
            new ChatMessageCompleted(assistantId, request.TopicId, request.UserId, request.ModelId, status,
                promptTokens, completionTokens, estimated, latencyMs, ttftMs,
                request.IsRegenerate, request.IsFirstExchange, now),
        ], CancellationToken.None);

        switch (status)
        {
            case ChatMessageStatus.Stopped:
                yield break;
            case ChatMessageStatus.Failed:
                yield return ChatStreamEvent.Error(errorCode!, errorMessage!);
                yield break;
            default:
                yield return ChatStreamEvent.Done(promptTokens, completionTokens, estimated, latencyMs, ttftMs);
                break;
        }
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter GenerationRunnerTests`
Expected with Docker: `Passed: 5` (the TTFT test takes about 1 s).

- [ ] **Step 6: Commit**

```bash
git add Overflow.ChatService/Features/Messages/Generation tests/Overflow.ChatService.Tests/Integration/GenerationRunnerTests.cs
git commit -m "feat(chat): add streaming generation runner with stopped/failed/timeout handling"
```

---

### Task 14: Send and regenerate handlers

**Files:**
- Create: `Overflow.ChatService/Features/Messages/Commands/SendMessage.cs`, `RegenerateMessage.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/SendAndRegenerateTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class SendAndRegenerateTests(PostgresFixture pg)
{
    private readonly FakeChatClient _client = new() { Stream = ct => FakeChatClient.Updates(ct, "ok") };
    private readonly FakeRateLimiter _limiter = new();
    private readonly FakeGenerationLock _lock = new();
    private readonly FakePublisher _publisher = new();
    private static readonly IOptions<ChatServiceOptions> Opts =
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { MaxMessageChars = 50 });

    private async Task<Topic> SeedTopic()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return topic;
    }

    private FakeModelRegistry Models() => new(_client);
    private GenerationRunner Runner(ChatDbContext db) =>
        new(db, Models(), _publisher, Opts, TimeProvider.System, new FakeLogger<GenerationRunner>());
    private SendMessageHandler Send(ChatDbContext db) => new(db, Models(), _limiter, _lock, Runner(db), Opts, TimeProvider.System);
    private RegenerateMessageHandler Regen(ChatDbContext db) => new(db, Models(), _limiter, _lock, Runner(db), Opts);

    private static async Task<List<ChatStreamEvent>> Drain(IAsyncEnumerable<ChatStreamEvent> s)
    {
        var list = new List<ChatStreamEvent>();
        await foreach (var e in s)
        {
            list.Add(e);
        }
        return list;
    }

    [DockerFact]
    public async Task Send_PersistsUserMessage_StreamsReply_AndMarksFirstExchange()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "  hello  ", null), default);
        var events = await Drain(result.Value);

        Assert.Equal("done", events[^1].Event);
        await using var read = pg.CreateDbContext();
        var msgs = await read.Messages.Where(m => m.TopicId == topic.Id).OrderBy(m => m.CreatedAt).ToListAsync();
        Assert.Equal([MessageRole.User, MessageRole.Assistant], msgs.Select(m => m.Role));
        Assert.Equal("hello", msgs[0].Content);
        Assert.True(Assert.IsType<ChatMessageCompleted>(_publisher.Published.Single()).IsFirstExchange);
        Assert.Equal(1, _lock.Released);
    }

    [DockerFact]
    public async Task Send_SwitchingModel_UpdatesTopicDefault()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", FakeModelRegistry.ModelB), default);
        await Drain(result.Value);

        await using var read = pg.CreateDbContext();
        Assert.Equal(FakeModelRegistry.ModelB, (await read.Topics.SingleAsync(t => t.Id == topic.Id)).DefaultModelId);
    }

    [DockerFact]
    public async Task Send_Validation_RateLimit_Lock_Ownership()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();
        var handler = Send(db);

        Assert.Equal(DomainErrors.ContentRequired, (await handler.Handle(new(topic.UserId, topic.Id, "   ", null), default)).Error);
        Assert.Equal(DomainErrors.ContentTooLong, (await handler.Handle(new(topic.UserId, topic.Id, new string('x', 51), null), default)).Error);
        Assert.Equal(DomainErrors.UnknownModel, (await handler.Handle(new(topic.UserId, topic.Id, "hi", "nope"), default)).Error);
        Assert.Equal(DomainErrors.TopicNotFound, (await handler.Handle(new("stranger", topic.Id, "hi", null), default)).Error);

        _limiter.Next = new RateLimitDecision(false, TimeSpan.FromSeconds(7));
        var limited = await handler.Handle(new(topic.UserId, topic.Id, "hi", null), default);
        Assert.Equal(ChatErrorKind.RateLimited, limited.Error.Kind);
        Assert.Equal(TimeSpan.FromSeconds(7), limited.Error.RetryAfter);

        _limiter.Next = new RateLimitDecision(true, TimeSpan.Zero);
        _lock.Busy = true;
        Assert.Equal(DomainErrors.GenerationInProgress, (await handler.Handle(new(topic.UserId, topic.Id, "hi", null), default)).Error);

        Assert.False(await db.Messages.AnyAsync(m => m.TopicId == topic.Id));
    }

    [DockerFact]
    public async Task Regenerate_AddsSecondVariant_WithSameParent()
    {
        var topic = await SeedTopic();
        Guid userMessageId;
        await using (var db = pg.CreateDbContext())
        {
            var events = await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "q", null), default)).Value);
            userMessageId = ((StartData)events[0].Data).UserMessageId;
        }

        _client.Stream = ct => FakeChatClient.Updates(ct, "better");
        await using (var db = pg.CreateDbContext())
        {
            var result = await Regen(db).Handle(
                new RegenerateMessageCommand(topic.UserId, topic.Id, userMessageId, FakeModelRegistry.ModelB), default);
            await Drain(result.Value);
        }

        await using var read = pg.CreateDbContext();
        var replies = await read.Messages.Where(m => m.ParentMessageId == userMessageId).OrderBy(m => m.CreatedAt).ToListAsync();
        Assert.Equal(["ok", "better"], replies.Select(r => r.Content));
        Assert.Equal(FakeModelRegistry.ModelB, replies[1].ModelId);
        var last = _publisher.Published.OfType<ChatMessageCompleted>().Last();
        Assert.True(last.IsRegenerate);
        Assert.False(last.IsFirstExchange);
    }

    [DockerFact]
    public async Task Regenerate_OlderTurn_IsRejected()
    {
        var topic = await SeedTopic();
        Guid firstUserMessage;
        await using (var db = pg.CreateDbContext())
        {
            var events = await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "one", null), default)).Value);
            firstUserMessage = ((StartData)events[0].Data).UserMessageId;
        }
        await using (var db = pg.CreateDbContext())
        {
            await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "two", null), default)).Value);
        }

        await using var db2 = pg.CreateDbContext();
        var result = await Regen(db2).Handle(new RegenerateMessageCommand(topic.UserId, topic.Id, firstUserMessage, null), default);
        Assert.Equal(DomainErrors.NotLatestTurn, result.Error);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter SendAndRegenerateTests`
Expected: build errors.

- [ ] **Step 3: Implement `Overflow.ChatService/Features/Messages/Commands/SendMessage.cs`**

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Features.Messages.Commands;

public record SendMessageCommand(string UserId, Guid TopicId, string Content, string? ModelId)
    : ICommand<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>;

public class SendMessageHandler(
    ChatDbContext db,
    IModelRegistry models,
    IRateLimiter rateLimiter,
    IGenerationLock generationLock,
    GenerationRunner runner,
    IOptions<ChatServiceOptions> options,
    TimeProvider time) : IRequestHandler<SendMessageCommand, Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>
{
    public async Task<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>> Handle(
        SendMessageCommand request, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var content = request.Content?.Trim() ?? "";
        if (content.Length == 0)
        {
            return DomainErrors.ContentRequired;
        }

        if (content.Length > opts.MaxMessageChars)
        {
            return DomainErrors.ContentTooLong;
        }

        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        var modelId = request.ModelId ?? topic.DefaultModelId;
        var model = models.Find(modelId);
        if (model is null)
        {
            return DomainErrors.UnknownModel;
        }

        var quota = await rateLimiter.TryAcquireAsync(request.UserId, cancellationToken);
        if (!quota.Allowed)
        {
            return DomainErrors.RateLimited(quota.RetryAfter);
        }

        var lease = await generationLock.TryAcquireAsync(request.UserId, cancellationToken);
        if (lease is null)
        {
            return DomainErrors.GenerationInProgress;
        }

        try
        {
            var history = await db.Messages.AsNoTracking()
                .Where(m => m.TopicId == topic.Id)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync(cancellationToken);

            var now = time.GetUtcNow().UtcDateTime;
            var userMessage = new Message { TopicId = topic.Id, Role = MessageRole.User, Content = content, CreatedAt = now };
            db.Messages.Add(userMessage);
            topic.UpdatedAt = now;
            topic.DefaultModelId = modelId;
            await db.SaveChangesAsync(cancellationToken); // user message survives even if the LLM fails

            var context = ContextBuilder.Build([.. history, userMessage], opts.SystemPrompt, model.ContextWindow, opts.ReserveTokens);
            var generation = new GenerationRequest(
                topic.Id, request.UserId, modelId, userMessage.Id,
                IsRegenerate: false,
                IsFirstExchange: history.All(m => m.Role != MessageRole.Assistant),
                Context: context);

            return Result.Success<IAsyncEnumerable<ChatStreamEvent>, ChatError>(
                runner.RunAsync(generation, lease, cancellationToken));
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }
}
```

- [ ] **Step 4: Implement `Overflow.ChatService/Features/Messages/Commands/RegenerateMessage.cs`**

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Features.Messages.Commands;

public record RegenerateMessageCommand(string UserId, Guid TopicId, Guid UserMessageId, string? ModelId)
    : ICommand<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>;

public class RegenerateMessageHandler(
    ChatDbContext db,
    IModelRegistry models,
    IRateLimiter rateLimiter,
    IGenerationLock generationLock,
    GenerationRunner runner,
    IOptions<ChatServiceOptions> options) : IRequestHandler<RegenerateMessageCommand, Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>
{
    public async Task<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>> Handle(
        RegenerateMessageCommand request, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var topic = await db.Topics.AsNoTracking().FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        var history = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == topic.Id)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        var target = history.FirstOrDefault(m => m.Id == request.UserMessageId && m.Role == MessageRole.User);
        if (target is null)
        {
            return DomainErrors.MessageNotFound;
        }

        if (history.Any(m => m.Role == MessageRole.User && m.CreatedAt > target.CreatedAt))
        {
            return DomainErrors.NotLatestTurn;
        }

        var modelId = request.ModelId ?? topic.DefaultModelId;
        var model = models.Find(modelId);
        if (model is null)
        {
            return DomainErrors.UnknownModel;
        }

        var quota = await rateLimiter.TryAcquireAsync(request.UserId, cancellationToken);
        if (!quota.Allowed)
        {
            return DomainErrors.RateLimited(quota.RetryAfter);
        }

        var lease = await generationLock.TryAcquireAsync(request.UserId, cancellationToken);
        if (lease is null)
        {
            return DomainErrors.GenerationInProgress;
        }

        // Context = everything up to and including the target turn, without its existing replies.
        var upToTarget = history
            .Where(m => m.CreatedAt <= target.CreatedAt && m.ParentMessageId != target.Id)
            .ToList();
        var context = ContextBuilder.Build(upToTarget, opts.SystemPrompt, model.ContextWindow, opts.ReserveTokens);

        var generation = new GenerationRequest(
            topic.Id, request.UserId, modelId, target.Id,
            IsRegenerate: true, IsFirstExchange: false, Context: context);

        return Result.Success<IAsyncEnumerable<ChatStreamEvent>, ChatError>(
            runner.RunAsync(generation, lease, cancellationToken));
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter SendAndRegenerateTests`
Expected with Docker: `Passed: 5`.

- [ ] **Step 6: Commit**

```bash
git add Overflow.ChatService/Features/Messages/Commands tests/Overflow.ChatService.Tests/Integration/SendAndRegenerateTests.cs
git commit -m "feat(chat): add send and regenerate handlers with quota and lock"
```

---

### Task 15: SSE result helper

**Files:**
- Create: `Overflow.ChatService/Http/SseResults.cs`
- Test: `tests/Overflow.ChatService.Tests/Unit/SseResultsTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Http;

namespace Overflow.ChatService.Tests.Unit;

public class SseResultsTests
{
    private static async IAsyncEnumerable<ChatStreamEvent> Events()
    {
        yield return ChatStreamEvent.Delta("Hi");
        await Task.Yield();
        yield return ChatStreamEvent.Done(3, 1, false, 120, 40);
    }

    [Fact]
    public async Task Stream_WritesNamedEvents_WithCamelCaseJson_AndNoBufferingHeaders()
    {
        var services = new ServiceCollection().AddLogging();
        services.ConfigureHttpJsonOptions(_ => { });
        var ctx = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await SseResults.Stream(ctx.Response, Events()).ExecuteAsync(ctx);

        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("event: delta", text);
        Assert.Contains("data: {\"text\":\"Hi\"}", text);
        Assert.Contains("event: done", text);
        Assert.Contains("\"promptTokens\":3", text);
        Assert.StartsWith("text/event-stream", ctx.Response.ContentType);
        Assert.Contains("no-cache", ctx.Response.Headers.CacheControl.ToString());
        Assert.Equal("no", ctx.Response.Headers["X-Accel-Buffering"].ToString());
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter SseResultsTests`
Expected: build error (`SseResults` not found).

- [ ] **Step 3: Implement `Overflow.ChatService/Http/SseResults.cs`**

```csharp
using System.Net.ServerSentEvents;
using Overflow.ChatService.Features.Messages.Generation;

namespace Overflow.ChatService.Http;

public static class SseResults
{
    public static IResult Stream(HttpResponse response, IAsyncEnumerable<ChatStreamEvent> events)
    {
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no"; // tell NGINX not to buffer
        return TypedResults.ServerSentEvents(events.Select(e => new SseItem<object>(e.Data, e.Event)));
    }
}
```

- [ ] **Step 4: Run the test**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter SseResultsTests`
Expected: `Passed: 1`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/Http/SseResults.cs tests/Overflow.ChatService.Tests/Unit/SseResultsTests.cs
git commit -m "feat(chat): add SSE result helper"
```

---

### Task 16: Models query, controllers, and full `Program.cs`

**Files:**
- Create: `Overflow.ChatService/DTOs/ModelDto.cs`, `Features/Models/Queries/GetModels.cs`
- Create: `Overflow.ChatService/Controllers/ModelsController.cs`, `TopicsController.cs`, `MessagesController.cs`
- Modify: `Overflow.ChatService/Program.cs`

- [ ] **Step 1: Models query**

`Overflow.ChatService/DTOs/ModelDto.cs`:

```csharp
namespace Overflow.ChatService.DTOs;

public record ModelDto(string Id, string DisplayName, string Provider, int ContextWindow, bool IsDefault);
```

`Overflow.ChatService/Features/Models/Queries/GetModels.cs`:

```csharp
using CommandFlow;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Llm;

namespace Overflow.ChatService.Features.Models.Queries;

public record GetModelsQuery : IQuery<IReadOnlyList<ModelDto>>;

public class GetModelsHandler(IModelRegistry models) : IRequestHandler<GetModelsQuery, IReadOnlyList<ModelDto>>
{
    public Task<IReadOnlyList<ModelDto>> Handle(GetModelsQuery request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelDto>>(models.Models
            .Select(m => new ModelDto(m.Id, m.DisplayName, m.Provider, m.ContextWindow, m.Id == models.DefaultModelId))
            .ToList());
}
```

- [ ] **Step 2: Controllers**

`Overflow.ChatService/Controllers/ModelsController.cs`:

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Queries;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats/models")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class ModelsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> Get(CancellationToken ct) =>
        Results.Ok(await sender.Send(new GetModelsQuery(), ct));
}
```

`Overflow.ChatService/Controllers/TopicsController.cs`:

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats/topics")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class TopicsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> List([FromQuery] string? q, [FromQuery] string? cursor, CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListTopicsQuery(User.GetRequiredUserId(), cursor, q), ct));

    [HttpPost]
    public async Task<IResult> Create(CreateTopicDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new CreateTopicCommand(User.GetRequiredUserId(), dto.ModelId), ct);
        return result.IsSuccess
            ? Results.Created($"/chats/topics/{result.Value.Id}", result.Value)
            : result.Error.ToHttpResult(Response);
    }

    [HttpPatch("{topicId:guid}")]
    public async Task<IResult> Update(Guid topicId, UpdateTopicDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new UpdateTopicCommand(
            User.GetRequiredUserId(), topicId, dto.Title, dto.IsPinned, dto.DefaultModelId), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpDelete("{topicId:guid}")]
    public async Task<IResult> Delete(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteTopicCommand(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
```

`Overflow.ChatService/Controllers/MessagesController.cs`:

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Queries;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class MessagesController(ISender sender) : ControllerBase
{
    [HttpGet("topics/{topicId:guid}/messages")]
    public async Task<IResult> History(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new GetMessagesQuery(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>SSE stream: start → delta* → done | error.</summary>
    [HttpPost("topics/{topicId:guid}/messages")]
    public async Task<IResult> Send(Guid topicId, SendMessageDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new SendMessageCommand(User.GetRequiredUserId(), topicId, dto.Content, dto.ModelId), ct);
        return result.IsSuccess ? SseResults.Stream(Response, result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>SSE stream for a new variant of the latest answer.</summary>
    [HttpPost("topics/{topicId:guid}/messages/{messageId:guid}/regenerate")]
    public async Task<IResult> Regenerate(Guid topicId, Guid messageId, RegenerateDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new RegenerateMessageCommand(User.GetRequiredUserId(), topicId, messageId, dto.ModelId), ct);
        return result.IsSuccess ? SseResults.Stream(Response, result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut("messages/{messageId:guid}/rating")]
    public async Task<IResult> Rate(Guid messageId, RateMessageDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new RateMessageCommand(User.GetRequiredUserId(), messageId, dto.Rating), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
```

- [ ] **Step 3: Replace `Overflow.ChatService/Program.cs`**

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Options;
using Overflow.Common.CommonExtensions;
using Overflow.ServiceDefaults;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();

var enumConverter = new JsonStringEnumConverter(JsonNamingPolicy.CamelCase);
builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(enumConverter));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(enumConverter)); // SSE payloads
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(ChatPolicies.FullAccount, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(ctx => !ctx.User.IsAnonymousGuest()));
builder.Services.AddCommandFlow(typeof(Program).Assembly);

builder.Services.AddChatOptions();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RedisKeys>();
builder.Services.AddSingleton<IModelRegistry, ModelRegistry>();
builder.Services.AddSingleton<IRateLimiter, RedisRateLimiter>();
builder.Services.AddSingleton<IGenerationLock, RedisGenerationLock>();
builder.Services.AddScoped<ITransactionalPublisher, WolverineTransactionalPublisher>();
builder.Services.AddScoped<GenerationRunner>();

var connString = builder.Configuration.GetConnectionString("chatDb");

builder.Services.AddHealthChecks()
    .AddDatabaseHealthCheck<ChatDbContext>()
    .AddRabbitMqHealthCheck();

builder.Services.AddDbContext<ChatDbContext>(o => o.UseNpgsql(connString),
    optionsLifetime: ServiceLifetime.Singleton);

// Registers IConnectionMultiplexer (used by the rate limiter and the generation lock).
builder.AddFusionCacheWithRedis();

await builder.UseWolverineWithRabbitMqAsync(opts =>
{
    opts.ApplicationAssembly = typeof(Program).Assembly;
    opts.PersistMessagesWithPostgresql(connString!);
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
});

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

await app.MigrateDbContextAsync<ChatDbContext>();

app.Run();

public partial class Program;
```

- [ ] **Step 4: Build and run all ChatService tests**

Run: `dotnet build Overflow.slnx && dotnet test tests/Overflow.ChatService.Tests`
Expected: `Build succeeded`; all tests pass, or the Docker ones are reported as skipped.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService
git commit -m "feat(chat): expose topics, messages and models endpoints"
```

---

### Task 17: Message handlers (user deletion, auto-title)

**Files:**
- Create: `Overflow.ChatService/MessageHandlers/UserDeletedHandler.cs`, `TopicTitleHandler.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/MessageHandlerTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.MessageHandlers;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class MessageHandlerTests(PostgresFixture pg)
{
    private async Task<Topic> SeedExchange(TitleSource source = TitleSource.Default)
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, TitleSource = source, CreatedAt = now, UpdatedAt = now };
        var q = new Message { Role = MessageRole.User, Content = "How to cache in Redis?", CreatedAt = now };
        topic.Messages.AddRange([q, new Message { Role = MessageRole.Assistant, Content = "Use FusionCache...", ParentMessageId = q.Id, CreatedAt = now.AddSeconds(1) }]);
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return topic;
    }

    private static ChatMessageCompleted Completed(Topic t, ChatMessageStatus status = ChatMessageStatus.Completed, bool first = true) =>
        new(Guid.NewGuid(), t.Id, t.UserId, FakeModelRegistry.ModelA, status, 1, 1, false, 10, 5, false, first, DateTime.UtcNow);

    [DockerFact]
    public async Task UserDeleted_RemovesAllTopicsOfUser()
    {
        var topic = await SeedExchange();
        await using var db = pg.CreateDbContext();

        await new UserDeletedHandler(db, new FakeLogger<UserDeletedHandler>()).Handle(new UserDeleted(topic.UserId));

        Assert.False(await db.Topics.AnyAsync(t => t.UserId == topic.UserId));
        Assert.False(await db.Messages.AnyAsync(m => m.TopicId == topic.Id));
    }

    [DockerFact]
    public async Task Title_IsGenerated_ForFirstCompletedExchange()
    {
        var topic = await SeedExchange();
        var client = new FakeChatClient { ResponseText = "\"Redis caching basics.\"" };
        await using var db = pg.CreateDbContext();

        await new TopicTitleHandler(db, new FakeModelRegistry(client), new FakeLogger<TopicTitleHandler>())
            .Handle(Completed(topic), default);

        var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal(("Redis caching basics", TitleSource.Auto), (stored.Title, stored.TitleSource));
    }

    [DockerFact]
    public async Task Title_IsNotTouched_WhenUserRenamed_OrNotFirst_OrFailed()
    {
        var renamed = await SeedExchange(TitleSource.User);
        var later = await SeedExchange();
        var failed = await SeedExchange();
        var client = new FakeChatClient { ResponseText = "Should not apply" };

        await using var db = pg.CreateDbContext();
        var handler = new TopicTitleHandler(db, new FakeModelRegistry(client), new FakeLogger<TopicTitleHandler>());
        await handler.Handle(Completed(renamed), default);
        await handler.Handle(Completed(later, first: false), default);
        await handler.Handle(Completed(failed, ChatMessageStatus.Failed), default);

        var titles = await db.Topics.AsNoTracking()
            .Where(t => t.Id == renamed.Id || t.Id == later.Id || t.Id == failed.Id)
            .Select(t => t.Title).ToListAsync();
        Assert.All(titles, t => Assert.Equal(Topic.DefaultTitle, t));
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter MessageHandlerTests`
Expected: build errors.

- [ ] **Step 3: Implement**

`Overflow.ChatService/MessageHandlers/UserDeletedHandler.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.Contracts;

namespace Overflow.ChatService.MessageHandlers;

public class UserDeletedHandler(ChatDbContext db, ILogger<UserDeletedHandler> logger)
{
    public async Task Handle(UserDeleted message)
    {
        var deleted = await db.Topics
            .Where(t => t.UserId == message.UserId)
            .ExecuteDeleteAsync(); // messages cascade in the database

        logger.LogInformation("UserDeleted cleanup: removed {Count} chat topic(s) for user {UserId}",
            deleted, message.UserId);
    }
}
```

`Overflow.ChatService/MessageHandlers/TopicTitleHandler.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.MessageHandlers;

/// <summary>Names a topic from its first completed exchange, unless the user already renamed it.</summary>
public class TopicTitleHandler(ChatDbContext db, IModelRegistry models, ILogger<TopicTitleHandler> logger)
{
    private const int TitleMaxOutputTokens = 32;

    public async Task Handle(ChatMessageCompleted message, CancellationToken ct)
    {
        if (!message.IsFirstExchange || message.Status != ChatMessageStatus.Completed)
        {
            return;
        }

        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == message.TopicId, ct);
        if (topic is null || topic.TitleSource != TitleSource.Default)
        {
            return;
        }

        var exchange = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == topic.Id)
            .OrderBy(m => m.CreatedAt)
            .Take(2)
            .ToListAsync(ct);
        var user = exchange.FirstOrDefault(m => m.Role == MessageRole.User)?.Content;
        var assistant = exchange.FirstOrDefault(m => m.Role == MessageRole.Assistant)?.Content;
        if (user is null || assistant is null)
        {
            return;
        }

        try
        {
            var modelId = models.DefaultModelId;
            var response = await models.GetClient(modelId)
                .GetResponseAsync(TitlePrompt.Build(user, assistant), models.CreateOptions(modelId, TitleMaxOutputTokens), ct);
            var title = TitlePrompt.Clean(response.Text);
            if (title is null)
            {
                return;
            }

            topic.Title = title;
            topic.TitleSource = TitleSource.Auto;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Auto-title failed for topic {TopicId}; keeping default title", topic.Id);
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter MessageHandlerTests`
Expected with Docker: `Passed: 3`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/MessageHandlers tests/Overflow.ChatService.Tests/Integration/MessageHandlerTests.cs
git commit -m "feat(chat): add auto-title and user-deletion handlers"
```

---

### Task 18: Aspire wiring and local smoke test

**Files:**
- Modify: `Overflow.AppHost/AppHost.cs`

- [ ] **Step 1: Add the database** (after `var estimationDb = …`)

```csharp
var chatDb = postgres.AddDatabase("chatDb");
```

- [ ] **Step 2: Move the Ollama container above the services**

Cut the `var ollama = …` and `var ollamaReference = …` block (currently after the YARP block) and paste it directly after the `redis` declaration, so `chatService` can reference it.

- [ ] **Step 3: Register the service** (after `notificationService`)

```csharp
var chatService = builder.AddDotnetProject("chat-svc", "../Overflow.ChatService")
    .WithReference(keycloak)
    .WithReference(chatDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "chat-redis")
    .WithEnvironment("ChatProviders__Ollama__Url", ollamaReference)
    .WaitFor(keycloak)
    .WaitFor(chatDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis)
    .WaitFor(ollama);
```

- [ ] **Step 4: Add the YARP route** inside `WithConfiguration`:

```csharp
        yarpBuilder.AddRoute("/chats/{**catch-all}", chatService);
```

- [ ] **Step 5: Build and start**

Run: `dotnet build Overflow.slnx`
Expected: `Build succeeded`.

Run `cd Overflow.AppHost && dotnet run` in the background. Open the Aspire dashboard at `http://localhost:18888` and wait for `chat-svc` to report Healthy. Pull the model once if Ollama is empty: `docker exec $(docker ps -qf name=ollama) ollama pull qwen3.5:4b`.

- [ ] **Step 6: Smoke-test through the gateway with a real token**

Start the webapp (`cd webapp && npm run dev`), sign in at `http://localhost:3000` with a **non-guest** local account, then open `http://localhost:3000/api/auth/session` in the same browser and copy the `accessToken` value into your shell as `TOKEN`.

```bash
curl -s -H "Authorization: Bearer $TOKEN" http://localhost:8001/chats/models | jq
TOPIC=$(curl -s -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{}' http://localhost:8001/chats/topics | jq -r .id)
curl -N -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"content":"Say hello in one short sentence."}' http://localhost:8001/chats/topics/$TOPIC/messages
curl -s -H "Authorization: Bearer $TOKEN" http://localhost:8001/chats/topics | jq
```

Expected:
- `/chats/models` lists `qwen3.5:4b` with `isDefault: true`.
- The `messages` call prints `event: start`, several `event: delta` lines arriving incrementally (not all at once), then `event: done` with usage.
- A few seconds later the topic list shows an auto-generated title instead of "New chat".
- Re-run the stream and press Ctrl-C mid-reply; `GET /chats/topics/$TOPIC/messages` then shows the partial reply with `"status": "stopped"`.
- Repeat the first call with a guest session token (sign out, continue as guest, copy the new `accessToken`): `403`.

Record the actual output in the PR description. If any expectation fails, stop and fix before continuing.

- [ ] **Step 7: Commit**

```bash
git add Overflow.AppHost/AppHost.cs
git commit -m "feat(apphost): wire ChatService with chatDb, Redis, Ollama and /chats route"
```

---

### Task 19: Kubernetes, terraform, CI

**Files:**
- Create: `k8s/base/chat-svc/deployment.yaml`, `service.yaml`, `kustomization.yaml`
- Modify: `k8s/overlays/staging/kustomization.yaml`, `k8s/overlays/staging/ingress.yaml`
- Modify: `k8s/overlays/production/kustomization.yaml`, `k8s/overlays/production/ingress.yaml`
- Modify: `terraform/data.tf`, `terraform/main.tf`
- Modify: `.github/workflows/ci-cd.yml`

- [ ] **Step 1: Base manifests**

Copy the vote-svc base and rename:

```bash
mkdir -p k8s/base/chat-svc
sed -e 's/vote-svc/chat-svc/g' -e 's/overflow-vote/overflow-chat/g' k8s/base/vote-svc/deployment.yaml > k8s/base/chat-svc/deployment.yaml
sed -e 's/vote-svc/chat-svc/g' k8s/base/vote-svc/service.yaml > k8s/base/chat-svc/service.yaml
```

Edit `k8s/base/chat-svc/deployment.yaml`: replace the header comment with:

```yaml
# ====================================================================================
# CHAT SERVICE - Deployment
# ====================================================================================
# Private LLM chat topics; streams replies over SSE; publishes ChatMessageCompleted.
# ====================================================================================
```

Keep `resources.limits.memory: "512Mi"` (as copied) and the requests as in vote-svc.

Create `k8s/base/chat-svc/kustomization.yaml`:

```yaml
# ====================================================================================
# CHAT SERVICE - Kustomization
# ====================================================================================
# Dependencies:
# - PostgreSQL (chat db) for topics and messages
# - RabbitMQ for ChatTopicCreated/Deleted, ChatMessageCompleted/Rated
# - Redis for quotas and the per-user generation lock
# - Ollama (infra-production) for LLM inference
# - Keycloak for authentication
# ====================================================================================

apiVersion: kustomize.config.k8s.io/v1beta1
kind: Kustomization

resources:
  - deployment.yaml
  - service.yaml

labels:
  - pairs:
      app.kubernetes.io/name: chat-svc
      app.kubernetes.io/part-of: overflow
```

- [ ] **Step 2: Overlays (both staging and production)**

In each `kustomization.yaml`:
- under `resources:` add `  - ../../base/chat-svc          # LLM chat topics (SSE)`
- under `images:` add:

```yaml
  - name: ghcr.io/placeholder/overflow-chat
    newName: ghcr.io/GITHUB_USERNAME/overflow-chat
    newTag: SHA_REPLACED_BY_CICD
```

- under `replicas:` add (staging `count: 1`; production use the same count as `vote-svc` there):

```yaml
  - name: chat-svc
    count: 1
```

In `k8s/overlays/staging/ingress.yaml`, add after the vote-svc ingress document:

```yaml
---
# ------------------------------------------------------------------------------
# CHAT SERVICE INGRESS (SSE: no buffering, long read timeout)
# ------------------------------------------------------------------------------
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: chat-svc-ingress
  namespace: apps-staging
  annotations:
    nginx.ingress.kubernetes.io/rewrite-target: /chats$1$2
    nginx.ingress.kubernetes.io/proxy-buffering: "off"
    nginx.ingress.kubernetes.io/proxy-read-timeout: "330"
    nginx.ingress.kubernetes.io/proxy-send-timeout: "330"
spec:
  ingressClassName: nginx
  tls:
    - hosts:
        - staging.devoverflow.org
      secretName: cloudflare-origin
  rules:
    - host: staging.devoverflow.org
      http:
        paths:
          - path: /api/chats(/|$)(.*)
            pathType: ImplementationSpecific
            backend:
              service:
                name: chat-svc
                port:
                  number: 8080
```

In `k8s/overlays/production/ingress.yaml`, copy the production vote-svc ingress document and change: `name: chat-svc-ingress`, `rewrite-target: /chats$1$2`, path `/api/chats(/|$)(.*)`, backend `chat-svc`. Add the same three SSE annotations. Keep the production namespace, hosts (`devoverflow.org`, `www.devoverflow.org`) and TLS block exactly as in the vote-svc document.

Verify both overlays render:

```bash
kubectl kustomize k8s/overlays/staging | grep -n "chat-svc" | head
kubectl kustomize k8s/overlays/production | grep -n "chat-svc" | head
```

Expected: Deployment, Service and Ingress named `chat-svc*` appear in both outputs.

- [ ] **Step 3: Terraform**

In `terraform/data.tf`, add `chat = "staging_chats"` to `pg_staging_dbs` and `chat = "production_chats"` to `pg_production_dbs`.

In `terraform/main.tf`, in **each** of the two configmaps (staging and production), duplicate the existing `"CONNECTION_STRINGS__STAT_DB"` line directly below itself, then in the copy change the key to `"CONNECTION_STRINGS__CHAT_DB"` and `.stats` to `.chat`. Leave the rest of the line as it is, so it keeps the same credential variable references.

Run: `cd terraform && terraform fmt -check && terraform validate`
Expected: no formatting diffs, `Success! The configuration is valid.` **Do not run `terraform apply`.** Applying is a manual step for the repo owner, so note it in the PR as a deploy prerequisite.

Also note in the PR: confirm Infisical has `CONNECTION_STRINGS__REDIS` for staging and production (EstimationService already reads `redis`, so it should exist).

- [ ] **Step 4: CI**

In `.github/workflows/ci-cd.yml`:
- in `build-images.strategy.matrix.include`, add after VoteService:

```yaml
          - service: ChatService
            dockerfile: Overflow.ChatService/Dockerfile
            image: overflow-chat
            context: .
```

- in both "⏳ Wait for rollout" steps (staging and production), add:

```yaml
          kubectl rollout status deployment/chat-svc -n ${{ env.NAMESPACE }} --timeout=10m
```

- in both log-dump steps that echo `=== Logs from vote-svc ===`, add the equivalent block for `chat-svc`.
- in the production health-check step that curls `http://vote-svc:8080/health`, add the same line for `chat-svc`.
- check whether the workflow has a step that `sed`-replaces image placeholders per image name. If it does, add `overflow-chat` there in the same way as `overflow-vote`.

Validate: `python3 -c "import yaml; yaml.safe_load(open('.github/workflows/ci-cd.yml'))"`
Expected: no output.

- [ ] **Step 5: Commit**

```bash
git add k8s terraform .github/workflows/ci-cd.yml
git commit -m "build: deploy ChatService (k8s, ingress with SSE settings, terraform db, CI image)"
```

---

### Task 20: Documentation

**Files:**
- Create: `Overflow.ChatService/README.md`
- Modify: `CLAUDE.md`

- [ ] **Step 1: Service README**

`Overflow.ChatService/README.md`:

```markdown
# Overflow.ChatService

Private, per-user LLM chat topics. Route: `/chats/*` (YARP locally, NGINX ingress in k8s).

## Endpoints
| Method | Path | Notes |
|---|---|---|
| GET | `/chats/models` | Model list (`ChatModels` config) |
| GET | `/chats/topics?q=&cursor=` | Pinned + cursor-paged topics; `q` = full-text search |
| POST | `/chats/topics` | `{modelId?}` |
| PATCH | `/chats/topics/{id}` | `{title?, isPinned?, defaultModelId?}` |
| DELETE | `/chats/topics/{id}` | |
| GET | `/chats/topics/{id}/messages` | History incl. regenerate variants |
| POST | `/chats/topics/{id}/messages` | **SSE** `{content, modelId?}` → `start`, `delta`*, `done` \| `error` |
| POST | `/chats/topics/{id}/messages/{userMessageId}/regenerate` | **SSE** `{modelId?}`; latest turn only |
| PUT | `/chats/messages/{id}/rating` | `{rating: "up" \| "down" \| null}` |

All endpoints require a non-guest Keycloak user (`FullAccount` policy). Foreign resources return 404.

## Behaviour
- Quotas (Redis): `Chat:MessagesPerMinute` / `Chat:MessagesPerDay` → 429 + `Retry-After`; one generation per user → 409.
- Timeouts: `Chat:TtftTimeoutSeconds`, `Chat:TotalTimeoutSeconds`.
- Outcome of every generation is persisted (`completed` / `stopped` / `failed`) and published as `ChatMessageCompleted` via the durable outbox.
- Auto-title: `TopicTitleHandler` consumes `ChatMessageCompleted` for the first exchange.
- Adding a model: append to `ChatModels:Models`. Adding a provider: extend `ChatProviders.Supported` and `ModelRegistry.GetClient`.

## Events
Publishes `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated`. Consumes `UserDeleted`, `ChatMessageCompleted` (auto-title).
```

- [ ] **Step 2: `CLAUDE.md`**

- Add a row to the architecture route table: `| /chats/* | ChatService | EF Core + Postgres + Redis, Wolverine outbox, Microsoft.Extensions.AI → Ollama; SSE streaming |`.
- In **Backend**, change "auth services also call … (Question, Profile, Vote, Estimation, Notification)" to include `Chat`.
- In **Hard rules**, under the HtmlSanitizer rule, add: `Chat messages are Markdown, never stored or rendered as HTML (client renders without raw HTML), so they are exempt from the sanitizer rule.`
- Under **Wolverine**, change "Explicit … only for the QuestionService outbox" to "Durable outbox: QuestionService (explicit per message) and ChatService (`UseDurableOutboxOnAllSendingEndpoints` + `IDbContextOutbox`)."

- [ ] **Step 3: Commit**

```bash
git add Overflow.ChatService/README.md CLAUDE.md
git commit -m "docs: document ChatService"
```

---

### Task 21: Full verification

- [ ] **Step 1: Whole-solution build and tests**

Run: `dotnet build Overflow.slnx --configuration Release && dotnet test Overflow.slnx --configuration Release --no-build`
Expected: `Build succeeded`; every test project passes. Copy the summary lines (passed/skipped counts) into the PR. If any Docker-gated tests were skipped, say so explicitly.

- [ ] **Step 2: Docker image builds**

Run: `docker build -f Overflow.ChatService/Dockerfile -t overflow-chat:local .`
Expected: image builds successfully.

- [ ] **Step 3: Re-run the Task 18 smoke test** against the running Aspire stack and paste the output.

- [ ] **Step 4: Open the PR** into `development` (title: `feat: ChatService (phase 1 of chat rework)`). The description lists: test summary, smoke-test output, manual deploy prerequisites (`terraform apply` for the chat databases + configmap keys, Infisical `CONNECTION_STRINGS__REDIS` check, Ollama capacity check in `infra-production`).

---

## Phase 1 Done When

- All ChatService unit and integration tests pass (or the Docker ones are explicitly reported as skipped locally and pass in CI).
- Smoke test shows incremental SSE deltas, auto-title, a stopped partial reply, and 403 for guests.
- `kubectl kustomize` renders `chat-svc` in both overlays; `terraform validate` passes; CI builds the `overflow-chat` image.
- Q&A is untouched and still works (spot-check `/questions` locally).
