using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using KicsitLibrary.Core;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Services.Maintenance;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Data;
using KicsitLibrary.Data.Repositories;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Services.Authentication;
using KicsitLibrary.Services.Dashboard;
using KicsitLibrary.Services.Logging;
using KicsitLibrary.Services.Catalog;
using KicsitLibrary.Services.Consumer;
using KicsitLibrary.Services.Circulation;
using KicsitLibrary.Services.Clearance;
using KicsitLibrary.Services.Reservations;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Services.Auditing;
using KicsitLibrary.Services.Import;
using KicsitLibrary.Services.Inventory;
using KicsitLibrary.Services.Backup;
using KicsitLibrary.Services.Restore;
using KicsitLibrary.Services.Notifications;
using KicsitLibrary.Services.Ownership;
using KicsitLibrary.Services.Preferences;
using KicsitLibrary.Services.Documents;
using KicsitLibrary.Services;
using KicsitLibrary.Services.Runtime;
using KicsitLibrary.Desktop.Views;
using KicsitLibrary.Reports.Contracts;
using KicsitLibrary.Reports.Export;
using KicsitLibrary.Reports.Providers;
using KicsitLibrary.Reports.Services;

namespace KicsitLibrary.Desktop
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public static IHost? AppHost { get; private set; }

        private readonly CancellationTokenSource _lifetime = new();
        private readonly FileLoggerProvider _fileLogger = new(GetLogFolder());

        public App()
        {
            DispatcherUnhandledException += (_, e) =>
            {
                Report("Unexpected interface error", e.Exception);
                MessageBox.Show(
                    "Something went wrong and the last action may not have finished. Please check it and try again.\n\n" +
                    $"Details were saved in {_fileLogger.Folder}",
                    ProductBrand.Name,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                e.Handled = true;
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Report("Unobserved background error", e.Exception);
                e.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Report("Fatal error", e.ExceptionObject as Exception);

            // One unambiguous date format in every date picker, whatever the regional settings are.
            var culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            culture.DateTimeFormat.ShortDatePattern = "dd-MMM-yyyy";
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = culture;
            ComboBoxWheel.Register();

            AppHost = Host.CreateDefaultBuilder()
                .ConfigureAppConfiguration((context, config) =>
                {
                    config.SetBasePath(AppContext.BaseDirectory);
                    config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                })
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddProvider(_fileLogger);
                    logging.SetMinimumLevel(LogLevel.Information);
                    logging.AddFilter("Microsoft", LogLevel.Warning);
                    logging.AddFilter("System", LogLevel.Warning);
                })
                .ConfigureServices((context, services) =>
                {
                    var configuration = context.Configuration;
                    var connectionString = configuration.GetConnectionString("DefaultConnection");
                    var dbProvider = configuration.GetValue<string>("SystemSettings:DatabaseProvider") ?? "SqlServer";

                    // Register DB Context Factory dynamically (SQL Server, PostgreSQL, or SQLite)
                    if (dbProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
                    {
                        connectionString = ResolveSqliteConnectionString(connectionString);
                        services.AddDbContextFactory<KicsitLibraryDbContext>(options =>
                            options.UseSqlite(connectionString, b => b.MigrationsAssembly("KicsitLibrary.Data").UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
                    }
                    else if (dbProvider.Equals("Postgres", StringComparison.OrdinalIgnoreCase) || dbProvider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase))
                    {
                        services.AddDbContextFactory<KicsitLibraryDbContext>(options =>
                            options.UseNpgsql(connectionString, b => b.MigrationsAssembly("KicsitLibrary.Data")));
                    }
                    else
                    {
                        services.AddDbContextFactory<KicsitLibraryDbContext>(options =>
                            options.UseSqlServer(connectionString, b => b.MigrationsAssembly("KicsitLibrary.Data")));
                    }

                    // Register scoped DbContext resolved from factory for backwards compatibility
                    services.AddScoped(p => p.GetRequiredService<IDbContextFactory<KicsitLibraryDbContext>>().CreateDbContext());

                    // Register Repositories
                    services.AddScoped(typeof(IRepository<>), typeof(Repository<>));

                    // Register Services
                    services.AddSingleton<IPasswordHasher, PasswordHasher>();
                    services.AddSingleton<INavigationService, NavigationService>();
                    services.AddSingleton<IHintService>(_ => HintService.Current);
                    services.AddScoped<IActivityLogService, ActivityLogService>();
                    services.AddSingleton<AuthenticationService>();
                    services.AddSingleton<IAuthenticationService>(p => p.GetRequiredService<AuthenticationService>());
                    services.AddSingleton<ISignInService>(p => p.GetRequiredService<AuthenticationService>());
                    services.AddScoped<IPermissionService, PermissionService>();
                    services.AddScoped<IAccountService, AccountService>();
                    services.AddScoped<IExternalLoginService, ExternalLoginService>();
                    services.AddSingleton<ISessionService, SessionService>();
                    services.AddSingleton<IUserPromptService, UserPromptService>();
                    services.AddSingleton<ICatalogDialogService, CatalogDialogService>();
                    services.AddSingleton<System.Net.Http.HttpClient>();
                    services.AddScoped<IBookMetadataService, BookMetadataService>();
                    services.AddScoped<IDashboardService, DashboardService>();
                    services.AddScoped<ICatalogService, CatalogService>();
                    services.AddScoped<IImportService, ImportService>();
                    services.AddScoped<IConsumerService, ConsumerService>();
                    services.AddScoped<ICirculationService, CirculationService>();
                    services.AddScoped<IEmailSettingsService, EmailSettingsService>();
                    services.AddSingleton<IEmailTransport, MailKitEmailTransport>();
                    services.AddScoped<IEmailDiagnosticsService, EmailDiagnosticsService>();
                    services.AddScoped<TwilioSmsTransport>();
                    services.AddScoped<InfobipSmsTransport>();
                    services.AddScoped<ISmsTransport, ConfiguredSmsTransport>();
                    services.AddScoped<IAutomaticNotificationQueueService, AutomaticNotificationQueueService>();
                    services.AddHostedService<AutomaticNotificationQueueWorker>();
                    services.AddScoped<INotificationService, NotificationService>();
                    services.AddScoped<IOverdueService, OverdueService>();
                    services.AddSingleton<IOverdueSchedulerService, OverdueSchedulerService>();
                    services.AddSingleton<OverdueSchedulerStartupSignal>();
                    services.AddHostedService<OverdueSchedulerBackgroundService>();
                    services.AddScoped<IRecordDetailsService, RecordDetailsService>();
                    services.AddScoped<IReportDataProvider, CatalogReportDataProvider>();
                    services.AddScoped<IReportDataProvider, UniqueTitlesReportDataProvider>();
                    services.AddScoped<IReportDataProvider, IssuedBooksReportDataProvider>();
                    services.AddScoped<IReportDataProvider, OverdueBooksReportDataProvider>();
                    services.AddScoped<IReportDataProvider, FineReportDataProvider>();
                    services.AddScoped<IReportDataProvider, NotificationReportDataProvider>();
                    services.AddScoped<IReportDataProvider, StudentClearanceReportDataProvider>();
                    services.AddScoped<IReportDataProvider, StudentBorrowingHistoryReportDataProvider>();
                    services.AddScoped<IReportDataProvider, FacultyBorrowingHistoryReportDataProvider>();
                    services.AddScoped<IReportDataProvider, ReservationReportDataProvider>();
                    services.AddScoped<IReportDataProvider, LostDamagedBooksReportDataProvider>();
                    services.AddScoped<IReportDataProvider, DeletedBooksArchiveReportDataProvider>();
                    services.AddScoped<IReportDataProvider, VisitDetailReportDataProvider>();
                    services.AddScoped<IReportDataProvider, AuditReportDataProvider>();
                    services.AddScoped<IReportDataProvider, InventoryReportDataProvider>();
                    services.AddScoped<IReportDataProvider, NewArrivalsReportDataProvider>();
                    services.AddScoped<IReportDataProvider, StockVerificationReportDataProvider>();
                    services.AddScoped<IReportDataProvider, SopDocumentsReportDataProvider>();
                    services.AddScoped<IReportDataProvider, NationalLibraryRatesDocumentsReportDataProvider>();
                    services.AddScoped<IReportExporter, CsvReportExporter>();
                    services.AddScoped<IReportExporter, ExcelReportExporter>();
                    services.AddScoped<IReportExporter, PdfReportExporter>();
                    services.AddScoped<IReportService, ReportService>();
                    services.AddScoped<IReportExportService, ReportExportService>();
                    services.AddScoped<IPageExportService, PageExportService>();
                    services.AddScoped<IClearanceService, ClearanceService>();
                    services.AddScoped<IReservationService, ReservationService>();
                    services.AddScoped<IFineService, FineService>();
                    services.AddScoped<IMaintenanceService, MaintenanceService>();
                    services.AddHostedService<MaintenanceBackgroundService>();
                    services.AddSingleton<IReservationDialogService, ReservationDialogService>();
                    services.AddScoped<IActivityLogBrowserService, ActivityLogBrowserService>();
                    services.AddScoped<IAuditRecordService, AuditRecordService>();
                    services.AddScoped<IInventoryService, InventoryService>();
                    services.AddScoped<IStockVerificationService, StockVerificationService>();
                    services.AddScoped<IBackupService, BackupService>();
                    services.AddScoped<IBackupRetentionService, BackupRetentionService>();
                    services.AddSingleton<IAutomaticBackupSchedulerService, AutomaticBackupSchedulerService>();
                    services.AddSingleton<AutomaticBackupStartupSignal>();
                    services.AddHostedService<AutomaticBackupBackgroundService>();
                    services.AddScoped<IRestoreService, RestoreService>();
                    services.AddSingleton<IRestoreDialogService, RestoreDialogService>();
                    services.AddSingleton<IDatabaseOwnershipService, DatabaseOwnershipService>();
                    services.AddScoped<IRuntimePathService, RuntimePathService>();
                    services.AddScoped<IDatabaseRelocationService, DatabaseRelocationService>();
                    services.AddScoped<IDocumentStorageService, DocumentStorageService>();
                    services.AddScoped<IDocumentService, DocumentService>();
                    services.AddSingleton<IDocumentDialogService, DocumentDialogService>();
                    services.AddScoped<ISettingsManagementService, SettingsManagementService>();

                    // Register Shell Window and ViewModels
                    services.AddSingleton<MainViewModel>();
                    services.AddTransient<LoginViewModel>();
                    services.AddTransient<DashboardViewModel>();
                    services.AddTransient<BookCatalogViewModel>();
                    services.AddTransient<MyAccountViewModel>();
                    services.AddTransient<AuthorViewModel>();
                    services.AddTransient<PublisherViewModel>();
                    services.AddTransient<CategoriesViewModel>();
                    services.AddTransient<RacksViewModel>();
                    services.AddTransient<StudentsManagementViewModel>();
                    services.AddTransient<FacultyStaffManagementViewModel>();
                    services.AddTransient<VisitRecordsViewModel>();
                    services.AddTransient<IssueMaterialViewModel>();
                    services.AddTransient<ReceiveMaterialViewModel>();
                    services.AddTransient<FinesManagementViewModel>();
                    services.AddTransient<OverdueRemindersViewModel>();
                    services.AddTransient<NotificationCenterViewModel>();
                    services.AddTransient<ReportsDashboardViewModel>();
                    services.AddTransient<ClearanceDashboardViewModel>();
                    services.AddTransient<ReservationManagementViewModel>();
                    services.AddTransient<ReservationFormViewModel>();
                    services.AddTransient<ActivityLogsViewModel>();
                    services.AddTransient<AuditRecordsViewModel>();
                    services.AddTransient<InventoryManagementViewModel>();
                    services.AddTransient<ImportViewModel>();
                    services.AddTransient<StockVerificationViewModel>();
                    services.AddTransient<BackupManagementViewModel>();
                    services.AddTransient<RestoreManagementViewModel>();
                    services.AddTransient<RestorePreviewViewModel>();
                    services.AddTransient<DocumentManagementViewModel>();
                    services.AddTransient<DocumentUploadViewModel>();
                    services.AddTransient<DocumentDetailsViewModel>();
                    services.AddTransient<SettingsManagementViewModel>();
                    services.AddTransient<UserManagementViewModel>();
                    services.AddTransient<ForgotPasswordViewModel>();
                    services.AddTransient<ChangePasswordViewModel>();
                    services.AddTransient<CreateAccountViewModel>();
                })
                .Build();
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            ThemeManager.Current.Start();
            base.OnStartup(e);
            PasswordResetLink? resetLink = null;
            foreach (var argument in e.Args)
            {
                if (PasswordResetLink.TryParse(argument, out resetLink))
                {
                    break;
                }
            }

            var logger = AppHost!.Services.GetRequiredService<ILogger<App>>();
            logger.LogInformation("Application started.");
            var splash = new SplashWindow();
            splash.Show();
            try
            {
                // On a slow disk this takes a while. It runs beside the interface so that the loading screen keeps moving.
                if (!await Task.Run(() => PrepareDatabaseAsync(splash, resetLink)))
                {
                    splash.Close();
                    Shutdown();
                    return;
                }

                // Background services start only after the database is ready for them.
                splash.UpdateStatus("Starting background services...");
                AppHost.Services.GetRequiredService<OverdueSchedulerStartupSignal>().MarkReady();
                await Task.Run(() => AppHost.StartAsync());
            }
            catch (Exception ex)
            {
                Report("Startup failed", ex);
                splash.Close();
                MessageBox.Show(
                    $"The library database could not be opened, so the application cannot continue.\n\n{ex.Message}\n\n" +
                    $"Details were saved in {_fileLogger.Folder}",
                    ProductBrand.Name,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(-1);
                return;
            }

            ApplicationActivation.TryRegisterLinkType();
            var session = AppHost.Services.GetRequiredService<ISessionService>();
            _ = ApplicationActivation.ListenAsync(
                link => Dispatcher.InvokeAsync(() => session.OpenPasswordReset(link)),
                _lifetime.Token);
            if (resetLink != null)
            {
                session.OpenPasswordReset(resetLink);
            }

            splash.Close();
            while (await session.SignInAsync())
            {
                AppHost.Services.GetRequiredService<AutomaticBackupStartupSignal>().MarkReady();
                if (!await RunSessionAsync())
                {
                    break;
                }
            }

            Shutdown();
        }

        /// <summary>
        /// Shows a new main window for the signed in user. Returns true after sign out and false when the
        /// window was closed.
        /// </summary>
        private async Task<bool> RunSessionAsync()
        {
            var viewModel = AppHost!.Services.GetRequiredService<MainViewModel>();
            var window = new MainWindow { DataContext = viewModel };
            var closed = new TaskCompletionSource();
            var isSignedOut = false;
            void OnSignedOut()
            {
                isSignedOut = true;
                window.Close();
            }

            window.Closed += (_, _) => closed.TrySetResult();
            viewModel.SignedOut += OnSignedOut;
            try
            {
                MainWindow = window;
                await viewModel.StartSessionAsync();
                window.Show();
                await closed.Task;
                return isSignedOut;
            }
            finally
            {
                viewModel.SignedOut -= OnSignedOut;
            }
        }

        /// <summary>Returns false when another copy of the application is already using the database.</summary>
        private static async Task<bool> PrepareDatabaseAsync(SplashWindow splash, PasswordResetLink? resetLink)
        {
            var services = AppHost!.Services;
            var configuration = services.GetRequiredService<IConfiguration>();
            var provider = configuration.GetValue<string>("SystemSettings:DatabaseProvider") ?? "SqlServer";
            var ownership = services.GetRequiredService<IDatabaseOwnershipService>();
            string? databasePath = null;

            using var scope = services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<KicsitLibraryDbContext>();
            if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                splash.UpdateStatus("Checking the library database...");
                databasePath = Path.GetFullPath(new SqliteConnectionStringBuilder(
                    ResolveSqliteConnectionString(configuration.GetConnectionString("DefaultConnection"))).DataSource);
                if (!File.Exists(databasePath))
                {
                    // Create the tables first, because taking the instance lock writes to the activity log.
                    await context.Database.EnsureCreatedAsync();
                }

                if (!await TakeOwnershipAsync(ownership, databasePath, resetLink))
                {
                    return false;
                }
            }

            splash.UpdateStatus("Updating the library database...");
            await context.Database.EnsureCreatedAsync();
            if (!await context.Database.CanConnectAsync())
            {
                throw new InvalidOperationException("The configured database exists but cannot be opened.");
            }

            async Task UpgradeAsync()
            {
                await DatabaseCompatibilityInitializer.ApplyAsync(context);
                await context.EnsureDatabaseSchemaAsync();
            }

            if (databasePath == null)
            {
                await UpgradeAsync();
            }
            else
            {
                await ownership.RunWithCriticalOperationLockAsync(
                    "Database Compatibility Initialization",
                    databasePath,
                    _ => UpgradeAsync());
            }

            splash.UpdateStatus("Loading settings...");
            await DbSeeder.SeedAsync(context, scope.ServiceProvider.GetRequiredService<IPasswordHasher>());
            if (databasePath != null)
            {
                await PendingRestoreProcessor.ImportResultAsync(context, databasePath);
            }

            var memberLists = await context.SystemSettings.AsNoTracking()
                .Where(setting => setting.Key == "ProgramList" || setting.Key == "DepartmentList")
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value);
            LibraryValidator.UseLists(memberLists.GetValueOrDefault("ProgramList"), memberLists.GetValueOrDefault("DepartmentList"));
            var preferences = await context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Group == "Interface" || setting.Group == "Institute")
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value);
            await splash.Dispatcher.InvokeAsync(() => UiPreferences.Current.Apply(preferences));
            return true;
        }

        /// <summary>Shows a message in front of the loading screen. The start itself runs on another thread.</summary>
        private static void ShowOnStart(string text, string title, MessageBoxButton button, MessageBoxImage image) =>
            Current.Dispatcher.Invoke(() => MessageBox.Show(text, title, button, image));

        private static async Task<bool> TakeOwnershipAsync(
            IDatabaseOwnershipService ownership,
            string databasePath,
            PasswordResetLink? resetLink)
        {
            var instanceLock = await ownership.AcquireApplicationInstanceLockAsync(databasePath);
            var options = await ReadInstanceOptionsAsync(databasePath);
            if (!instanceLock.Succeeded && options.SingleInstance && !options.AllowReadOnlySecondInstance)
            {
                if (resetLink == null || !await ApplicationActivation.TrySendToRunningInstanceAsync(resetLink))
                {
                    ShowOnStart(
                        $"{ProductBrand.Name} is already running on this computer.",
                        ProductBrand.Name,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                return false;
            }

            if (instanceLock.Succeeded)
            {
                if (options.CleanupStaleLocks)
                {
                    await ownership.CleanupStaleLockFilesAsync(true);
                }

                PendingRestoreResult? pendingRestore = null;
                await ownership.RunWithCriticalOperationLockAsync("Apply Pending Restore", databasePath, async _ =>
                {
                    pendingRestore = await PendingRestoreProcessor.ApplyPendingRestoreAsync(databasePath);
                    if (pendingRestore?.Status == "CriticalFailure")
                    {
                        throw new InvalidOperationException(
                            $"Pending database restore and rollback failed: {pendingRestore.ErrorMessage}");
                    }
                });
                if (pendingRestore != null)
                {
                    ShowOnStart(
                        pendingRestore.Succeeded
                            ? "The backup was restored. Sign in with a password from that backup."
                            : $"The backup was not restored and your current data was kept.\n\n{pendingRestore.ErrorMessage}",
                        ProductBrand.Name,
                        MessageBoxButton.OK,
                        pendingRestore.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
            }

            return true;
        }

        private static async Task<(bool SingleInstance, bool AllowReadOnlySecondInstance, bool CleanupStaleLocks)>
            ReadInstanceOptionsAsync(string databasePath)
        {
            var values = new Dictionary<string, bool>();
            try
            {
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                };
                await using var connection = new SqliteConnection(builder.ToString());
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT Key, Value FROM SystemSettings WHERE Key IN " +
                    "('SingleInstanceMode', 'AllowReadOnlySecondInstance', 'CleanupStaleLockFilesOnStartup')";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    if (bool.TryParse(reader.GetString(1), out var value))
                    {
                        values[reader.GetString(0)] = value;
                    }
                }
            }
            catch (SqliteException)
            {
                // A database from a very old build has no settings table yet. The defaults apply.
            }

            return (
                values.GetValueOrDefault("SingleInstanceMode", true),
                values.GetValueOrDefault("AllowReadOnlySecondInstance", false),
                values.GetValueOrDefault("CleanupStaleLockFilesOnStartup", true));
        }

        private static string GetLogFolder() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ProductBrand.Name,
            "Logs");

        private void Report(string title, Exception? exception) =>
            _fileLogger.CreateLogger("Application").LogError(exception, "{Title}", title);

        private static string ResolveSqliteConnectionString(string? connectionString)
            => StartupDatabasePathResolver.ResolveSqliteConnectionString(
                connectionString,
                AppContext.BaseDirectory);

        protected override void OnExit(ExitEventArgs e)
        {
            _lifetime.Cancel();
            if (AppHost != null)
            {
                AppHost.Services.GetRequiredService<ILogger<App>>().LogInformation("Application closed.");

                // The process ends when this method returns, so the shutdown has to finish here. It runs on a
                // pool thread to avoid waiting for the interface thread that is blocked by this call.
                Task.Run(() => AppHost.StopAsync(TimeSpan.FromSeconds(5))).Wait(TimeSpan.FromSeconds(8));
                AppHost.Dispose();
            }

            _fileLogger.Dispose();
            base.OnExit(e);
        }
    }
}
