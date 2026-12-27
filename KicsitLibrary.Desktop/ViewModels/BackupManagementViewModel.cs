using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class BackupManagementViewModel(
    IBackupService backupService,
    IAutomaticBackupSchedulerService automaticBackupSchedulerService,
    IAuthenticationService authenticationService,
    IDatabaseOwnershipService databaseOwnershipService,
    IDatabaseRelocationService databaseRelocationService,
    IUserPromptService promptService,
    IRestoreDialogService restoreDialogService) : PageViewModel, INavigationTarget
{
    public IReadOnlyList<string> StatusOptions { get; } =
        [MemberOptions.Any, "InProgress", "Completed", "CompletedWithWarnings", "Failed"];
    public IReadOnlyList<string> VerificationOptions { get; } =
        [MemberOptions.Any, "Pending", "Passed", "Failed", "NotRequested"];

    [ObservableProperty] private ObservableCollection<BackupHistoryItem> _backupHistory = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(VerifySelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ViewDetailsCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreSelectedCommand))]
    private BackupHistoryItem? _selectedBackup;
    [ObservableProperty] private BackupStatusSummary _summary = new();
    [ObservableProperty] private string _destinationFolder = string.Empty;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private bool _verifyAfterCreation = true;
    [ObservableProperty] private bool _compressBackup;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _selectedStatus = MemberOptions.Any;
    [ObservableProperty] private string _selectedVerificationStatus = MemberOptions.Any;
    [ObservableProperty] private DateTime? _fromDate;
    [ObservableProperty] private DateTime? _toDate;
    [ObservableProperty] private string _createdBy = string.Empty;
    [ObservableProperty] private bool _automaticBackupEnabled;
    [ObservableProperty] private bool _automaticBackupRunOnStartup;
    [ObservableProperty] private string _automaticBackupIntervalHours = "24";
    [ObservableProperty] private string _automaticBackupInitialDelaySeconds = "60";
    [ObservableProperty] private bool _automaticBackupCompress;
    [ObservableProperty] private bool _automaticBackupVerifyAfterCreation = true;
    [ObservableProperty] private string _automaticBackupDestinationFolder = string.Empty;
    [ObservableProperty] private bool _automaticBackupRetentionEnabled;
    [ObservableProperty] private string _automaticBackupRetentionDays = "30";
    [ObservableProperty] private string _automaticBackupMaxHistoryRows = "500";
    [ObservableProperty] private bool _automaticBackupDeletePhysicalFiles;
    [ObservableProperty] private DateTime? _automaticBackupLastRunAt;
    [ObservableProperty] private DateTime? _automaticBackupLastSuccessAt;
    [ObservableProperty] private DateTime? _automaticBackupLastFailureAt;
    [ObservableProperty] private string _automaticBackupNextRun = string.Empty;
    [ObservableProperty] private string _automaticBackupLastMessage = string.Empty;
    [ObservableProperty] private bool _automaticBackupIsRunning;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveSchedulerSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunAutomaticBackupNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyRetentionCommand))]
    private bool _canManageAutomaticBackups;
    [ObservableProperty] private ObservableCollection<BackupRetentionCandidate> _retentionCandidates = [];
    [ObservableProperty] private int _retentionCandidateCount;
    [ObservableProperty] private long _retentionCandidateBytes;
    [ObservableProperty] private bool _applicationInstanceOwned;
    [ObservableProperty] private bool _databaseLockAvailable;
    [ObservableProperty] private bool _backupFolderLockAvailable;
    [ObservableProperty] private bool _restoreLockAvailable;
    [ObservableProperty] private bool _schedulerLockAvailable;
    [ObservableProperty] private int _detectedStaleLockFiles;
    [ObservableProperty] private string _ownershipLastMessage = string.Empty;
    [ObservableProperty] private string _applicationInstanceMessage = string.Empty;
    [ObservableProperty] private string _databaseLockMessage = string.Empty;
    [ObservableProperty] private string _backupFolderLockMessage = string.Empty;
    [ObservableProperty] private string _restoreLockMessage = string.Empty;
    [ObservableProperty] private string _schedulerLockMessage = string.Empty;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanupStaleLockFilesCommand))]
    private bool _canCleanupOwnershipLocks;
    [ObservableProperty] private string _relocationCurrentDatabasePath = string.Empty;
    [ObservableProperty] private string _relocationTargetDatabasePath = string.Empty;
    [ObservableProperty] private string _relocationRuntimeDataRoot = string.Empty;
    [ObservableProperty] private string _relocationRuntimeStorageMode = "Development";
    [ObservableProperty] private bool _relocationUseReleaseDataRoot;
    [ObservableProperty] private bool _relocationTargetExists;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RelocateDatabaseCommand))]
    private bool _relocationCanManage;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RelocateDatabaseCommand))]
    private bool _relocationCanRelocate;
    [ObservableProperty] private string _relocationReason = string.Empty;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RelocateDatabaseCommand))]
    private string _relocationConfirmationText = string.Empty;
    [ObservableProperty] private bool _relocationEnableReleaseDataRootAfterMove = true;
    [ObservableProperty] private string _relocationMessage = string.Empty;
    [ObservableProperty] private ObservableCollection<DatabaseRelocationHistoryItem> _relocationHistory = [];

    public Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

    [RelayCommand]
    public Task RefreshAsync() => RunAsync(LoadAsync, "The backup history could not be loaded.");

    private async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(DestinationFolder))
        {
            var settings = await backupService.GetBackupSettingsAsync();
            DestinationFolder = string.IsNullOrWhiteSpace(settings.DefaultFolder)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    ProductBrand.BackupFolderName)
                : settings.DefaultFolder;
            VerifyAfterCreation = settings.VerifyAfterCreation;
            CompressBackup = settings.CompressionEnabled;
        }

        var selectedId = SelectedBackup?.BackupHistoryId;
        BackupHistory = new ObservableCollection<BackupHistoryItem>(
            await backupService.GetBackupHistoryAsync(new BackupHistoryFilter
            {
                SearchText = SearchText,
                Status = MemberOptions.Selected(SelectedStatus),
                VerificationStatus = MemberOptions.Selected(SelectedVerificationStatus),
                FromDate = FromDate,
                ToDate = ToDate,
                CreatedBy = CreatedBy
            }));
        SelectedBackup = BackupHistory.FirstOrDefault(item => item.BackupHistoryId == selectedId);
        Summary = await backupService.GetBackupStatusSummaryAsync();
        await LoadAutomaticBackupAsync();
        await LoadOwnershipStatusAsync();
        await LoadRelocationStatusAsync();
    }

    [RelayCommand]
    private void ChooseDestinationFolder() =>
        DestinationFolder = ChooseFolder(DestinationFolder) ?? DestinationFolder;

    [RelayCommand]
    private void ChooseAutomaticFolder() =>
        AutomaticBackupDestinationFolder = ChooseFolder(AutomaticBackupDestinationFolder) ?? AutomaticBackupDestinationFolder;

    private static string? ChooseFolder(string current)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the backup folder" };
        if (Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    [RelayCommand]
    private Task CreateBackupAsync() => RunAsync(async () =>
    {
        var result = await backupService.CreateBackupAsync(new BackupRequest
        {
            RequestedByUserId = authenticationService.RequireUserId(),
            RequestedByUserName = authenticationService.CurrentUser!.FullName,
            DestinationFolder = DestinationFolder,
            IncludeTimestamp = true,
            IncludeMetadataFile = true,
            VerifyAfterCreation = VerifyAfterCreation,
            CompressBackup = CompressBackup,
            Reason = Reason
        });
        if (result.Succeeded)
        {
            Reason = string.Empty;
        }

        await LoadAsync();
        Report(result.Succeeded, $"{result.Message} {result.BackupFilePath}", result.ErrorMessage ?? result.Message);
    }, "The backup was not created.");

    private bool HasSelection() => SelectedBackup != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task VerifySelectedAsync() => RunAsync(async () =>
    {
        var result = await backupService.VerifyBackupAsync(
            SelectedBackup!.BackupFilePath,
            SelectedBackup.BackupHistoryId);
        await LoadAsync();
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }, "The backup was not verified.");

    [RelayCommand]
    private Task OpenBackupFolderAsync() => OpenFolderAsync(
        SelectedBackup == null ? DestinationFolder : Path.GetDirectoryName(SelectedBackup.BackupFilePath));

    [RelayCommand]
    private Task OpenAutomaticBackupFolderAsync() => OpenFolderAsync(AutomaticBackupDestinationFolder);

    private Task OpenFolderAsync(string? folder) => RunAsync(async () =>
    {
        var result = await backupService.OpenBackupFolderAsync(folder);
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }, "The folder could not be opened.");

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ViewDetails()
    {
        var item = SelectedBackup!;
        promptService.ShowSlip("Backup Details", new List<SlipLine>
        {
            new("File name", item.BackupFileName),
            new("Status", Labels.Split(item.Status)),
            new("Verification", Labels.Split(item.VerificationStatus)),
            new("Created", item.CreatedAt.ToLocalTime().ToString("dd-MMM-yyyy hh:mm tt")),
            new("Verified", item.VerifiedAt?.ToLocalTime().ToString("dd-MMM-yyyy hh:mm tt") ?? string.Empty),
            new("Created by", item.CreatedBy),
            new("Size", $"{item.BackupSizeBytes / 1024d:N0} KB"),
            new("Reason", item.Reason),
            new("Backup file", item.BackupFilePath),
            new("Compressed file", item.CompressedFilePath),
            new("Checksum (SHA 256)", item.ChecksumSha256),
            new("Problem", item.ErrorMessage)
        }.Where(line => !string.IsNullOrWhiteSpace(line.Value)).ToList());
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RestoreSelectedAsync() =>
        restoreDialogService.ShowRestorePreviewAsync(SelectedBackup!.BackupFilePath);

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        SearchText = CreatedBy = string.Empty;
        SelectedStatus = SelectedVerificationStatus = MemberOptions.Any;
        FromDate = ToDate = null;
        return RefreshAsync();
    }

    // ==========================================
    // AUTOMATIC BACKUP
    // ==========================================
    [RelayCommand(CanExecute = nameof(CanManageAutomaticBackups))]
    private Task SaveSchedulerSettingsAsync() => RunAsync(async () =>
    {
        ApplyAutomaticSettings(
            await automaticBackupSchedulerService.UpdateSchedulerSettingsAsync(CreateAutomaticSettings()));
        await LoadAutomaticStatusAsync();
        StatusMessage = "The automatic backup settings were saved.";
    }, "The settings were not saved.");

    [RelayCommand(CanExecute = nameof(CanManageAutomaticBackups))]
    private Task RunAutomaticBackupNowAsync() => RunAsync(async () =>
    {
        var result = await automaticBackupSchedulerService.RunBackupNowAsync();
        await LoadAsync();
        Report(result.Succeeded, $"{result.Message} {result.BackupFilePath}", result.ErrorMessage ?? result.Message);
    }, "The backup was not created.");

    [RelayCommand]
    private Task PreviewRetentionAsync() => RunAsync(LoadRetentionAsync, "The old backups could not be listed.");

    private async Task LoadRetentionAsync()
    {
        var result = await automaticBackupSchedulerService.PreviewRetentionAsync();
        RetentionCandidates = new ObservableCollection<BackupRetentionCandidate>(result.Candidates);
        RetentionCandidateCount = result.CandidateCount;
        RetentionCandidateBytes = result.TotalSizeBytes;
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }

    [RelayCommand(CanExecute = nameof(CanManageAutomaticBackups))]
    private async Task ApplyRetentionAsync()
    {
        if (!AutomaticBackupRetentionEnabled)
        {
            Report(false, "Turn on the clean up of old backups and save the settings first.");
            return;
        }

        await PreviewRetentionAsync();
        if (ErrorMessage.Length > 0 || RetentionCandidateCount == 0)
        {
            return;
        }

        var files = AutomaticBackupDeletePhysicalFiles
            ? $"The files ({RetentionCandidateBytes / 1024d:N0} KB) are deleted permanently. The live database, safety copies and files outside the backup folder stay protected."
            : "The files stay on the disk.";
        if (!promptService.Confirm(
                "Clean up old backups",
                $"{RetentionCandidateCount} old backup record(s) will be archived. {files}",
                "Clean up",
                isDangerous: true))
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = await automaticBackupSchedulerService.ApplyRetentionAsync();
            await LoadAsync();
            await LoadRetentionAsync();
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The old backups were not cleaned up.");
    }

    // ==========================================
    // LOCKS AND DATABASE LOCATION
    // ==========================================
    [RelayCommand]
    private Task RefreshOwnershipStatusAsync() =>
        RunAsync(LoadOwnershipStatusAsync, "The lock status could not be read.");

    [RelayCommand(CanExecute = nameof(CanCleanupOwnershipLocks))]
    private Task CleanupStaleLockFilesAsync() => RunAsync(async () =>
    {
        var cleaned = await databaseOwnershipService.CleanupStaleLockFilesAsync();
        await LoadOwnershipStatusAsync();
        StatusMessage = $"{cleaned} old lock file(s) were removed.";
    }, "The old lock files were not removed.");

    [RelayCommand]
    private Task PreviewDatabaseRelocationAsync() => RunAsync(async () =>
    {
        var preview = await databaseRelocationService.PreviewRelocationAsync();
        ApplyRelocationPreview(preview);
        RelocationMessage = string.Join(" ", preview.BlockingReasons.Prepend(preview.Message));
    }, "The new location could not be checked.");

    private bool CanRelocate() =>
        RelocationCanManage && RelocationCanRelocate &&
        string.Equals(RelocationConfirmationText, "RELOCATE", StringComparison.Ordinal);

    [RelayCommand(CanExecute = nameof(CanRelocate))]
    private Task RelocateDatabaseAsync() => RunAsync(async () =>
    {
        var result = await databaseRelocationService.RelocateDatabaseAsync(
            new DatabaseRelocationRequest
            {
                RequestedByUserId = authenticationService.RequireUserId(),
                RequestedByUserName = authenticationService.CurrentUser!.FullName,
                Reason = RelocationReason,
                SourceDatabasePath = RelocationCurrentDatabasePath,
                TargetDatabasePath = RelocationTargetDatabasePath,
                CreateSafetyBackup = true,
                VerifyBeforeMove = true,
                VerifyAfterMove = true,
                EnableReleaseDataRootAfterMove = RelocationEnableReleaseDataRootAfterMove,
                ConfirmationText = RelocationConfirmationText
            });
        await LoadRelocationStatusAsync();
        RelocationMessage = result.Succeeded ? result.Message : result.ErrorMessage ?? result.Message;
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }, "The database was not copied.");

    private async Task LoadAutomaticBackupAsync()
    {
        var settings =
            await automaticBackupSchedulerService.GetSchedulerSettingsAsync();
        ApplyAutomaticSettings(settings);
        await LoadAutomaticStatusAsync();
    }

    private async Task LoadAutomaticStatusAsync()
    {
        var status =
            await automaticBackupSchedulerService.GetSchedulerStatusAsync();
        AutomaticBackupLastRunAt = status.LastRunAt?.ToLocalTime();
        AutomaticBackupLastSuccessAt = status.LastSuccessAt?.ToLocalTime();
        AutomaticBackupNextRun = !status.Enabled
            ? "Turned off"
            : status.LastRunAt?.ToLocalTime().AddHours(status.IntervalHours).ToString("dd-MMM-yyyy hh:mm tt") ?? "Soon after the next start";
        AutomaticBackupLastFailureAt = status.LastFailureAt?.ToLocalTime();
        AutomaticBackupLastMessage = status.LastMessage;
        AutomaticBackupIsRunning = status.IsRunning;
        CanManageAutomaticBackups = status.CanManage;
    }

    private async Task LoadOwnershipStatusAsync()
    {
        var health = await databaseOwnershipService.GetOwnershipHealthAsync();
        ApplicationInstanceOwned = health.ApplicationInstanceOwned;
        DatabaseLockAvailable = health.DatabaseLockAvailable;
        BackupFolderLockAvailable = health.BackupFolderLockAvailable;
        RestoreLockAvailable = health.RestoreLockAvailable;
        SchedulerLockAvailable = health.SchedulerLockAvailable;
        DetectedStaleLockFiles = health.DetectedStaleLockFiles;
        OwnershipLastMessage = string.IsNullOrWhiteSpace(health.LastOwnershipMessage)
            ? health.Message
            : health.LastOwnershipMessage;
        ApplicationInstanceMessage = health.ApplicationInstanceMessage;
        DatabaseLockMessage = health.DatabaseLockMessage;
        BackupFolderLockMessage = health.BackupFolderLockMessage;
        RestoreLockMessage = health.RestoreLockMessage;
        SchedulerLockMessage = health.SchedulerLockMessage;
        CanCleanupOwnershipLocks = CanCurrentUserCleanupOwnershipLocks();
    }

    private async Task LoadRelocationStatusAsync()
    {
        var status = await databaseRelocationService.GetRelocationStatusAsync();
        RelocationCurrentDatabasePath = status.CurrentDatabasePath;
        RelocationTargetDatabasePath = status.TargetDatabasePath;
        RelocationRuntimeDataRoot = status.RuntimeDataRoot;
        RelocationRuntimeStorageMode = status.RuntimeStorageMode;
        RelocationUseReleaseDataRoot = status.UseReleaseDataRoot;
        RelocationCanManage = status.CanManage;
        RelocationMessage = status.LastMessage;
        RelocationHistory = new ObservableCollection<DatabaseRelocationHistoryItem>(
            await databaseRelocationService.GetRelocationHistoryAsync());
        var preview = await databaseRelocationService.ValidateRelocationTargetAsync(
            RelocationTargetDatabasePath);
        ApplyRelocationPreview(preview);
    }

    private void ApplyRelocationPreview(DatabaseRelocationPreview preview)
    {
        RelocationCurrentDatabasePath = preview.CurrentDatabasePath;
        RelocationTargetDatabasePath = preview.TargetDatabasePath;
        RelocationTargetExists = preview.TargetExists;
        RelocationCanRelocate = preview.CanRelocate;
    }

    private bool CanCurrentUserCleanupOwnershipLocks()
    {
        var user = authenticationService.CurrentUser;
        return user?.UserRoles.Any(userRole =>
            userRole.Role.Name is "Super Admin" or "Admin" ||
            userRole.Role.RolePermissions.Any(rolePermission =>
                rolePermission.Permission.Code == "MANAGE_OWNERSHIP_STATUS")) == true;
    }

    private AutomaticBackupSchedulerSettings CreateAutomaticSettings() =>
        new()
        {
            Enabled = AutomaticBackupEnabled,
            RunOnStartup = AutomaticBackupRunOnStartup,
            IntervalHours = ReadNumber(AutomaticBackupIntervalHours, "Interval"),
            InitialDelaySeconds = ReadNumber(AutomaticBackupInitialDelaySeconds, "Start delay"),
            Compress = AutomaticBackupCompress,
            VerifyAfterCreation =
                AutomaticBackupVerifyAfterCreation,
            DestinationFolder =
                AutomaticBackupDestinationFolder,
            RetentionEnabled =
                AutomaticBackupRetentionEnabled,
            RetentionDays = ReadNumber(AutomaticBackupRetentionDays, "Days to keep"),
            MaxHistoryRows = ReadNumber(AutomaticBackupMaxHistoryRows, "Records to keep"),
            DeletePhysicalFiles =
                AutomaticBackupDeletePhysicalFiles
        };

    private static int ReadNumber(string text, string label) =>
        int.TryParse(text, out var value) && value >= 0
            ? value
            : throw new InvalidOperationException($"{label}: enter a whole number.");

    private void ApplyAutomaticSettings(
        AutomaticBackupSchedulerSettings settings)
    {
        AutomaticBackupEnabled = settings.Enabled;
        AutomaticBackupRunOnStartup = settings.RunOnStartup;
        AutomaticBackupIntervalHours = settings.IntervalHours.ToString();
        AutomaticBackupInitialDelaySeconds =
            settings.InitialDelaySeconds.ToString();
        AutomaticBackupCompress = settings.Compress;
        AutomaticBackupVerifyAfterCreation =
            settings.VerifyAfterCreation;
        AutomaticBackupDestinationFolder =
            settings.DestinationFolder;
        AutomaticBackupRetentionEnabled =
            settings.RetentionEnabled;
        AutomaticBackupRetentionDays =
            settings.RetentionDays.ToString();
        AutomaticBackupMaxHistoryRows =
            settings.MaxHistoryRows.ToString();
        AutomaticBackupDeletePhysicalFiles =
            settings.DeletePhysicalFiles;
    }
}
