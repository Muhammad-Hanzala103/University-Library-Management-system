using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

public sealed class AccountSecurityTests
{
    private const string NewPassword = "Library2026";

    private static AccountRegistrationRequest Request(string number = "232201050") => new()
    {
        FullName = "New Student",
        Username = "newstudent",
        Email = "newstudent@test.invalid",
        PhoneNumber = "03001234567",
        Password = NewPassword,
        ConfirmPassword = NewPassword,
        RequestedRole = RoleNames.Student,
        MemberNumber = number,
        Program = "BSCS",
        Department = "Computer Science"
    };

    // ------------------------------------------------------------ sign in
    [Theory]
    [InlineData("superadmin")]
    [InlineData("admin")]
    [InlineData("librarian")]
    [InlineData("assistant")]
    [InlineData("auditor")]
    [InlineData("viewer")]
    public async Task EveryBuiltInRole_CanSignIn_AndCarriesItsPermissions(string username)
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);

        var result = await library.SignIn.SignInAsync(username, LibraryServices.PasswordOf(username));

        Assert.True(result.Succeeded, result.Message);
        var role = Assert.Single(library.Authentication.CurrentUser!.UserRoles).Role;
        Assert.Equal(username == "superadmin", role.RolePermissions.Count == 0 || role.Name == RoleNames.SuperAdmin);
    }

    [Fact]
    public async Task RepeatedWrongPasswords_LockTheAccount_EvenForTheRightPassword()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.SetAsync("MaxFailedLoginAttempts", "3");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.False((await library.SignIn.SignInAsync("librarian", "wrong")).Succeeded);
        }

        var locked = await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"));
        Assert.Equal(SignInStatus.LockedOut, locked.Status);
        Assert.Null(library.Authentication.CurrentUser);

        var user = await library.Fresh().Users.SingleAsync(item => item.Username == "librarian");
        user.LockoutEndsAt = DateTime.UtcNow.AddMinutes(-1);
        await library.Database.Context.SaveChangesAsync();
        Assert.True((await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"))).Succeeded);
    }

    [Theory]
    [InlineData(AccountStatuses.PendingApproval, false, SignInStatus.PendingApproval)]
    [InlineData(AccountStatuses.Rejected, false, SignInStatus.Rejected)]
    [InlineData(AccountStatuses.Deactivated, false, SignInStatus.Inactive)]
    public async Task AccountsThatAreNotActive_CannotSignIn(string status, bool isActive, SignInStatus expected)
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var user = await library.Fresh().Users.SingleAsync(item => item.Username == "viewer");
        user.AccountStatus = status;
        user.IsActive = isActive;
        await library.Database.Context.SaveChangesAsync();

        Assert.Equal(expected, (await library.SignIn.SignInAsync("viewer", LibraryServices.PasswordOf("viewer"))).Status);
        Assert.Null(library.Authentication.CurrentUser);
    }

    [Fact]
    public async Task DeletedAccount_CannotSignIn()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var user = await library.Fresh().Users.SingleAsync(item => item.Username == "viewer");
        user.IsDeleted = true;
        await library.Database.Context.SaveChangesAsync();

        Assert.Equal(SignInStatus.InvalidCredentials, (await library.SignIn.SignInAsync("viewer", LibraryServices.PasswordOf("viewer"))).Status);
    }

    // ------------------------------------------------------------ registration and approval
    [Fact]
    public async Task Registration_WaitsForApproval_ThenSignsInWithTheApprovedRoleAndLinkedRecord()
    {
        await using var library = await LibraryServices.CreateAsync();
        var student = await library.AddStudentAsync("232201050");
        var accounts = library.Get<IAccountService>();

        Assert.True((await accounts.RegisterAsync(Request())).Succeeded);
        var pending = await library.Fresh().Users.SingleAsync(item => item.Username == "newstudent");
        Assert.Equal(AccountStatuses.PendingApproval, pending.AccountStatus);
        Assert.False(pending.IsActive);
        Assert.DoesNotContain(NewPassword, pending.PasswordHash);
        Assert.Equal(SignInStatus.PendingApproval, (await library.SignIn.SignInAsync("newstudent", NewPassword)).Status);

        await library.LoginAsync();
        var approval = await accounts.ApproveAsync(pending.Id, RoleNames.Student, "Checked");
        Assert.True(approval.Succeeded, approval.Message);
        await library.Authentication.LogoutAsync();

        Assert.True((await library.SignIn.SignInAsync("newstudent", NewPassword)).Succeeded);
        var user = library.Authentication.CurrentUser!;
        Assert.Equal(RoleNames.Student, Assert.Single(user.UserRoles).Role.Name);
        Assert.Equal(student.Id, user.LinkedStudentId);

        // The approval email is queued and leaves with the next background delivery.
        await library.Get<INotificationService>().ProcessAutomaticDeliveryAsync();
        Assert.Contains(library.Mail.Messages, message => message.ToEmail == "newstudent@test.invalid");
    }

    [Fact]
    public async Task Registration_RejectsDuplicatesAndInvalidInput()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var accounts = library.Get<IAccountService>();
        Assert.True((await accounts.RegisterAsync(Request())).Succeeded);

        Assert.False((await accounts.RegisterAsync(Request())).Succeeded);

        var weak = Request("232201051");
        weak.Username = "another";
        weak.Email = "another@test.invalid";
        weak.Password = weak.ConfirmPassword = "short";
        Assert.False((await accounts.RegisterAsync(weak)).Succeeded);

        var letters = Request("AB-12");
        letters.Username = "another";
        letters.Email = "another@test.invalid";
        Assert.False((await accounts.RegisterAsync(letters)).Succeeded);
        Assert.Equal(1, await library.Fresh().Users.CountAsync(item => item.AccountStatus == AccountStatuses.PendingApproval));
    }

    [Fact]
    public async Task OnlyAuthorizedStaff_CanApprove_AndOnlySuperAdminGrantsAdminRoles()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var accounts = library.Get<IAccountService>();
        await accounts.RegisterAsync(Request());
        var id = await library.Fresh().Users.Where(item => item.Username == "newstudent").Select(item => item.Id).SingleAsync();

        await library.LoginAsync("librarian");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => accounts.ApproveAsync(id, RoleNames.Student, null));

        await library.LoginAsync("admin");
        Assert.False((await accounts.ApproveAsync(id, RoleNames.SuperAdmin, null)).Succeeded);
        Assert.Equal(AccountStatuses.PendingApproval, (await library.Fresh().Users.SingleAsync(item => item.Id == id)).AccountStatus);
    }

    // ------------------------------------------------------------ password reset
    [Fact]
    public async Task PasswordReset_CodeIsHashed_WorksOnce_AndIsNeverStoredInNotifications()
    {
        await using var library = await LibraryServices.CreateAsync();
        Assert.True((await library.SignIn.BeginPasswordResetAsync("librarian")).CanEnterCode);
        var code = library.CodeFromLastEmail("Reset code:");
        Assert.Contains("ilmokutub://password-reset?account=librarian", library.Mail.Messages[^1].PlainTextBody);

        var context = library.Fresh();
        Assert.NotEqual(code, (await context.Users.SingleAsync(item => item.Username == "librarian")).PasswordResetTokenHash);
        Assert.DoesNotContain(await context.NotificationRecords.ToListAsync(), item => item.Message.Contains(code));
        Assert.DoesNotContain(await context.ActivityLogs.ToListAsync(), item => item.Detail.Contains(code));

        Assert.True(await library.Authentication.ResetPasswordAsync("librarian", code.ToLowerInvariant(), NewPassword));
        Assert.False(await library.Authentication.ResetPasswordAsync("librarian", code, "Another2026"));
        Assert.True((await library.SignIn.SignInAsync("librarian", NewPassword)).Succeeded);
    }

    [Fact]
    public async Task PasswordReset_ExpiredOrGuessedCodes_AreRefused()
    {
        await using var library = await LibraryServices.CreateAsync();
        await library.SignIn.BeginPasswordResetAsync("librarian");
        var code = library.CodeFromLastEmail("Reset code:");
        var user = await library.Fresh().Users.SingleAsync(item => item.Username == "librarian");
        user.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await library.Database.Context.SaveChangesAsync();
        Assert.False(await library.Authentication.ResetPasswordAsync("librarian", code, NewPassword));

        user = await library.Fresh().Users.SingleAsync(item => item.Username == "librarian");
        user.PasswordResetRequestedAt = null;
        await library.Database.Context.SaveChangesAsync();
        await library.SignIn.BeginPasswordResetAsync("librarian");
        code = library.CodeFromLastEmail("Reset code:");
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.False(await library.Authentication.ResetPasswordAsync("librarian", "AAAA-BBBB-CCCC", NewPassword));
        }

        Assert.False(await library.Authentication.ResetPasswordAsync("librarian", code, NewPassword));
    }

    [Fact]
    public async Task PasswordReset_UnknownAccount_GivesTheSameAnswer_AndSendsNothing()
    {
        await using var library = await LibraryServices.CreateAsync();
        var known = await library.SignIn.BeginPasswordResetAsync("librarian");
        var sent = library.Mail.SendCount;
        var unknown = await library.SignIn.BeginPasswordResetAsync("nobody");

        Assert.Equal(known.Message, unknown.Message);
        Assert.Equal(sent, library.Mail.SendCount);
    }

    [Fact]
    public async Task PasswordReset_WithoutEmailSetup_NeverClaimsThatAMessageWasSent()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);

        var result = await library.SignIn.BeginPasswordResetAsync("librarian");

        Assert.False(result.CanEnterCode);
        Assert.Contains("administrator", result.Message);
        Assert.Equal(0, library.Mail.SendCount);
    }

    // ------------------------------------------------------------ two factor
    [Fact]
    public async Task TwoFactor_BlocksTheSession_UntilTheEmailedCodeIsEntered()
    {
        await using var library = await LibraryServices.CreateAsync();
        var recoveryCodes = await TurnOnTwoFactorAsync(library);
        await library.Authentication.LogoutAsync();

        Assert.Equal(SignInStatus.TwoFactorRequired, (await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"))).Status);
        Assert.Null(library.Authentication.CurrentUser);
        Assert.False((await library.SignIn.CompleteTwoFactorAsync("000000x")).Succeeded);
        Assert.True((await library.SignIn.CompleteTwoFactorAsync(library.CodeFromLastEmail("code is"))).Succeeded);
        Assert.NotNull(library.Authentication.CurrentUser);

        await library.Authentication.LogoutAsync();
        await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"));
        Assert.True((await library.SignIn.CompleteTwoFactorAsync(recoveryCodes[0])).Succeeded);

        await library.Authentication.LogoutAsync();
        await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"));
        Assert.False((await library.SignIn.CompleteTwoFactorAsync(recoveryCodes[0])).Succeeded);
    }

    [Fact]
    public async Task TwoFactor_TooManyWrongCodes_InvalidateTheCode()
    {
        await using var library = await LibraryServices.CreateAsync();
        await TurnOnTwoFactorAsync(library);
        await library.Authentication.LogoutAsync();
        await library.SignIn.SignInAsync("librarian", LibraryServices.PasswordOf("librarian"));
        var code = library.CodeFromLastEmail("code is");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await library.SignIn.CompleteTwoFactorAsync("wrong1");
        }

        Assert.False((await library.SignIn.CompleteTwoFactorAsync(code)).Succeeded);
        Assert.Null(library.Authentication.CurrentUser);
    }

    [Fact]
    public async Task TwoFactor_SetupFails_WhenTheCodeCannotBeDelivered()
    {
        await using var library = await LibraryServices.CreateAsync();
        await library.LoginAsync("librarian");
        library.Mail.EnqueueResult(new EmailSendResult { Succeeded = false, FailureReason = "Rejected" });

        Assert.False((await library.SignIn.BeginTwoFactorSetupAsync()).Succeeded);
        Assert.False((await library.Fresh().Users.SingleAsync(item => item.Username == "librarian")).IsTwoFactorEnabled);
    }

    private static async Task<IReadOnlyList<string>> TurnOnTwoFactorAsync(LibraryServices library)
    {
        await library.LoginAsync("librarian");
        var begin = await library.SignIn.BeginTwoFactorSetupAsync();
        Assert.True(begin.Succeeded, begin.Message);
        var confirm = await library.SignIn.ConfirmTwoFactorSetupAsync(library.CodeFromLastEmail("code is"));
        Assert.True(confirm.Succeeded, confirm.Message);
        Assert.NotEmpty(confirm.RecoveryCodes);
        return confirm.RecoveryCodes;
    }

    // ------------------------------------------------------------ external sign in
    [Fact]
    public async Task ExternalSignIn_MatchesOnlyVerifiedEmailsOfApprovedAccounts()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        library.External.Identity = new ExternalIdentity
        {
            Provider = ExternalProviders.Google,
            Subject = "subject-1",
            Email = "librarian@kicsit.edu.pk",
            IsEmailVerified = false
        };
        Assert.False((await library.SignIn.SignInWithProviderAsync(ExternalProviders.Google)).Succeeded);

        library.External.Identity = new ExternalIdentity
        {
            Provider = ExternalProviders.Google,
            Subject = "subject-2",
            Email = "stranger@test.invalid",
            IsEmailVerified = true
        };
        Assert.False((await library.SignIn.SignInWithProviderAsync(ExternalProviders.Google)).Succeeded);

        library.External.Identity = new ExternalIdentity
        {
            Provider = ExternalProviders.Google,
            Subject = "subject-1",
            Email = "librarian@kicsit.edu.pk",
            IsEmailVerified = true
        };
        var result = await library.SignIn.SignInWithProviderAsync(ExternalProviders.Google);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("librarian", library.Authentication.CurrentUser!.Username);
    }

    // ------------------------------------------------------------ permissions
    [Fact]
    public async Task Services_RefuseActionsThatTheRoleDoesNotAllow()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        var student = await library.AddStudentAsync("232201060");
        await library.AddTitleAsync("Protected", "ACC-1");
        await library.LoginAsync("viewer");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            library.Get<ICirculationService>().IssueBookAsync("ACC-1", student.Id, MemberType.Student, 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            library.Get<IConsumerService>().DeleteStudentAsync(student.Id, "Reason", 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            library.Get<ICatalogService>().AddAuthorAsync(new Author { Name = "Nobody" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            library.Get<IFineService>().CollectPaymentAsync(1, 10, null));
    }
}
