using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using KicsitLibrary.Services.Authentication;
using KicsitLibrary.Services.Catalog;
using KicsitLibrary.Services.Circulation;
using KicsitLibrary.Services.Consumer;
using KicsitLibrary.Services.Logging;
using KicsitLibrary.Services.Maintenance;
using KicsitLibrary.Services.Notifications;
using KicsitLibrary.Services.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Tests.Infrastructure;

/// <summary>
/// The real services wired like the application, on a temporary database and with a fake mail server.
/// Every scope has its own context, as in the application.
/// </summary>
internal sealed class LibraryServices : IAsyncDisposable
{
    private readonly SqliteTestDatabase _database;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    private LibraryServices(SqliteTestDatabase database)
    {
        _database = database;
        var services = new ServiceCollection();
        services.AddDbContext<KicsitLibraryDbContext>(options => options.UseSqlite(database.ConnectionString));
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<AuthenticationService>();
        services.AddSingleton<IAuthenticationService>(provider => provider.GetRequiredService<AuthenticationService>());
        services.AddSingleton<ISignInService>(provider => provider.GetRequiredService<AuthenticationService>());
        services.AddSingleton(External);
        services.AddSingleton<IExternalLoginService>(External);
        services.AddSingleton<IEmailTransport>(Mail);
        services.AddScoped<IEmailSettingsService, EmailSettingsService>();
        services.AddScoped<IEmailDiagnosticsService, EmailDiagnosticsService>();
        services.AddScoped(typeof(IRepository<>), typeof(KicsitLibrary.Data.Repositories.Repository<>));
        services.AddScoped<IActivityLogService, ActivityLogService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IConsumerService, ConsumerService>();
        services.AddScoped<ICirculationService, CirculationService>();
        services.AddScoped<IReservationService, ReservationService>();
        services.AddScoped<IFineService, FineService>();
        services.AddScoped<IMaintenanceService, MaintenanceService>();
        _provider = services.BuildServiceProvider(validateScopes: true);
        _scope = _provider.CreateAsyncScope();
    }

    public FakeEmailTransport Mail { get; } = new();
    public FakeExternalLogin External { get; } = new();
    public SqliteTestDatabase Database => _database;
    public IAuthenticationService Authentication => Get<IAuthenticationService>();
    public ISignInService SignIn => Get<ISignInService>();

    /// <summary>Reads the current database state without earlier tracked values.</summary>
    public KicsitLibraryDbContext Fresh()
    {
        _database.Context.ChangeTracker.Clear();
        return _database.Context;
    }

    public static async Task<LibraryServices> CreateAsync(bool withEmail = true)
    {
        var database = await SqliteTestDatabase.CreateAsync(seed: true);
        if (withEmail)
        {
            await database.ConfigureValidEmailSettingsAsync();
        }

        return new LibraryServices(database);
    }

    /// <summary>A second page of the application, with its own database context.</summary>
    public AsyncServiceScope NewScope() => _provider.CreateAsyncScope();

    public T Get<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>The first password of a built in account. It is written down only in the seeder.</summary>
    public static string PasswordOf(string username) => DbSeeder.GetInitialPassword(username);

    public async Task LoginAsync(string username = "superadmin") =>
        Assert.NotNull(await Authentication.LoginAsync(username, PasswordOf(username)));

    public async Task SetAsync(string key, string value)
    {
        var context = Fresh();
        (await context.SystemSettings.SingleAsync(item => item.Key == key)).Value = value;
        await context.SaveChangesAsync();
    }

    public async Task<Student> AddStudentAsync(string number, string? email = "member@test.invalid")
    {
        var student = new Student
        {
            Name = $"Student {number}",
            RegistrationNumber = number,
            RollNumber = number,
            Program = "BSCS",
            Department = "Computer Science",
            Batch = "2026",
            Email = email ?? string.Empty
        };
        _database.Context.Students.Add(student);
        await _database.Context.SaveChangesAsync();
        return student;
    }

    public async Task<BookMaster> AddTitleAsync(string title, params string[] accessionNumbers)
    {
        var context = _database.Context;
        var publisher = await context.Publishers.FirstOrDefaultAsync() ?? context.Publishers.Add(new Publisher { Name = "Publisher" }).Entity;
        await context.SaveChangesAsync();
        var book = new BookMaster
        {
            Title = title,
            UniqueTitleNumber = $"T-{Guid.NewGuid():N}",
            PublisherId = publisher.Id,
            CategoryId = await context.Categories.Select(item => item.Id).FirstAsync(),
            DepartmentCategoryId = await context.DepartmentCategories.Select(item => item.Id).FirstAsync(),
            LiteratureCategoryId = await context.LiteratureCategories.Select(item => item.Id).FirstAsync(),
            PurchasePrice = 1000,
            BookCopies = accessionNumbers
                .Select((number, index) => new BookCopy { AccessionNumber = number, CopyNumber = index + 1 })
                .ToList()
        };
        context.BookMasters.Add(book);
        await context.SaveChangesAsync();
        return book;
    }

    /// <summary>The last word that follows a label in the newest email.</summary>
    public string CodeFromLastEmail(string label)
    {
        var body = Mail.Messages[^1].PlainTextBody;
        var start = body.IndexOf(label, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{label}' was not found in the email.");
        return body[(start + label.Length)..].Trim().Split([' ', '\r', '\n'])[0];
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
    }
}

internal sealed class FakeExternalLogin : IExternalLoginService
{
    public ExternalIdentity? Identity { get; set; }

    public Task<ExternalLoginStatus> GetStatusAsync(string provider) =>
        Task.FromResult(new ExternalLoginStatus { Provider = provider, IsConfigured = Identity != null, Message = "Not set up" });

    public Task<ExternalIdentity> AuthenticateAsync(string provider, CancellationToken cancellationToken = default) =>
        Identity == null
            ? throw new InvalidOperationException("Not set up")
            : Task.FromResult(Identity);
}
