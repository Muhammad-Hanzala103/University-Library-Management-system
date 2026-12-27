using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Tests;

public sealed class CirculationWorkflowTests
{
    // ------------------------------------------------------------ return fine policy
    [Theory]
    [InlineData(0, "Normal", 0, 0)]
    [InlineData(5, "Normal", 5, 50)]
    [InlineData(0, "Lost", 0, 1200)]
    [InlineData(3, "Damaged", 3, 1230)]
    public void ReturnFine_AddsOverdueAndReplacement(int daysLate, string condition, int expectedDays, decimal expectedTotal)
    {
        var returned = new DateTime(2026, 6, 20, 8, 0, 0, DateTimeKind.Utc);
        var fine = ReturnFineCalculator.Calculate(returned.AddDays(-daysLate), returned, 10, condition, 1000);

        Assert.Equal(expectedDays, fine.OverdueDays);
        Assert.Equal(expectedTotal, fine.Total);
    }

    [Fact]
    public async Task IssueAndReturn_KeepCopyFineAndPaymentConsistent()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var student = await library.AddStudentAsync("232201001");
        await library.AddTitleAsync("Algorithms", "ACC-1");
        await library.LoginAsync("librarian");
        var circulation = library.Get<ICirculationService>();
        var userId = library.Authentication.CurrentUser!.Id;

