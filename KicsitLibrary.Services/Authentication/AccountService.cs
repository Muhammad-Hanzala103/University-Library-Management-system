using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Authentication
{
    public sealed class AccountService(
        KicsitLibraryDbContext context,
        IAuthenticationService authenticationService,
        IPasswordHasher passwordHasher,
        IActivityLogService activityLogService,
        INotificationService notificationService) : IAccountService
    {
        private static readonly string[] SuperAdminOnlyRoles = [RoleNames.SuperAdmin, RoleNames.Admin];

        // ==========================================
        // SELF REGISTRATION
        // ==========================================
        public async Task<AccountOperationResult> RegisterAsync(AccountRegistrationRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (await context.SystemSettings.AsNoTracking()
                    .AnyAsync(setting => setting.Key == "AllowAccountRequests" && setting.Value == "False"))
            {
                return AccountOperationResult.Failure("New account requests are turned off. Contact the administrator.");
            }

            var problem = Validate(request);
            if (problem != null)
            {
                return AccountOperationResult.Failure(problem);
            }

            var username = request.Username.Trim();
            var email = request.Email.Trim();
            var normalizedUsername = username.ToLowerInvariant();
            var normalizedEmail = email.ToLowerInvariant();

            // Deleted and rejected accounts still own their username because the database keeps the row.
            if (await context.Users.IgnoreQueryFilters()
                    .AnyAsync(user => user.Username.ToLower() == normalizedUsername))
            {
                return AccountOperationResult.Failure("This username is already taken. Choose another one.");
            }

            if (await context.Users.AnyAsync(user => user.Email.ToLower() == normalizedEmail))
            {
                return AccountOperationResult.Failure("An account with this email address already exists.");
            }

            var memberNumber = request.MemberNumber.Trim();
            var user = new User
            {
                FullName = request.FullName.Trim(),
                Username = username,
                Email = email,
                PhoneNumber = Clean(request.PhoneNumber),
                PasswordHash = passwordHasher.HashPassword(request.Password),
                Role = request.RequestedRole,
                MemberNumber = Clean(memberNumber),
                CNIC = Clean(request.Cnic),
                Program = Clean(request.Program),
                Department = Clean(request.Department),
                RequestRemarks = Clean(request.Remarks),
                AccountStatus = AccountStatuses.PendingApproval,
                IsActive = false
            };

            if (RoleNames.IsStudent(request.RequestedRole))
            {
                var studentId = await context.Students
                    .Where(student => student.RegistrationNumber == memberNumber)
                    .Select(student => (int?)student.Id)
                    .FirstOrDefaultAsync();
                if (studentId.HasValue &&
                    await context.Users.AnyAsync(item => item.LinkedStudentId == studentId))
                {
                    return AccountOperationResult.Failure("An account already exists for this registration number.");
                }

                user.LinkedStudentId = studentId;
            }
            else if (RoleNames.IsEmployee(request.RequestedRole))
            {
                var facultyId = await context.FacultyStaff
                    .Where(member => member.PersonnelNumber.ToLower() == memberNumber.ToLower())
                    .Select(member => (int?)member.Id)
                    .FirstOrDefaultAsync();
                if (facultyId.HasValue &&
                    await context.Users.AnyAsync(item => item.LinkedFacultyId == facultyId))
                {
                    return AccountOperationResult.Failure("An account already exists for this personnel number.");
                }

                user.LinkedFacultyId = facultyId;
            }

            context.Users.Add(user);
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Requested",
                $"{request.RequestedRole} account requested for username {username}.",
                user.Id);
            await notificationService.CreateNotificationAsync(
                new NotificationRecord
                {
                    NotificationType = NotificationType.SystemAlert,
                    Channel = "InApp",
                    RecipientName = "Library Administrator",
                    RecipientCode = "ADMIN",
                    Subject = "New account request",
                    Message = $"{user.FullName} asked for a {request.RequestedRole} account. Review it in User Management."
                },
                0,
                user.Id);
            return AccountOperationResult.Success(
                "Your request was submitted. You can sign in after an administrator approves it.");
        }

        private static string? Validate(AccountRegistrationRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 3)
                return "Enter your full name.";
            if (!LibraryValidator.IsUsernameValid(request.Username))
                return "Username must be 3 to 40 characters: letters, numbers, dot or underscore.";
            if (!LibraryValidator.IsEmailValid(request.Email))
                return "Enter a valid email address, for example name@example.com.";
            if (!LibraryValidator.IsPhoneValid(request.PhoneNumber))
                return "Enter a valid phone number.";
            if (!RoleNames.Requestable.Contains(request.RequestedRole))
                return "Choose an account type.";
            if (!string.IsNullOrWhiteSpace(request.Cnic) && !LibraryValidator.IsCnicValid(request.Cnic))
                return "CNIC must look like 12345-1234567-1.";
            if (RoleNames.IsStudent(request.RequestedRole))
            {
                if (!LibraryValidator.IsRegistrationNumberValid(request.MemberNumber.Trim()))
                    return "Registration number is required and must contain digits only.";
                if (!LibraryValidator.Programs.Contains(request.Program))
                    return "Choose a program.";
            }
            else if (RoleNames.IsEmployee(request.RequestedRole) && string.IsNullOrWhiteSpace(request.MemberNumber))
            {
                return "Personnel number is required.";
            }
            else if (request.RequestedRole is RoleNames.Visitor or RoleNames.Auditor &&
                     string.IsNullOrWhiteSpace(request.Cnic))
            {
                return "CNIC is required for this account type.";
            }

            if ((RoleNames.IsStudent(request.RequestedRole) || RoleNames.IsEmployee(request.RequestedRole)) &&
                !LibraryValidator.Departments.Contains(request.Department))
                return "Choose a department.";
            var passwordProblem = LibraryValidator.GetPasswordProblem(request.Password);
            if (passwordProblem != null)
                return passwordProblem;
            return request.Password == request.ConfirmPassword ? null : "The two passwords do not match.";
        }

        // ==========================================
        // ADMINISTRATION
        // ==========================================
        public async Task<IReadOnlyList<AccountListItem>> GetAccountsAsync(string? status = null, string? search = null)
        {
            await RequireAdministratorAsync();
            var users = await context.Users
                .AsNoTracking()
                .Include(user => user.UserRoles)
                .ThenInclude(userRole => userRole.Role)
                .OrderByDescending(user => user.CreatedAt)
                .ToListAsync();
            var studentIds = users.Where(user => user.LinkedStudentId.HasValue).Select(user => user.LinkedStudentId!.Value).ToList();
            var facultyIds = users.Where(user => user.LinkedFacultyId.HasValue).Select(user => user.LinkedFacultyId!.Value).ToList();
            var students = await context.Students.AsNoTracking()
                .Where(student => studentIds.Contains(student.Id))
                .ToDictionaryAsync(student => student.Id, student => $"{student.Name}, {student.RegistrationNumber}");
            var faculty = await context.FacultyStaff.AsNoTracking()
                .Where(member => facultyIds.Contains(member.Id))
                .ToDictionaryAsync(member => member.Id, member => $"{member.Name}, {member.PersonnelNumber}");
            var names = users.ToDictionary(user => user.Id, user => user.FullName);

            IEnumerable<AccountListItem> items = users.Select(user =>
            {
                var linked = user.LinkedStudentId is { } studentId && students.TryGetValue(studentId, out var student)
                    ? student
                    : user.LinkedFacultyId is { } facultyId && faculty.TryGetValue(facultyId, out var member)
                        ? member
                        : null;
                return new AccountListItem
                {
                    UserId = user.Id,
                    FullName = user.FullName,
                    Username = user.Username,
                    Email = user.Email,
                    PhoneNumber = user.PhoneNumber,
                    RequestedRole = user.Role ?? string.Empty,
                    AssignedRole = string.Join(", ", user.UserRoles.Select(item => item.Role.Name)),
                    Status = ResolveStatus(user),
                    MemberNumber = user.MemberNumber,
                    Cnic = user.CNIC,
                    Program = user.Program,
                    Department = user.Department,
                    RequestRemarks = user.RequestRemarks,
                    LinkedRecord = linked ?? (string.IsNullOrWhiteSpace(user.MemberNumber)
                        ? "Not linked to a member record"
                        : $"No member record matches {user.MemberNumber}"),
                    HasLinkedRecord = linked != null,
                    CreatedAt = user.CreatedAt.ToLocalTime(),
                    ApprovedBy = user.ApprovedByUserId is { } approver ? names.GetValueOrDefault(approver) : null,
                    ApprovedAt = user.ApprovedAt?.ToLocalTime(),
                    ApprovalRemarks = user.ApprovalRemarks,
                    LastLoginAt = user.LastLoginAt?.ToLocalTime(),
                    IsTwoFactorEnabled = user.IsTwoFactorEnabled
                };
            });

            if (!string.IsNullOrWhiteSpace(status))
            {
                items = items.Where(item => item.Status == status);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                items = items.Where(item =>
                    item.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    item.Username.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    item.Email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (item.MemberNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return items.ToList();
        }

        public async Task<IReadOnlyList<string>> GetAssignableRolesAsync()
        {
            await RequireAdministratorAsync();
            var roles = await context.Roles.AsNoTracking().OrderBy(role => role.Name).Select(role => role.Name).ToListAsync();
            return roles.Where(CanGrant).ToList();
        }

        public async Task<AccountOperationResult> ApproveAsync(int userId, string roleName, string? remarks)
        {
            await RequireAdministratorAsync();
            var user = await LoadAsync(userId);
            if (user == null || ResolveStatus(user) != AccountStatuses.PendingApproval)
            {
                return AccountOperationResult.Failure("This request is no longer pending.");
            }

            var roleResult = await SetRoleAsync(user, roleName);
            if (roleResult != null)
            {
                return roleResult;
            }

            await LinkMemberAsync(user, roleName);
            user.IsActive = true;
            user.AccountStatus = AccountStatuses.Approved;
            user.ApprovedByUserId = authenticationService.CurrentUser!.Id;
            user.ApprovedAt = DateTime.UtcNow;
            user.ApprovalRemarks = Clean(remarks);
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Approved",
                $"Account {user.Username} was approved as {roleName}.",
                authenticationService.CurrentUser.Id);
            await NotifyAsync(
                user,
                "Your library account is approved",
                $"Hello {user.FullName},\n\nYour {ProductBrand.Name} account is approved as {roleName}. You can now sign in with the username {user.Username}.");
            return AccountOperationResult.Success($"{user.FullName} can now sign in as {roleName}.");
        }

        public async Task<AccountOperationResult> RejectAsync(int userId, string reason)
        {
            await RequireAdministratorAsync();
            if (string.IsNullOrWhiteSpace(reason))
            {
                return AccountOperationResult.Failure("Enter the reason for rejecting this request.");
            }

            var user = await LoadAsync(userId);
            if (user == null || ResolveStatus(user) != AccountStatuses.PendingApproval)
            {
                return AccountOperationResult.Failure("This request is no longer pending.");
            }

            user.IsActive = false;
            user.AccountStatus = AccountStatuses.Rejected;
            user.ApprovedByUserId = authenticationService.CurrentUser!.Id;
            user.ApprovedAt = DateTime.UtcNow;
            user.ApprovalRemarks = reason.Trim();
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Rejected",
                $"Account request {user.Username} was rejected.",
                authenticationService.CurrentUser.Id);
            await NotifyAsync(
                user,
                "Your library account request",
                $"Hello {user.FullName},\n\nYour account request was not approved. Reason: {reason.Trim()}");
            return AccountOperationResult.Success($"The request from {user.FullName} was rejected.");
        }

        public async Task<AccountOperationResult> ChangeRoleAsync(int userId, string roleName)
        {
            await RequireAdministratorAsync();
            var (user, problem) = await LoadManageableAsync(userId);
            if (user == null)
            {
                return problem!;
            }

            if (ResolveStatus(user) != AccountStatuses.Approved)
            {
                return AccountOperationResult.Failure("Only an approved account can be given a role.");
            }

            var roleResult = await SetRoleAsync(user, roleName);
            if (roleResult != null)
            {
                return roleResult;
            }

            await LinkMemberAsync(user, roleName);
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Role Changed",
                $"Account {user.Username} is now {roleName}.",
                authenticationService.CurrentUser!.Id);
            return AccountOperationResult.Success($"{user.FullName} is now {roleName}.");
        }

        public async Task<AccountOperationResult> DeactivateAsync(int userId, string reason)
        {
            await RequireAdministratorAsync();
            if (string.IsNullOrWhiteSpace(reason))
            {
                return AccountOperationResult.Failure("Enter the reason for deactivating this account.");
            }

            var (user, problem) = await LoadManageableAsync(userId);
            if (user == null)
            {
                return problem!;
            }

            user.IsActive = false;
            user.AccountStatus = AccountStatuses.Deactivated;
            user.ApprovalRemarks = reason.Trim();
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Deactivated",
                $"Account {user.Username} was deactivated.",
                authenticationService.CurrentUser!.Id);
            return AccountOperationResult.Success($"{user.FullName} can no longer sign in.");
        }

        public async Task<AccountOperationResult> ReactivateAsync(int userId)
        {
            await RequireAdministratorAsync();
            var (user, problem) = await LoadManageableAsync(userId);
            if (user == null)
            {
                return problem!;
            }

            if (ResolveStatus(user) != AccountStatuses.Deactivated || user.UserRoles.Count == 0)
            {
                return AccountOperationResult.Failure("Only a deactivated account that already has a role can be reactivated.");
            }

            user.IsActive = true;
            user.AccountStatus = AccountStatuses.Approved;
            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Account Reactivated",
                $"Account {user.Username} was reactivated.",
                authenticationService.CurrentUser!.Id);

            // An account never comes back with the password that is written in the source code.
            return DbSeeder.HasInitialPassword(user, passwordHasher)
                ? await IssueTemporaryPasswordAsync(userId)
                : AccountOperationResult.Success($"{user.FullName} can sign in again.");
        }

        public async Task<AccountOperationResult> IssueTemporaryPasswordAsync(int userId)
        {
            await RequireAdministratorAsync();
            var (user, problem) = await LoadManageableAsync(userId);
            if (user == null)
            {
                return problem!;
            }

            if (ResolveStatus(user) != AccountStatuses.Approved)
            {
                return AccountOperationResult.Failure("Only an approved account can be given a temporary password.");
            }

            var password = OneTimeCode.CreateTemporaryPassword();
            user.PasswordHash = passwordHasher.HashPassword(password);
            user.RequiresPasswordChange = true;
            user.PasswordResetTokenHash = null;
            user.PasswordResetTokenExpiresAt = null;
            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Temporary Password Issued",
                $"A temporary password was set for {user.Username}.",
                authenticationService.CurrentUser!.Id);
            return new AccountOperationResult
            {
                Succeeded = true,
                Message = $"Give this temporary password to {user.FullName}. It must be changed at the next sign in.",
                TemporaryPassword = password
            };
        }

        public async Task<AccountOperationResult> DisableTwoFactorAsync(int userId)
        {
            await RequireAdministratorAsync();
            var (user, problem) = await LoadManageableAsync(userId);
            if (user == null)
            {
                return problem!;
            }

            user.IsTwoFactorEnabled = false;
            user.TwoFactorRecoveryCodes = null;
            user.PendingOtpHash = null;
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "2FA Disabled By Administrator",
                $"Two factor authentication was turned off for {user.Username}.",
                authenticationService.CurrentUser!.Id);
            return AccountOperationResult.Success($"Two factor authentication is off for {user.FullName}.");
        }

        // ==========================================
        // HELPERS
        // ==========================================
        private async Task RequireAdministratorAsync()
        {
            var current = authenticationService.CurrentUser;
            if (current == null ||
                !await authenticationService.VerifyUserPermissionAsync(current.Id, Permissions.ManageUsers))
            {
                throw new UnauthorizedAccessException("Only an administrator can manage accounts.");
            }
        }

        private bool IsSuperAdmin() =>
            authenticationService.CurrentUser?.UserRoles.Any(item => item.Role?.Name == RoleNames.SuperAdmin) == true;

        private bool CanGrant(string roleName) => !SuperAdminOnlyRoles.Contains(roleName) || IsSuperAdmin();

        private Task<User?> LoadAsync(int userId) =>
            context.Users
                .Include(user => user.UserRoles)
                .ThenInclude(userRole => userRole.Role)
                .FirstOrDefaultAsync(user => user.Id == userId);

        private async Task<(User? User, AccountOperationResult? Problem)> LoadManageableAsync(int userId)
        {
            var user = await LoadAsync(userId);
            if (user == null)
            {
                return (null, AccountOperationResult.Failure("The account was not found."));
            }

            if (user.Id == authenticationService.CurrentUser!.Id)
            {
                return (null, AccountOperationResult.Failure("You cannot change your own account here."));
            }

            return user.UserRoles.All(item => CanGrant(item.Role.Name))
                ? (user, null)
                : (null, AccountOperationResult.Failure("Only a Super Admin can change an administrator account."));
        }

        private async Task<AccountOperationResult?> SetRoleAsync(User user, string roleName)
        {
            if (!CanGrant(roleName))
            {
                return AccountOperationResult.Failure("Only a Super Admin can grant an administrator role.");
            }

            var role = await context.Roles.FirstOrDefaultAsync(item => item.Name == roleName);
            if (role == null)
            {
                return AccountOperationResult.Failure("Choose a role for this account.");
            }

            context.UserRoles.RemoveRange(user.UserRoles.Where(item => item.RoleId != role.Id));
            if (user.UserRoles.All(item => item.RoleId != role.Id))
            {
                context.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
            }

            return null;
        }

        private async Task LinkMemberAsync(User user, string roleName)
        {
            var number = user.MemberNumber?.Trim();
            if (string.IsNullOrWhiteSpace(number))
            {
                return;
            }

            if (RoleNames.IsStudent(roleName) && user.LinkedStudentId == null)
            {
                user.LinkedStudentId = await context.Students
                    .Where(student => student.RegistrationNumber == number)
                    .Select(student => (int?)student.Id)
                    .FirstOrDefaultAsync();
            }
            else if (RoleNames.IsEmployee(roleName) && user.LinkedFacultyId == null)
            {
                user.LinkedFacultyId = await context.FacultyStaff
                    .Where(member => member.PersonnelNumber.ToLower() == number.ToLower())
                    .Select(member => (int?)member.Id)
                    .FirstOrDefaultAsync();
            }
        }

        private async Task NotifyAsync(User user, string subject, string message)
        {
            if (string.IsNullOrWhiteSpace(user.Email))
            {
                return;
            }

            await notificationService.CreateNotificationAsync(
                new NotificationRecord
                {
                    NotificationType = NotificationType.AccountUpdate,
                    Channel = "Email",
                    RecipientEmail = user.Email,
                    RecipientName = user.FullName,
                    RecipientCode = user.Username,
                    Subject = subject,
                    Message = message
                },
                0,
                authenticationService.CurrentUser?.Id);
        }

        /// <summary>Accounts created before approval existed have no stored status.</summary>
        private static string ResolveStatus(User user) =>
            !string.IsNullOrWhiteSpace(user.AccountStatus) && (user.AccountStatus != AccountStatuses.Approved || user.IsActive)
                ? user.AccountStatus
                : user.IsActive ? AccountStatuses.Approved : AccountStatuses.Deactivated;

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
