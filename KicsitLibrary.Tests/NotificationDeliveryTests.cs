using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Services.Backup;
using KicsitLibrary.Services.Notifications;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

public sealed class NotificationDeliveryTests
{
    [Theory]
    [InlineData("Email", "a@test.invalid", NotificationStatus.Pending, 0, null, NotificationDeliveryState.Queued)]
    [InlineData("InApp", null, NotificationStatus.Pending, 0, null, NotificationDeliveryState.Pending)]
    [InlineData("Email", "a@test.invalid", NotificationStatus.Sent, 1, null, NotificationDeliveryState.Sent)]
    [InlineData("Email", null, NotificationStatus.Failed, 0, "Member email is missing.", NotificationDeliveryState.MissingEmail)]
    [InlineData("Email", "a@test.invalid", NotificationStatus.Failed, 0, "Missing email setting(s): SMTP host.", NotificationDeliveryState.SmtpNotConfigured)]
    [InlineData("Email", "a@test.invalid", NotificationStatus.Failed, 1, "Mailbox full", NotificationDeliveryState.RetryPending)]
    [InlineData("Email", "a@test.invalid", NotificationStatus.Failed, 3, "Maximum retry count reached.", NotificationDeliveryState.Failed)]
    public void DeliveryState_DescribesWhatReallyHappened(
        string channel, string? email, NotificationStatus status, int retries, string? reason, NotificationDeliveryState expected)
    {
        var record = new NotificationRecord
        {
            NotificationType = NotificationType.SystemAlert,
            Channel = channel,
            RecipientEmail = email,
            Status = status,
            RetryCount = retries,
            FailureReason = reason
        };
        Assert.Equal(expected, record.DeliveryState);
    }

    [Fact]
    public async Task RetryFailed_SendsFailedEmails_ButNeverOldCodes()
    {
        await using var library = await LibraryServices.CreateAsync();
        var context = library.Database.Context;
        context.NotificationRecords.AddRange(
            Failed(NotificationType.AccountUpdate, "a@test.invalid"),
            Failed(NotificationType.PasswordReset, "b@test.invalid"),
            Failed(NotificationType.AccountUpdate, null));
        await context.SaveChangesAsync();

        var result = await library.Get<INotificationService>().RetryFailedEmailNotificationsAsync();

        Assert.Equal((1, 1, 0), (result.ProcessedCount, result.SentCount, result.FailedCount));
        Assert.Equal("a@test.invalid", Assert.Single(library.Mail.Messages).ToEmail);
    }

    private static NotificationRecord Failed(NotificationType type, string? email) => new()
    {
        NotificationType = type,
        Channel = "Email",
        RecipientEmail = email,
        RecipientName = "Member",
        Subject = "Subject",
        Message = "Message",
        Status = NotificationStatus.Failed,
        RetryCount = 1,
        FailureReason = "Temporary problem",
        DeduplicationKey = Guid.NewGuid().ToString()
    };

    [Fact]
    public async Task AutomaticDelivery_DoesNothingWhileEmailIsOff_AndThenSendsTheQueue()
    {
        await using var library = await LibraryServices.CreateAsync();
        var service = library.Get<INotificationService>();
        await library.SetAsync("EmailNotificationEnabled", "False");
        await service.CreateNotificationAsync(new NotificationRecord
        {
            NotificationType = NotificationType.AccountUpdate,
            Channel = "Email",
            RecipientEmail = "a@test.invalid",
            RecipientName = "Member",
            Subject = "Subject",
            Message = "Message"
        });
        await service.ProcessAutomaticDeliveryAsync();
        Assert.Equal(0, library.Mail.SendCount);

        await library.SetAsync("EmailNotificationEnabled", "True");
        Assert.Equal(1, (await service.ProcessAutomaticDeliveryAsync()).SentCount);
        Assert.Equal(0, (await service.ProcessAutomaticDeliveryAsync()).SentCount);
    }

    [Fact]
    public async Task TestEmail_ReportsRejectionAndSuccess_AndHidesThePassword()
    {
        await using var library = await LibraryServices.CreateAsync();
        await library.LoginAsync();
        var diagnostics = library.Get<IEmailDiagnosticsService>();
        library.Mail.EnqueueResult(new EmailSendResult { Succeeded = false, FailureReason = "Rejected development-test-password" });

        var failed = await diagnostics.SendTestEmailAsync("admin@test.invalid");
        Assert.False(failed.Succeeded);
        Assert.DoesNotContain("development-test-password", failed.Message);
        Assert.False((await diagnostics.GetStatusAsync()).IsReady);

        Assert.True((await diagnostics.SendTestEmailAsync("admin@test.invalid")).Succeeded);
        var status = await diagnostics.GetStatusAsync();
        Assert.True(status.IsReady);
        Assert.NotNull(status.LastSuccessfulTestAt);
        Assert.False((await diagnostics.SendTestEmailAsync("not an address")).Succeeded);
    }

    [Fact]
    public async Task TestEmail_IsRefusedForStaffWithoutSystemPermission()
    {
        await using var library = await LibraryServices.CreateAsync();
        await library.LoginAsync("librarian");
        Assert.False((await library.Get<IEmailDiagnosticsService>().SendTestEmailAsync("a@test.invalid")).Succeeded);
        Assert.Equal(0, library.Mail.SendCount);
    }

    [Fact]
    public void Schedulers_CountTheIntervalFromTheLastRun()
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(OverdueSchedulerBackgroundService.IsDue(new OverdueSchedulerStatus { IntervalMinutes = 60 }, now));
        Assert.False(OverdueSchedulerBackgroundService.IsDue(new OverdueSchedulerStatus { IntervalMinutes = 60, LastRunAt = now.AddMinutes(-59) }, now));
        Assert.True(OverdueSchedulerBackgroundService.IsDue(new OverdueSchedulerStatus { IntervalMinutes = 60, LastRunAt = now.AddMinutes(-60) }, now));
        Assert.False(AutomaticBackupBackgroundService.IsDue(new AutomaticBackupStatus { IntervalHours = 24, LastRunAt = now.AddHours(-23) }, now));
        Assert.True(AutomaticBackupBackgroundService.IsDue(new AutomaticBackupStatus { IntervalHours = 24, LastRunAt = now.AddDays(-2) }, now));
    }
}
