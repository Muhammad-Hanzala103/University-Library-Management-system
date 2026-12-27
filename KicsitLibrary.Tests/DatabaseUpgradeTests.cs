using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Data;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

public sealed class DatabaseUpgradeTests
{
    [Fact]
    public async Task OldDatabase_GetsMissingTablesAndColumns_AndKeepsItsData()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(seed: true);
        var hash = await database.Context.Users.Where(item => item.Username == "admin").Select(item => item.PasswordHash).SingleAsync();
        var users = await database.Context.Users.CountAsync();
        database.Context.Authors.Add(new Author { Name = "Kept Author" });
        await database.Context.SaveChangesAsync();
        await ExecuteAsync(
            database,
            "DROP TABLE FinePayments",
            "ALTER TABLE Users DROP COLUMN FailedLoginCount",
            "ALTER TABLE Users DROP COLUMN CNIC",
            "ALTER TABLE VisitRecords DROP COLUMN EntryTime");
        database.Context.ChangeTracker.Clear();

        await DatabaseCompatibilityInitializer.ApplyAsync(database.Context);

        Assert.Equal(0, await database.Context.FinePayments.CountAsync());
        Assert.Equal(users, await database.Context.Users.CountAsync());
        Assert.Equal(hash, (await database.Context.Users.SingleAsync(item => item.Username == "admin")).PasswordHash);
        Assert.True(await database.Context.Authors.AnyAsync(item => item.Name == "Kept Author"));
        Assert.Empty(await database.Context.VisitRecords.ToListAsync());
        Assert.Single(Backups(database));

        // A second start finds nothing to do, so it makes no further copy.
        await DatabaseCompatibilityInitializer.ApplyAsync(database.Context);
        Assert.Single(Backups(database));
    }

    [Fact]
    public async Task NewDatabase_NeedsNoUpgradeCopy()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(seed: true);
        await DatabaseCompatibilityInitializer.ApplyAsync(database.Context);
        Assert.Empty(Backups(database));
    }

    [Fact]
    public async Task OldValues_AreCorrectedWithoutLosingRecords()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var data = await database.AddCirculationDataAsync();
        var issue = await database.AddIssueAsync(data, DateTime.UtcNow.AddDays(-3));
        database.Context.Fines.Add(new Fine
        {
            FineRecordNumber = "FINE-OLD",
            StudentId = data.Student.Id,
            IssueRecordId = issue.Id,
            AccessionNumber = issue.AccessionNumber,
            FineAmount = 30,
            RemainingAmount = 30,
            PaymentStatus = FineStatus.Partial
        });
        await database.Context.SaveChangesAsync();
        await ExecuteAsync(database, "UPDATE BookMasters SET MaterialType = '1'");
        database.Context.ChangeTracker.Clear();

        await DatabaseCompatibilityInitializer.ApplyAsync(database.Context);

        Assert.Equal((MaterialType)1, (await database.Context.BookMasters.SingleAsync()).MaterialType);
        Assert.Equal(FineStatus.Unpaid, (await database.Context.Fines.SingleAsync()).PaymentStatus);
    }

    [Fact]
    public async Task Seeding_DoesNotRestoreAnArchivedBuiltInAccount()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(seed: true);
        var viewer = await database.Context.Users.SingleAsync(item => item.Username == "viewer");
        viewer.IsDeleted = true;
        await database.Context.SaveChangesAsync();

        await DbSeeder.SeedAsync(database.Context, new KicsitLibrary.Services.Authentication.PasswordHasher());

        Assert.False(await database.Context.Users.AnyAsync(item => item.Username == "viewer"));
    }

    [Fact]
    public async Task InitialPasswords_AreRecognizedUntilTheyChange()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(seed: true);
        var hasher = new KicsitLibrary.Services.Authentication.PasswordHasher();
        var admin = await database.Context.Users.SingleAsync(item => item.Username == "admin");

        Assert.True(DbSeeder.HasInitialPassword(admin, hasher));
        admin.PasswordHash = hasher.HashPassword("Library2026");
        Assert.False(DbSeeder.HasInitialPassword(admin, hasher));
    }

    private static string[] Backups(SqliteTestDatabase database)
    {
        var folder = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, SqliteSchemaSynchronizer.BackupFolderName);
        return Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
    }

    private static async Task ExecuteAsync(SqliteTestDatabase database, params string[] commands)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();
        foreach (var text in commands)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = text;
            await command.ExecuteNonQueryAsync();
        }
    }
}
