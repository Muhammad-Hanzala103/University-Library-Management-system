using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;

namespace KicsitLibrary.Services.Authentication
{
    /// <summary>
    /// Owns the signed in session. CurrentUser is only assigned after the password, the account state and,
    /// where required, the verification code have all been accepted.
    /// </summary>
    public class AuthenticationService : IAuthenticationService, ISignInService
    {
        private const string InvalidCredentialsMessage = "Invalid username or password.";
        private const int DefaultMaxFailedLogins = 5;
        private const int DefaultLockoutMinutes = 15;
        private const int DefaultOtpMinutes = 5;
        private const int DefaultOtpAttempts = 3;
        private const int DefaultOtpCooldownSeconds = 60;
        private const int ResetMinutes = 15;
        private const int MaxResetAttempts = 5;
        private const int ResetCooldownSeconds = 60;

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IPasswordHasher _passwordHasher;
        private int? _pendingTwoFactorUserId;

        public User? CurrentUser { get; private set; }

        public AuthenticationService(
            IServiceScopeFactory scopeFactory,
            IPasswordHasher passwordHasher)
        {
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        }

        // ==========================================
        // SIGN IN
        // ==========================================
        public async Task<User?> LoginAsync(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                return null;

            var result = await SignInAsync(username, password);
            return result.Succeeded
                ? result.User
                : throw new UnauthorizedAccessException(result.Message);
        }

