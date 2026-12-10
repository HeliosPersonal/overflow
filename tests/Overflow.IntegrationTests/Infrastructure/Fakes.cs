using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Options;
using Overflow.NotificationService.Channels;
using Overflow.NotificationService.Templates;

namespace Overflow.IntegrationTests.Infrastructure;

/// <summary>Only the LLM is faked (TopicTitleHandler needs a model); everything else in the hosts is real.</summary>
public sealed class FakeModelRegistry : IModelRegistry, IChatClient
{
    public const string ModelId = "test-model";
    public const string Title = "Auto generated title";

    public string DefaultModelId => ModelId;

    public IReadOnlyList<ChatModelOptions> Models { get; } =
        [new() { Id = ModelId, Provider = "ollama", DisplayName = "Test", ContextWindow = 8192 }];

    public ChatModelOptions? Find(string modelId) => Models.FirstOrDefault(m => m.Id == modelId);
    public ChatModelOptions? FindFor(string modelId, bool isAdmin) =>
        Find(modelId) is { } m && (isAdmin || !m.AdminOnly) ? m : null;
    public IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin) =>
        isAdmin ? Models : [.. Models.Where(m => !m.AdminOnly)];
    public IChatClient GetClient(string modelId) => this;
    public ChatOptions CreateOptions(string modelId, int maxOutputTokens) =>
        new() { ModelId = modelId, MaxOutputTokens = maxOutputTokens };

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Title)));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

public sealed record SentNotification(string Recipient, string Subject, string Html, string? Text);

/// <summary>Stands in for MailgunEmailChannel (the only part of NotificationService that talks to the outside world).</summary>
public sealed class RecordingEmailChannel : INotificationChannel
{
    public ConcurrentQueue<SentNotification> Sent { get; } = new();
    public string ChannelName => "Email";

    public Task SendAsync(string recipient, string subject, string body, string? plainTextBody = null,
        IReadOnlyList<InlineImage>? inlineImages = null)
    {
        Sent.Enqueue(new SentNotification(recipient, subject, body, plainTextBody));
        return Task.CompletedTask;
    }
}

/// <summary>Fake Keycloak admin API: token endpoint + DELETE /users/{id}; records every request.</summary>
public sealed class FakeKeycloakHandler : HttpMessageHandler
{
    public ConcurrentQueue<(HttpMethod Method, string Path)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue((request.Method, request.RequestUri!.AbsolutePath));
        var response = request.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"fake","expires_in":300}""", Encoding.UTF8, "application/json"),
            }
            : new HttpResponseMessage(HttpStatusCode.NoContent);
        return Task.FromResult(response);
    }
}
