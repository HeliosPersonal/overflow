using Microsoft.Extensions.DependencyInjection;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using Overflow.NotificationService.Features.Notifications.Commands;
using Wolverine;

namespace Overflow.IntegrationTests.Events;

/// <summary>
/// SendNotification: published by NotificationService's own PublishNotificationHandler (IMessageBus) and consumed by
/// NotificationService's SendNotificationHandler: publisher and consumer are the same service, so it must travel
/// through Rabbit rather than a local queue. Only the Mailgun channel is faked.
/// </summary>
[Collection(MessagingCollection.Name)]
public class SendNotificationTests(MessagingFixture fx)
{
    [DockerFact]
    public async Task NotificationService_to_NotificationService_renders_template_and_sends_email()
    {
        var recipient = $"{Guid.NewGuid():N}@example.test";
        await using var scope = fx.Notification.Services.CreateAsyncScope();
        await new PublishNotificationHandler(scope.ServiceProvider.GetRequiredService<IMessageBus>()).HandleCommand(
            new PublishNotificationCommand(new SendNotification(NotificationChannel.Email, recipient,
                NotificationTemplate.PasswordReset,
                new Dictionary<string, string> { ["appName"] = "Overflow", ["resetUrl"] = "https://overflow.test/reset/abc" })),
            default);

        await Eventually.AssertAsync(() =>
        {
            var sent = Assert.Single(fx.Email.Sent, s => s.Recipient == recipient);
            Assert.Equal("Reset your Overflow password", sent.Subject);   // enum Template + dictionary survived the round trip
            Assert.Contains("https://overflow.test/reset/abc", sent.Html);
            return Task.CompletedTask;
        });
    }

    [DockerFact]
    public async Task Every_template_is_deliverable_over_rabbit()
    {
        var recipient = $"{Guid.NewGuid():N}@example.test";
        await using var scope = fx.Notification.Services.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        foreach (var template in Enum.GetValues<NotificationTemplate>())
        {
            await bus.PublishAsync(new SendNotification(NotificationChannel.Email, recipient, template,
                new Dictionary<string, string> { ["appName"] = "Overflow" }));
        }

        await Eventually.AssertAsync(() =>
        {
            Assert.Equal(Enum.GetValues<NotificationTemplate>().Length, fx.Email.Sent.Count(s => s.Recipient == recipient));
            return Task.CompletedTask;
        });
    }
}
