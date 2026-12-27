using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class RestorePreviewViewModel(
    IRestoreService restoreService,
    IAuthenticationService authenticationService) : PageViewModel, IDialogViewModel
{
    public event Action<bool>? CloseRequested;

    [ObservableProperty] private RestorePreviewResult _preview = new();
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _canManageRestore;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _validationPassed;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private string _reason = string.Empty;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private string _confirmationText = string.Empty;
    [ObservableProperty] private bool _createSafetyBackup = true;
    [ObservableProperty] private bool _verifyBeforeRestore = true;
    [ObservableProperty] private bool _verifyAfterRestore = true;
    [ObservableProperty] private bool _isRestoreStaged;

    public bool CanRestore =>
        CanManageRestore &&
        ValidationPassed &&
        !string.IsNullOrWhiteSpace(Reason) &&
        string.Equals(ConfirmationText, "RESTORE", StringComparison.Ordinal) &&
        CreateSafetyBackup &&
        VerifyBeforeRestore;

    partial void OnCreateSafetyBackupChanged(bool value) => RestoreCommand.NotifyCanExecuteChanged();
    partial void OnVerifyBeforeRestoreChanged(bool value) => RestoreCommand.NotifyCanExecuteChanged();

    public Task LoadAsync(string backupFilePath) => RunAsync(async () =>
    {
        var user = authenticationService.CurrentUser;
        var roles = user?.UserRoles
            .Select(item => item.Role?.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        CanManageRestore = user != null &&
            (roles.Contains("Super Admin") ||
             roles.Contains("Admin") ||
             await authenticationService.VerifyUserPermissionAsync(user.Id, "MANAGE_RESTORES"));
        Preview = await restoreService.PreviewRestoreAsync(backupFilePath);
        ValidationPassed = Preview.Succeeded && Preview.IntegrityCheckPassed;
        Report(
            Preview.Succeeded && CanManageRestore,
            Preview.Message,
            Preview.Succeeded
                ? "Your role can view this backup but cannot restore it."
                : Preview.ErrorMessage ?? Preview.Message);
    }, "The backup could not be checked.");

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private Task RestoreAsync() => RunAsync(async () =>
    {
        var user = authenticationService.CurrentUser;
        var result = await restoreService.RestoreFromBackupAsync(new RestoreRequest
        {
            BackupFilePath = Preview.BackupFilePath,
            RequestedByUserId = user?.Id ?? 0,
            RequestedByUserName = user?.FullName ?? string.Empty,
            Reason = Reason,
            CreateSafetyBackup = CreateSafetyBackup,
            VerifyBeforeRestore = VerifyBeforeRestore,
            VerifyAfterRestore = VerifyAfterRestore,
            RequireConfirmationText = true,
            ConfirmationText = ConfirmationText,
            AllowRestoreWhileAppRunning = false
        });
        Report(
            result.Succeeded,
            $"{result.Message} Safety backup: {result.SafetyBackupFilePath}",
            result.ErrorMessage ?? result.Message);
        if (result.Succeeded)
        {
            ValidationPassed = false;
            IsRestoreStaged = true;
        }
    }, "The restore was not prepared.");

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(true);
}