        public async Task<SignInResult> SignInAsync(string usernameOrEmail, string password)
        {
            _pendingTwoFactorUserId = null;
            if (string.IsNullOrWhiteSpace(usernameOrEmail) || string.IsNullOrWhiteSpace(password))
            {
                return Result(SignInStatus.InvalidCredentials, "Enter your username and password.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var identifier = usernameOrEmail.Trim();

            var user = await FindUserAsync(context, identifier);
            if (user == null)
            {
                await log.LogActivityAsync("Login Failed", "Sign in was rejected: unknown username.");
                return Result(SignInStatus.InvalidCredentials, InvalidCredentialsMessage);
            }

            if (user.LockoutEndsAt > DateTime.UtcNow)
            {
                await log.LogActivityAsync("Login Failed", "Sign in was rejected: account is temporarily locked.", user.Id);
                return Result(SignInStatus.LockedOut, LockoutMessage(user.LockoutEndsAt.Value));
            }

            if (!_passwordHasher.VerifyPassword(password, user.PasswordHash))
            {
                return await RejectPasswordAsync(context, log, user);
            }

            // Account state is only disclosed to someone who knows the password.
            var stateProblem = DescribeStateProblem(user);
            if (stateProblem != null)
            {
                await log.LogActivityAsync("Login Failed", $"Sign in was rejected: {stateProblem.Status}.", user.Id);
                return stateProblem;
            }

            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
            await context.SaveChangesAsync();
            return await ContinueAfterIdentityVerifiedAsync(scope.ServiceProvider, context, log, user);
        }

        public async Task<SignInResult> SignInWithProviderAsync(
            string provider,
            CancellationToken cancellationToken = default)
        {
            _pendingTwoFactorUserId = null;
            using var scope = _scopeFactory.CreateScope();
            var external = scope.ServiceProvider.GetService<IExternalLoginService>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var status = external == null ? null : await external.GetStatusAsync(provider);
            if (external == null || status is not { IsConfigured: true })
            {
                return Result(SignInStatus.NotConfigured, status?.Message ?? $"{provider} sign in is not configured.");
            }

            ExternalIdentity identity;
            try
            {
                identity = await external.AuthenticateAsync(provider, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return Result(SignInStatus.Cancelled, $"{provider} sign in was cancelled.");
            }
            catch (InvalidOperationException ex)
            {
                await log.LogActivityAsync("External Login Failed", $"{provider} sign in did not complete.");
                return Result(SignInStatus.Failed, ex.Message);
            }

            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var user = await FindExternalUserAsync(context, identity, cancellationToken);
            if (user == null)
            {
                await log.LogActivityAsync(
                    "External Login Rejected",
                    $"A {provider} identity does not match an approved library account.");
                return Result(
                    SignInStatus.ExternalAccountRejected,
                    $"This {provider} account is not linked to an approved library account. " +
                    "Create an account request or sign in with your library username.");
            }

            var stateProblem = DescribeStateProblem(user);
            if (stateProblem != null)
            {
                await log.LogActivityAsync("External Login Rejected", $"Account state: {stateProblem.Status}.", user.Id);
                return stateProblem;
            }

            user.ExternalProvider = identity.Provider;
            user.ExternalProviderUserId = identity.Subject;
            await context.SaveChangesAsync(cancellationToken);
            return await ContinueAfterIdentityVerifiedAsync(scope.ServiceProvider, context, log, user);
        }

        public async Task LogoutAsync()
        {
            _pendingTwoFactorUserId = null;
            if (CurrentUser != null)
            {
                using var scope = _scopeFactory.CreateScope();
                var logService = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
                await logService.LogActivityAsync("Logout", $"User {CurrentUser.Username} logged out.", CurrentUser.Id);
                CurrentUser = null;
            }
        }

        private async Task<SignInResult> ContinueAfterIdentityVerifiedAsync(
            IServiceProvider services,
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User user)
        {
            if (!await IsTwoFactorRequiredAsync(context, user))
            {
                return await OpenSessionAsync(services, context, log, user);
            }

            var delivery = await IssueOtpAsync(services, context, user);
            _pendingTwoFactorUserId = user.Id;
            if (!delivery.Succeeded)
            {
                await log.LogActivityAsync("2FA Code Not Delivered", "The verification code could not be emailed.", user.Id);
                return new SignInResult
                {
                    Status = SignInStatus.TwoFactorDeliveryFailed,
                    Message =
                        $"Your password is correct, but the verification code could not be sent. {delivery.Message} " +
                        "Use a recovery code or contact the administrator.",
                    MaskedEmail = MaskEmail(TwoFactorAddress(user))
                };
            }

            return new SignInResult
            {
                Status = SignInStatus.TwoFactorRequired,
                Message = $"A verification code was sent to {MaskEmail(TwoFactorAddress(user))}.",
                MaskedEmail = MaskEmail(TwoFactorAddress(user))
            };
        }

        private async Task<SignInResult> OpenSessionAsync(
            IServiceProvider services,
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User user)
        {
            user.LastLoginAt = DateTime.UtcNow;

            // The first password of a built in account is written in the source code, so it opens the account only once.
            if (DbSeeder.HasInitialPassword(user, _passwordHasher))
            {
                user.RequiresPasswordChange = true;
            }

            await context.SaveChangesAsync();
            CurrentUser = user;
            _pendingTwoFactorUserId = null;
            await log.LogActivityAsync("Login", $"User {user.Username} logged in successfully.", user.Id);
            if (!user.RequiresPasswordChange)
            {
                await CloseUnusedBuiltInAccountsAsync(context, log, user.Id);
            }

            await QueueLoginAlertAsync(services, context, user);
            return new SignInResult { Status = SignInStatus.Succeeded, Message = "Signed in.", User = user };
        }

        /// <summary>
        /// Once the super administrator has a private password, the built in accounts that nobody ever used are
        /// closed. User Management opens them again with a new temporary password.
        /// </summary>
        private async Task CloseUnusedBuiltInAccountsAsync(KicsitLibraryDbContext context, IActivityLogService log, int userId)
        {
            if (!await context.UserRoles.AnyAsync(item => item.UserId == userId && item.Role.Name == RoleNames.SuperAdmin))
            {
                return;
            }

            var names = DbSeeder.BuiltInAccounts.ToList();
            var unused = (await context.Users
                    .Where(item => item.Id != userId && item.IsActive && item.LastLoginAt == null && names.Contains(item.Username))
                    .ToListAsync())
                .Where(item => DbSeeder.HasInitialPassword(item, _passwordHasher))
                .ToList();
            if (unused.Count == 0)
            {
                return;
            }

            foreach (var account in unused)
            {
                account.IsActive = false;
                account.AccountStatus = AccountStatuses.Deactivated;
                account.ApprovalRemarks = "Closed automatically because it was never used and still had its first password.";
            }

            await context.SaveChangesAsync();
            await log.LogActivityAsync(
                "Unused Accounts Closed",
                $"These built in accounts still had their first password: {string.Join(", ", unused.Select(item => item.Username))}.",
                userId);
        }

        private async Task<SignInResult> RejectPasswordAsync(
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User user)
        {
            var maximum = await ReadIntAsync(context, "MaxFailedLoginAttempts", DefaultMaxFailedLogins);
            user.FailedLoginCount++;
            var locked = user.FailedLoginCount >= maximum;
            if (locked)
            {
                var minutes = await ReadIntAsync(context, "LoginLockoutMinutes", DefaultLockoutMinutes);
                user.LockoutEndsAt = DateTime.UtcNow.AddMinutes(minutes);
                user.FailedLoginCount = 0;
            }

            await context.SaveChangesAsync();
            await log.LogActivityAsync(
                locked ? "Account Locked" : "Login Failed",
                locked
                    ? "The account was locked temporarily after repeated wrong passwords."
                    : "Sign in was rejected: wrong password.",
                user.Id);
            return locked
                ? Result(SignInStatus.LockedOut, LockoutMessage(user.LockoutEndsAt!.Value))
                : Result(SignInStatus.InvalidCredentials, InvalidCredentialsMessage);
        }

        private static SignInResult? DescribeStateProblem(User user)
        {
            if (user.IsDeleted || user.AccountStatus == AccountStatuses.Rejected)
            {
                return Result(SignInStatus.Rejected, "This account request was not approved. Contact the administrator.");
            }

            if (user.AccountStatus == AccountStatuses.PendingApproval)
            {
                return Result(
                    SignInStatus.PendingApproval,
                    "Your account is waiting for administrator approval.");
            }

            return user.IsActive
                ? null
                : Result(SignInStatus.Inactive, "Your account is inactive. Contact the administrator.");
        }

        private static async Task QueueLoginAlertAsync(
            IServiceProvider services,
            KicsitLibraryDbContext context,
            User user)
        {
            try
            {
                var notifications = services.GetService<INotificationService>();
                if (notifications == null || string.IsNullOrWhiteSpace(user.Email) ||
                    !await ReadBoolAsync(context, "LoginNotificationsEnabled", false) ||
                    !(await notifications.ValidateEmailSettingsAsync()).IsValid)
                {
                    return;
                }

                await notifications.CreateNotificationAsync(
                    new NotificationRecord
                    {
                        NotificationType = NotificationType.LoginAlert,
                        Channel = "Email",
                        RecipientEmail = user.Email,
                        RecipientName = user.FullName,
                        RecipientCode = user.Username,
                        Subject = "New sign in to your library account",
                        Message =
                            $"Hello {user.FullName},\n\nYour {ProductBrand.Name} account was used to sign in on " +
                            $"{DateTime.Now:dd-MMM-yyyy} at {DateTime.Now:hh:mm tt}.\n\n" +
                            "If this was not you, contact the library administrator immediately."
                    },
                    cooldownHours: 0,
                    userId: user.Id);
            }
            catch (Exception)
            {
                // A failed alert must never block a valid sign in. The delivery error is kept on the record.
            }
        }

        // ==========================================
        // TWO FACTOR AUTHENTICATION
        // ==========================================
        public async Task<SignInResult> CompleteTwoFactorAsync(string code)
        {
            if (_pendingTwoFactorUserId is not { } userId)
            {
                return Result(SignInStatus.InvalidCredentials, "Sign in with your password first.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var user = await context.Users
                .Include(item => item.UserRoles)
                .ThenInclude(item => item.Role)
                .ThenInclude(role => role.RolePermissions)
                .ThenInclude(item => item.Permission)
                .FirstOrDefaultAsync(item => item.Id == userId);
            if (user == null || DescribeStateProblem(user) != null)
            {
                _pendingTwoFactorUserId = null;
                return Result(SignInStatus.Inactive, "Your account is not available. Contact the administrator.");
            }

            var check = await CheckOtpAsync(context, log, user, code);
            if (check == null || await UseRecoveryCodeAsync(context, log, user, code))
            {
                return await OpenSessionAsync(scope.ServiceProvider, context, log, user);
            }

            return Result(SignInStatus.TwoFactorRequired, check);
        }

        public async Task<SignInResult> ResendTwoFactorCodeAsync()
        {
            if (_pendingTwoFactorUserId is not { } userId)
            {
                return Result(SignInStatus.InvalidCredentials, "Sign in with your password first.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var user = await context.Users.FindAsync(userId);
            if (user == null)
            {
                return Result(SignInStatus.Inactive, "Your account is not available. Contact the administrator.");
            }

            var cooldown = await ReadIntAsync(context, "OtpResendCooldownSeconds", DefaultOtpCooldownSeconds);
            var waitSeconds = user.PendingOtpCreatedAt.HasValue
                ? (int)Math.Ceiling(cooldown - (DateTime.UtcNow - user.PendingOtpCreatedAt.Value).TotalSeconds)
                : 0;
            if (waitSeconds > 0)
            {
                return Result(
                    SignInStatus.TwoFactorRequired,
                    $"Please wait {waitSeconds} seconds before asking for another code.");
            }

            var delivery = await IssueOtpAsync(scope.ServiceProvider, context, user);
            return delivery.Succeeded
                ? Result(SignInStatus.TwoFactorRequired, $"A new code was sent to {MaskEmail(TwoFactorAddress(user))}.")
                : Result(SignInStatus.TwoFactorDeliveryFailed, $"The code could not be sent. {delivery.Message}");
        }

        public void CancelTwoFactor() => _pendingTwoFactorUserId = null;

        public async Task<bool> GenerateAndSendOtpAsync(int userId)
        {
            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var user = await context.Users.FindAsync(userId);
            if (user == null || string.IsNullOrWhiteSpace(user.Email) || !user.IsTwoFactorEnabled)
                return false;

            return (await IssueOtpAsync(scope.ServiceProvider, context, user)).Succeeded;
        }

        public async Task<bool> VerifyOtpAsync(int userId, string otp)
        {
            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var user = await context.Users.FindAsync(userId);
            return user != null && await CheckOtpAsync(context, log, user, otp) == null;
        }

        public async Task<AccountOperationResult> BeginTwoFactorSetupAsync()
        {
            if (CurrentUser == null)
            {
                return AccountOperationResult.Failure("Sign in first.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            if (!await ReadBoolAsync(context, "TwoFactorEnabled", true))
            {
                return AccountOperationResult.Failure("Two factor authentication is turned off by the administrator.");
            }

            var user = await context.Users.FindAsync(CurrentUser.Id);
            if (user == null || string.IsNullOrWhiteSpace(TwoFactorAddress(user)))
            {
                return AccountOperationResult.Failure("Your account needs an email address first.");
            }

            var delivery = await IssueOtpAsync(scope.ServiceProvider, context, user);
            return delivery.Succeeded
                ? AccountOperationResult.Success($"A verification code was sent to {MaskEmail(TwoFactorAddress(user))}.")
                : AccountOperationResult.Failure($"The code could not be sent. {delivery.Message}");
        }

        public async Task<AccountOperationResult> ConfirmTwoFactorSetupAsync(string code)
        {
            if (CurrentUser == null)
            {
                return AccountOperationResult.Failure("Sign in first.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var user = await context.Users.FindAsync(CurrentUser.Id);
            if (user == null)
            {
                return AccountOperationResult.Failure("Your account is not available.");
            }

            var problem = await CheckOtpAsync(context, log, user, code);
            if (problem != null)
            {
                return AccountOperationResult.Failure(problem);
            }

            var recoveryCodes = Enumerable.Range(0, 6).Select(_ => OneTimeCode.CreateGrouped(3)).ToList();
            user.IsTwoFactorEnabled = true;
            user.TwoFactorMethod = "Email";
            user.TwoFactorRecoveryCodes = string.Join(
                ';',
                recoveryCodes.Select(item => _passwordHasher.HashPassword(OneTimeCode.Normalize(item))));
            await context.SaveChangesAsync();
            CurrentUser.IsTwoFactorEnabled = true;
            await log.LogActivityAsync("2FA Enabled", "Two factor authentication was enabled.", user.Id);
            return new AccountOperationResult
            {
                Succeeded = true,
                Message = "Two factor authentication is on. Save these recovery codes; each works once.",
                RecoveryCodes = recoveryCodes
            };
        }

        public async Task<AccountOperationResult> DisableTwoFactorAsync(string password)
        {
            if (CurrentUser == null)
            {
                return AccountOperationResult.Failure("Sign in first.");
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var user = await context.Users.FindAsync(CurrentUser.Id);
            if (user == null || !_passwordHasher.VerifyPassword(password, user.PasswordHash))
            {
                return AccountOperationResult.Failure("The password is not correct.");
            }

            user.IsTwoFactorEnabled = false;
            user.TwoFactorRecoveryCodes = null;
            await context.SaveChangesAsync();
            CurrentUser.IsTwoFactorEnabled = false;
            await log.LogActivityAsync("2FA Disabled", "Two factor authentication was disabled by the account owner.", user.Id);
            return AccountOperationResult.Success("Two factor authentication is off.");
        }

        private static async Task<bool> IsTwoFactorRequiredAsync(KicsitLibraryDbContext context, User user)
        {
            if (!await ReadBoolAsync(context, "TwoFactorEnabled", true))
            {
                return false;
            }

            if (user.IsTwoFactorEnabled)
            {
                return true;
            }

            var isAdministrator = user.UserRoles.Any(item =>
                item.Role?.Name is RoleNames.SuperAdmin or RoleNames.Admin);
            return isAdministrator && await ReadBoolAsync(context, "TwoFactorRequiredForAdministrators", false);
        }

        private async Task<NotificationDeliveryResult> IssueOtpAsync(
            IServiceProvider services,
            KicsitLibraryDbContext context,
            User user)
        {
            var code = OneTimeCode.CreateNumeric();
            var minutes = await ReadIntAsync(context, "OtpExpiryMinutes", DefaultOtpMinutes);
            user.PendingOtpHash = _passwordHasher.HashPassword(code);
            user.PendingOtpExpiresAt = DateTime.UtcNow.AddMinutes(minutes);
            user.PendingOtpCreatedAt = DateTime.UtcNow;
            user.PendingOtpAttempts = 0;
            await context.SaveChangesAsync();

            var notifications = services.GetService<INotificationService>();
            if (notifications == null)
            {
                return new NotificationDeliveryResult { Message = "Email delivery is not available." };
            }

            var result = await notifications.SendSensitiveEmailAsync(
                new NotificationRecord
                {
                    NotificationType = NotificationType.TwoFactorOtp,
                    RecipientEmail = TwoFactorAddress(user),
                    RecipientName = user.FullName,
                    RecipientCode = user.Username,
                    Subject = "Your library verification code"
                },
                $"Hello {user.FullName},\n\nYour verification code is {code}\n\n" +
                $"It expires in {minutes} minutes. If you did not try to sign in, change your password.",
                null,
                user.Id);
            if (!result.Succeeded)
            {
                // A code nobody received must not stay valid, and the person may ask again at once.
                user.PendingOtpHash = null;
                user.PendingOtpExpiresAt = null;
                user.PendingOtpCreatedAt = null;
                await context.SaveChangesAsync();
            }

            return result;
        }

        /// <summary>Returns null when the code is accepted, otherwise the message to show.</summary>
        private async Task<string?> CheckOtpAsync(
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User user,
            string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return "Enter your verification code.";
            }

            if (user.PendingOtpHash == null || user.PendingOtpExpiresAt < DateTime.UtcNow)
            {
                await log.LogActivityAsync("2FA Failed", "The verification code was missing or expired.", user.Id);
                return "This code has expired. Request a new code.";
            }

            var maximum = await ReadIntAsync(context, "OtpMaxAttempts", DefaultOtpAttempts);
            if (user.PendingOtpAttempts >= maximum)
            {
                await log.LogActivityAsync("2FA Failed", "Too many wrong verification codes.", user.Id);
                return "Too many wrong attempts. Request a new code.";
            }

            user.PendingOtpAttempts++;
            if (!_passwordHasher.VerifyPassword(OneTimeCode.Normalize(code), user.PendingOtpHash))
            {
                await context.SaveChangesAsync();
                await log.LogActivityAsync("2FA Failed", "A wrong verification code was entered.", user.Id);
                return "The verification code is not correct.";
            }

            user.PendingOtpHash = null;
            user.PendingOtpExpiresAt = null;
            user.PendingOtpAttempts = 0;
            await context.SaveChangesAsync();
            await log.LogActivityAsync("2FA Success", "The verification code was accepted.", user.Id);
            return null;
        }

        private async Task<bool> UseRecoveryCodeAsync(
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User user,
            string code)
        {
            var normalized = OneTimeCode.Normalize(code);
            if (normalized.Length != 12 || string.IsNullOrWhiteSpace(user.TwoFactorRecoveryCodes))
            {
                return false;
            }

            var hashes = user.TwoFactorRecoveryCodes.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            var match = hashes.FirstOrDefault(hash => _passwordHasher.VerifyPassword(normalized, hash));
            if (match == null)
            {
                return false;
            }

            hashes.Remove(match);
            user.TwoFactorRecoveryCodes = string.Join(';', hashes);
            await context.SaveChangesAsync();
            await log.LogActivityAsync("2FA Recovery Code Used", $"{hashes.Count} recovery code(s) remain.", user.Id);
            return true;
        }

        // ==========================================
        // PASSWORDS
        // ==========================================
        public async Task<bool> ChangePasswordAsync(int userId, string oldPassword, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(oldPassword) || string.IsNullOrWhiteSpace(newPassword))
                return false;

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var logService = scope.ServiceProvider.GetRequiredService<IActivityLogService>();

            var user = await context.Users.FindAsync(userId);
            if (user == null || user.IsDeleted || !user.IsActive)
                return false;

            if (!_passwordHasher.VerifyPassword(oldPassword, user.PasswordHash))
            {
                await logService.LogActivityAsync("Change Password Failed", "The current password was not correct.", userId);
                return false;
            }

            ApplyNewPassword(user, newPassword);
            await context.SaveChangesAsync();
            if (CurrentUser?.Id == userId)
            {
                CurrentUser.RequiresPasswordChange = false;
            }

            await logService.LogActivityAsync("Change Password", "User changed password successfully.", userId);
            await CloseUnusedBuiltInAccountsAsync(context, logService, userId);
            return true;
        }

        public async Task<(bool Success, string Message)> RequestPasswordResetAsync(string usernameOrEmail)
        {
            if (string.IsNullOrWhiteSpace(usernameOrEmail))
                return (false, "Please enter your username, email, or phone.");

            var result = await BeginPasswordResetAsync(usernameOrEmail);
            return (true, result.Message);
        }

        public async Task<PasswordResetRequestResult> BeginPasswordResetAsync(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier))
            {
                return new PasswordResetRequestResult { Message = "Enter your username, email or phone number." };
            }

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var notifications = scope.ServiceProvider.GetService<INotificationService>();
            var trimmed = identifier.Trim();
            var isPhone = !trimmed.Contains('@') && LibraryValidator.DigitsOnly(trimmed).Length >= 10 &&
                          LibraryValidator.IsPhoneValid(trimmed);
            var user = isPhone
                ? await FindUserByPhoneAsync(context, trimmed)
                : await FindUserAsync(context, trimmed);
            if (user != null && DescribeStateProblem(user) != null)
            {
                user = null;
            }

            if (isPhone)
            {
                return await BeginPhoneResetAsync(scope.ServiceProvider, context, log, user);
            }

            // The channel status is the same for every caller, so it does not reveal whether an account exists.
            var validation = notifications == null ? null : await notifications.ValidateEmailSettingsAsync();
            if (notifications == null || validation is not { IsValid: true })
            {
                await RecordManualResetRequestAsync(notifications, log, user, "Email is not configured.");
                return new PasswordResetRequestResult
                {
                    Message =
                        "Email is not set up on this installation, so no reset message was sent. " +
                        "If the account exists, the administrator can now see your request and set a temporary password."
                };
            }

            const string sentMessage =
                "If an account matches, a reset message was sent to its email address. The code works for 15 minutes.";
            if (user == null || string.IsNullOrWhiteSpace(user.Email) || IsInResetCooldown(user))
            {
                await log.LogActivityAsync("Password Reset Requested", "No reset message was sent for this request.", user?.Id);
                return new PasswordResetRequestResult { CanEnterCode = true, Message = sentMessage };
            }

            var code = await IssueResetCodeAsync(context, user);
            var link = new PasswordResetLink(user.Username, code).ToString();
            var delivery = await notifications.SendSensitiveEmailAsync(
                new NotificationRecord
                {
                    NotificationType = NotificationType.PasswordReset,
                    RecipientEmail = user.Email,
                    RecipientName = user.FullName,
                    RecipientCode = user.Username,
                    Subject = "Reset your library password"
                },
                $"Hello {user.FullName},\n\nA password reset was requested for your {ProductBrand.Name} account.\n\n" +
                $"Reset code: {code}\n\nOn a computer with {ProductBrand.Name} installed you can also open this link:\n{link}\n\n" +
                $"The code works once and expires in {ResetMinutes} minutes. If you did not ask for this, ignore this message.",
                $"<p>Hello {WebUtility.HtmlEncode(user.FullName)},</p>" +
                $"<p>A password reset was requested for your {ProductBrand.Name} account.</p>" +
                $"<p style=\"font-size:20px\"><strong>{code}</strong></p>" +
                $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Open {ProductBrand.Name} and reset the password</a></p>" +
                $"<p>If your mail program does not open the link, choose Forgot Password in {ProductBrand.Name} and type the code. " +
                $"It works once and expires in {ResetMinutes} minutes.</p>",
                user.Id);
            if (delivery.Succeeded)
            {
                await log.LogActivityAsync("Password Reset Requested", "A reset message was accepted by the mail server.", user.Id);
                return new PasswordResetRequestResult { CanEnterCode = true, Message = sentMessage };
            }

            ClearResetCode(user);
            await context.SaveChangesAsync();
            await RecordManualResetRequestAsync(notifications, log, user, "The mail server did not accept the message.");
            return new PasswordResetRequestResult
            {
                Message =
                    "The reset message could not be delivered by the mail server. " +
                    "The administrator has been asked to help. Please try again later."
            };
        }

        public async Task<bool> ResetPasswordAsync(string usernameOrEmail, string token, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(usernameOrEmail) || string.IsNullOrWhiteSpace(token) ||
                LibraryValidator.GetPasswordProblem(newPassword) != null)
                return false;

            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var log = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
            var identifier = usernameOrEmail.Trim();
            var user = await FindUserAsync(context, identifier) ?? await FindUserByPhoneAsync(context, identifier);
            if (user == null || DescribeStateProblem(user) != null || user.PasswordResetTokenHash == null)
            {
                await log.LogActivityAsync("Password Reset Failed", "No active reset code.", user?.Id);
                return false;
            }

            if (user.PasswordResetTokenUsed || user.PasswordResetTokenExpiresAt < DateTime.UtcNow ||
                user.PasswordResetAttempts >= MaxResetAttempts)
            {
                ClearResetCode(user);
                await context.SaveChangesAsync();
                await log.LogActivityAsync("Password Reset Failed", "The reset code was expired or had too many attempts.", user.Id);
                return false;
            }

            user.PasswordResetAttempts++;
            if (!_passwordHasher.VerifyPassword(OneTimeCode.Normalize(token), user.PasswordResetTokenHash))
            {
                await context.SaveChangesAsync();
                await log.LogActivityAsync("Password Reset Failed", "A wrong reset code was entered.", user.Id);
                return false;
            }

            ApplyNewPassword(user, newPassword);
            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
            await context.SaveChangesAsync();
            await log.LogActivityAsync("Password Reset", "User reset password successfully.", user.Id);
            return true;
        }

        private async Task<PasswordResetRequestResult> BeginPhoneResetAsync(
            IServiceProvider services,
            KicsitLibraryDbContext context,
            IActivityLogService log,
            User? user)
        {
            var sms = services.GetService<ISmsTransport>();
            var notifications = services.GetService<INotificationService>();
            if (sms == null || !await ReadBoolAsync(context, "SmsNotificationEnabled", false))
            {
                await RecordManualResetRequestAsync(notifications, log, user, "SMS is not configured.");
                return new PasswordResetRequestResult
                {
                    Message =
                        "SMS is not available on this installation, so no message was sent. " +
                        "If the account exists, the administrator can now see your request and set a temporary password."
                };
            }

            const string sentMessage = "If an account matches this phone number, a reset code was sent by SMS.";
            if (user == null || IsInResetCooldown(user))
            {
                return new PasswordResetRequestResult { CanEnterCode = true, Message = sentMessage };
            }

            var code = await IssueResetCodeAsync(context, user);
            var result = await sms.SendSmsAsync(
                user.PhoneNumber!,
                $"{ProductBrand.Name} password reset code: {code}. It expires in {ResetMinutes} minutes.");
            if (result.Succeeded)
            {
                await log.LogActivityAsync("Password Reset Requested", "A reset code was accepted by the SMS provider.", user.Id);
                return new PasswordResetRequestResult { CanEnterCode = true, Message = sentMessage };
            }

            ClearResetCode(user);
            await context.SaveChangesAsync();
            await RecordManualResetRequestAsync(notifications, log, user, "The SMS provider did not accept the message.");
            return new PasswordResetRequestResult
            {
                Message = "The SMS could not be delivered. The administrator has been asked to help."
            };
        }

        private async Task<string> IssueResetCodeAsync(KicsitLibraryDbContext context, User user)
        {
            var code = OneTimeCode.CreateGrouped(3);
            user.PasswordResetTokenHash = _passwordHasher.HashPassword(OneTimeCode.Normalize(code));
            user.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(ResetMinutes);
            user.PasswordResetRequestedAt = DateTime.UtcNow;
            user.PasswordResetTokenUsed = false;
            user.PasswordResetAttempts = 0;
            await context.SaveChangesAsync();
            return code;
        }

        private static async Task RecordManualResetRequestAsync(
            INotificationService? notifications,
            IActivityLogService log,
            User? user,
            string reason)
        {
            await log.LogActivityAsync("Password Reset Needs Administrator", reason, user?.Id);
            if (notifications == null || user == null || IsInResetCooldown(user))
            {
                return;
            }

            user.PasswordResetRequestedAt = DateTime.UtcNow;
            await notifications.CreateNotificationAsync(
                new NotificationRecord
                {
                    NotificationType = NotificationType.SystemAlert,
                    Channel = "InApp",
                    RecipientName = "Library Administrator",
                    RecipientCode = "ADMIN",
                    Subject = "Manual password reset requested",
                    Message =
                        $"{user.FullName} ({user.Username}) asked for a password reset. {reason} " +
                        "Verify the person, then set a temporary password in User Management."
                },
                0,
                user.Id);
        }

        private void ApplyNewPassword(User user, string newPassword)
        {
            user.PasswordHash = _passwordHasher.HashPassword(newPassword);
            user.RequiresPasswordChange = false;
            user.UpdatedAt = DateTime.UtcNow;
            ClearResetCode(user);
            user.PasswordResetTokenUsed = true;
        }

        private static void ClearResetCode(User user)
        {
            user.PasswordResetTokenHash = null;
            user.PasswordResetTokenExpiresAt = null;
            user.PasswordResetAttempts = 0;
        }

        private static bool IsInResetCooldown(User user) =>
            user.PasswordResetRequestedAt > DateTime.UtcNow.AddSeconds(-ResetCooldownSeconds);

        // ==========================================
        // PERMISSIONS
        // ==========================================
        public async Task<bool> VerifyUserPermissionAsync(int userId, string permissionCode)
        {
            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            var roles = await context.UserRoles
                .AsNoTracking()
                .Where(item => item.UserId == userId && item.User.IsActive)
                .Select(item => new { item.RoleId, item.Role.Name })
                .ToListAsync();
            if (roles.Any(role => role.Name == RoleNames.SuperAdmin))
                return true;

            var roleIds = roles.Select(role => role.RoleId).ToList();
            return await context.RolePermissions
                .AsNoTracking()
                .AnyAsync(item => roleIds.Contains(item.RoleId) && item.Permission.Code == permissionCode);
        }

        // ==========================================
        // HELPERS
        // ==========================================
        private static async Task<User?> FindUserAsync(KicsitLibraryDbContext context, string identifier)
        {
            var normalized = identifier.Trim().ToLowerInvariant();
            var query = context.Users
                .Include(user => user.UserRoles)
                .ThenInclude(userRole => userRole.Role)
                .ThenInclude(role => role.RolePermissions)
                .ThenInclude(item => item.Permission);
            var byUsername = await query.FirstOrDefaultAsync(user => user.Username.ToLower() == normalized);
            if (byUsername != null || !normalized.Contains('@'))
            {
                return byUsername;
            }

            // An address shared by several accounts is ambiguous and must not pick one of them.
            var byEmail = await query.Where(user => user.Email.ToLower() == normalized).Take(2).ToListAsync();
            return byEmail.Count == 1 ? byEmail[0] : null;
        }

        private static async Task<User?> FindUserByPhoneAsync(KicsitLibraryDbContext context, string phone)
        {
            var digits = LastTenDigits(phone);
            if (digits.Length < 10)
            {
                return null;
            }

            var candidates = await context.Users
                .Where(user => user.PhoneNumber != null && user.PhoneNumber != string.Empty)
                .ToListAsync();
            var matches = candidates.Where(user => LastTenDigits(user.PhoneNumber) == digits).Take(2).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        private static string LastTenDigits(string? value)
        {
            var digits = LibraryValidator.DigitsOnly(value);
            return digits.Length > 10 ? digits[^10..] : digits;
        }

        private static async Task<User?> FindExternalUserAsync(
            KicsitLibraryDbContext context,
            ExternalIdentity identity,
            CancellationToken cancellationToken)
        {
            var query = context.Users
                .Include(user => user.UserRoles)
                .ThenInclude(userRole => userRole.Role)
                .ThenInclude(role => role.RolePermissions)
                .ThenInclude(item => item.Permission);
            var linked = await query.FirstOrDefaultAsync(
                user => user.ExternalProvider == identity.Provider &&
                        user.ExternalProviderUserId == identity.Subject,
                cancellationToken);
            if (linked != null)
            {
                return linked;
            }

            if (!identity.IsEmailVerified || string.IsNullOrWhiteSpace(identity.Email))
            {
                return null;
            }

            var email = identity.Email.Trim().ToLowerInvariant();
            var matches = await query
                .Where(user => user.Email.ToLower() == email && user.ExternalProviderUserId == null)
                .Take(2)
                .ToListAsync(cancellationToken);
            return matches.Count == 1 ? matches[0] : null;
        }

        private static string TwoFactorAddress(User user) =>
            string.IsNullOrWhiteSpace(user.TwoFactorEmail) ? user.Email : user.TwoFactorEmail;

        private static string MaskEmail(string? email)
        {
            var parts = (email ?? string.Empty).Split('@');
            return parts.Length == 2 && parts[0].Length > 0
                ? $"{parts[0][0]}***@{parts[1]}"
                : "your registered email";
        }

        private static string LockoutMessage(DateTime endsAtUtc)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((endsAtUtc - DateTime.UtcNow).TotalMinutes));
            return $"Too many wrong attempts. Try again in {minutes} minute(s).";
        }

        private static SignInResult Result(SignInStatus status, string message) =>
            new() { Status = status, Message = message };

        private static async Task<string?> ReadSettingAsync(KicsitLibraryDbContext context, string key) =>
            await context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Key == key)
                .Select(setting => setting.Value)
                .FirstOrDefaultAsync();

        private static async Task<int> ReadIntAsync(KicsitLibraryDbContext context, string key, int fallback) =>
            int.TryParse(await ReadSettingAsync(context, key), out var value) && value > 0 ? value : fallback;

        private static async Task<bool> ReadBoolAsync(KicsitLibraryDbContext context, string key, bool fallback) =>
            bool.TryParse(await ReadSettingAsync(context, key), out var value) ? value : fallback;
    }
}