        var issue = await circulation.IssueBookAsync("acc-1", student.Id, MemberType.Student, userId);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            circulation.IssueBookAsync("ACC-1", student.Id, MemberType.Student, userId));

        var context = library.Fresh();
        (await context.IssueRecords.SingleAsync()).ExpectedReturnDate = DateTime.UtcNow.AddDays(-10);
        await context.SaveChangesAsync();
        Assert.NotNull(await circulation.GetActiveIssueAsync("ACC-1"));

        // The scoped context still tracks the loan with its old date, so the return runs in a new scope.
        await using var scope = library.NewScope();
        var desk = scope.ServiceProvider.GetRequiredService<ICirculationService>();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            desk.ReceiveBookAsync("ACC-1", "Normal", 500, null, null, userId));
        await desk.ReceiveBookAsync("ACC-1", "Normal", 40, null, null, userId);

        context = library.Fresh();
        var fine = await context.Fines.Include(item => item.Payments).SingleAsync();
        Assert.Equal((100m, 40m, 60m, FineStatus.Partial), (fine.FineAmount, fine.PaidAmount, fine.RemainingAmount, fine.PaymentStatus));
        Assert.Equal(40, Assert.Single(fine.Payments).Amount);
        Assert.Equal(BookStatus.Available, (await context.BookCopies.SingleAsync()).AvailabilityStatus);
        Assert.Equal(issue.Id, fine.IssueRecordId);

        // An unpaid balance blocks the next loan.
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            desk.IssueBookAsync("ACC-1", student.Id, MemberType.Student, userId));
        Assert.Contains("unpaid fines", blocked.Message);
    }

    // ------------------------------------------------------------ fines
    [Fact]
    public async Task Fine_PaymentsWaiverAndReceipt_AreRecorded()
    {
        await using var library = await LibraryServices.CreateAsync();
        var fineId = await AddFineAsync(library, 100);
        await library.LoginAsync("librarian");
        var fines = library.Get<IFineService>();

        Assert.False((await fines.CollectPaymentAsync(fineId, 0, null)).Succeeded);
        Assert.False((await fines.CollectPaymentAsync(fineId, 101, null)).Succeeded);
        var payment = await fines.CollectPaymentAsync(fineId, 30, "Cash");
        Assert.Equal((30m, 70m), (payment.Receipt!.AmountPaid, payment.Receipt.BalanceAfterPayment));
        Assert.False((await fines.WaiveAsync(fineId, 70, " ")).Succeeded);
        Assert.True((await fines.WaiveAsync(fineId, 70, "Approved by the head")).Succeeded);

        var fine = await library.Fresh().Fines.SingleAsync();
        Assert.Equal((0m, 70m, FineStatus.Waived), (fine.RemainingAmount, fine.WaivedAmount, fine.PaymentStatus));
        var summary = await fines.GetSummaryAsync();
        Assert.Equal((100m, 30m, 70m, 0m, 30m), (summary.TotalFines, summary.PaidFines, summary.WaivedFines, summary.UnpaidFines, summary.CollectedToday));
    }

    [Fact]
    public async Task Fine_Search_UsesFinancialYearMaterialAndStatus()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var fineId = await AddFineAsync(library, 100);
        var context = library.Fresh();
        (await context.Fines.SingleAsync(item => item.Id == fineId)).CreatedAt = new DateTime(2025, 6, 30, 6, 0, 0, DateTimeKind.Utc);
        await context.SaveChangesAsync();
        var fines = library.Get<IFineService>();

        Assert.Single(await fines.SearchAsync(new FineFilter { FinancialYear = "2024-2025" }));
        Assert.Empty(await fines.SearchAsync(new FineFilter { FinancialYear = "2025-2026" }));
        Assert.Empty(await fines.SearchAsync(new FineFilter { MaterialType = MaterialType.Journal }));
        Assert.Empty(await fines.SearchAsync(new FineFilter { Status = FineStatus.Paid }));
        Assert.Single(await fines.SearchAsync(new FineFilter { SearchText = "232201001", OutstandingOnly = true }));
    }

    [Fact]
    public async Task FineReminder_ReportsDeliveryHonestly_AndIsNotRepeatedWithinTheCooldown()
    {
        await using var library = await LibraryServices.CreateAsync();
        var fineId = await AddFineAsync(library, 100);
        await library.LoginAsync("librarian");
        library.Mail.EnqueueResult(new EmailSendResult { Succeeded = false, FailureReason = "The mailbox is full" });

        var result = await library.Get<IFineService>().SendReminderAsync(fineId);
        Assert.False(result.Succeeded);
        Assert.Contains("not sent", result.Message);
        Assert.Equal(0, await library.Get<IFineService>().CreateDueRemindersAsync());
    }

    private static async Task<int> AddFineAsync(LibraryServices library, decimal amount)
    {
        var student = await library.AddStudentAsync("232201001");
        var book = await library.AddTitleAsync("Networks", "ACC-9");
        var context = library.Database.Context;
        var issue = new IssueRecord
        {
            AccessionNumber = "ACC-9",
            BookCopyId = book.BookCopies.Single().Id,
            StudentId = student.Id,
            IssueDate = DateTime.UtcNow.AddDays(-30),
            ExpectedReturnDate = DateTime.UtcNow.AddDays(-16),
            FinePerDay = 10,
            IssuedByUserId = await context.Users.Select(item => item.Id).FirstAsync()
        };
        context.IssueRecords.Add(issue);
        await context.SaveChangesAsync();
        var fine = new Fine
        {
            FineRecordNumber = "FINE-1",
            StudentId = student.Id,
            IssueRecordId = issue.Id,
            AccessionNumber = "ACC-9",
            FineAmount = amount,
            RemainingAmount = amount,
            PaymentStatus = FineStatus.Unpaid
        };
        context.Fines.Add(fine);
        await context.SaveChangesAsync();
        return fine.Id;
    }

    // ------------------------------------------------------------ reservations
    [Fact]
    public async Task Queue_HoldsReturnedCopyForTheFirstMember_AndProtectsItFromOthers()
    {
        await using var library = await LibraryServices.CreateAsync();
        var borrower = await library.AddStudentAsync("1001", "borrower@test.invalid");
        var first = await library.AddStudentAsync("1002", "first@test.invalid");
        var second = await library.AddStudentAsync("1003", "second@test.invalid");
        var book = await library.AddTitleAsync("Popular", "ACC-1");
        await library.LoginAsync("librarian");
        var userId = library.Authentication.CurrentUser!.Id;
        var circulation = library.Get<ICirculationService>();
        var reservations = library.Get<IReservationService>();

        await circulation.IssueBookAsync("ACC-1", borrower.Id, MemberType.Student, userId);
        Assert.True((await reservations.CreateReservationAsync(book.Id, first.Id, MemberType.Student)).Succeeded);
        Assert.False((await reservations.CreateReservationAsync(book.Id, first.Id, MemberType.Student)).Succeeded);
        Assert.True((await reservations.CreateReservationAsync(book.Id, second.Id, MemberType.Student)).Succeeded);
        await circulation.ReceiveBookAsync("ACC-1", "Normal", 0, null, null, userId);

        var queue = await reservations.GetReservationQueueAsync(book.Id);
        Assert.Equal(ReservationStatus.Available, queue[0].Status);
        Assert.Equal(("1002", "ACC-1"), (queue[0].MemberCode, queue[0].AccessionNumber));
        Assert.Contains(library.Mail.Messages, message => message.ToEmail == "first@test.invalid");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            circulation.IssueBookAsync("ACC-1", second.Id, MemberType.Student, userId));

        await circulation.IssueBookAsync("ACC-1", first.Id, MemberType.Student, userId);
        var statuses = await library.Fresh().Reservations.OrderBy(item => item.Id).Select(item => item.Status).ToListAsync();
        Assert.Equal([ReservationStatus.Issued, ReservationStatus.Pending], statuses);
    }

    [Fact]
    public async Task Queue_MovesToTheNextMember_WhenAPickupExpires()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var first = await library.AddStudentAsync("1002");
        var second = await library.AddStudentAsync("1003");
        var book = await library.AddTitleAsync("Popular", "ACC-1");
        await library.LoginAsync("librarian");
        var reservations = library.Get<IReservationService>();
        await reservations.CreateReservationAsync(book.Id, first.Id, MemberType.Student);
        await reservations.CreateReservationAsync(book.Id, second.Id, MemberType.Student);
        Assert.Equal(1, await reservations.ProcessQueuesAsync());

        Assert.Equal(1, await reservations.ExpireOldReservationsAsync(DateTime.UtcNow.AddDays(4)));
        await reservations.ProcessQueuesAsync();

        var items = await library.Fresh().Reservations.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(ReservationStatus.Expired, items[0].Status);
        Assert.Equal(ReservationStatus.Available, items[1].Status);
        Assert.Equal(BookStatus.Reserved, (await library.Fresh().BookCopies.SingleAsync()).AvailabilityStatus);
    }

    // ------------------------------------------------------------ background jobs
    [Fact]
    public async Task MaintenanceJobs_DoRealWork_RespectTheirSwitch_AndRemember()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var student = await library.AddStudentAsync("1002");
        var book = await library.AddTitleAsync("Popular", "ACC-1");
        await library.LoginAsync("librarian");
        await library.Get<IReservationService>().CreateReservationAsync(book.Id, student.Id, MemberType.Student);
        var maintenance = library.Get<IMaintenanceService>();

        await library.SetAsync("ReservationWorkerEnabled", "False");
        Assert.Null(await maintenance.RunIfDueAsync(MaintenanceJob.ReservationQueue));
        await library.SetAsync("ReservationWorkerEnabled", "True");
        Assert.Contains("set aside 1", await maintenance.RunIfDueAsync(MaintenanceJob.ReservationQueue));
        Assert.Null(await maintenance.RunIfDueAsync(MaintenanceJob.ReservationQueue));

        var status = (await maintenance.GetStatusAsync()).Single(item => item.Job == MaintenanceJob.ReservationQueue);
        Assert.NotNull(status.LastRunAt);
        Assert.True(status.NextRunAt > status.LastRunAt);
    }
}
