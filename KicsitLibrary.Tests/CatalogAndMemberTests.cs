using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Services.Catalog;
using KicsitLibrary.Services.Consumer;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

public sealed class CatalogAndMemberTests
{
    [Fact]
    public async Task Search_FindsByTitleAccessionAndType_AndPagesTheResult()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        for (var index = 1; index <= 30; index++)
        {
            await library.AddTitleAsync($"Title {index:D2}", $"ACC-{index:D2}");
        }

        var journal = await library.Database.Context.BookMasters.FirstAsync(item => item.Title == "Title 05");
        journal.MaterialType = MaterialType.Journal;
        await library.Database.Context.SaveChangesAsync();
        var catalog = library.Get<ICatalogService>();

        var second = await catalog.SearchCatalogAsync(new CatalogSearch { Page = 2, PageSize = 25 });
        Assert.Equal((30, 2, 5), (second.TotalCount, second.PageCount, second.Items.Count));
        Assert.Equal("Title 26", second.Items[0].Title);
        Assert.Equal("Title 07", Assert.Single((await catalog.SearchCatalogAsync(new CatalogSearch { Text = "acc-07" })).Items).Title);
        Assert.Equal("Title 05", Assert.Single((await catalog.SearchCatalogAsync(new CatalogSearch { MaterialType = MaterialType.Journal })).Items).Title);
    }

    [Fact]
    public async Task AvailableOnly_LooksAtThePhysicalCopies()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.AddTitleAsync("On the shelf", "ACC-1");
        var lent = await library.AddTitleAsync("Lent out", "ACC-2");
        lent.BookCopies.Single().AvailabilityStatus = BookStatus.Issued;
        await library.Database.Context.SaveChangesAsync();

        var page = await library.Get<ICatalogService>().SearchCatalogAsync(new CatalogSearch { AvailableOnly = true });

        Assert.Equal("On the shelf", Assert.Single(page.Items).Title);
    }

    [Fact]
    public async Task Archive_IsRefusedWhileACopyIsOnLoan()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var data = await database.AddCirculationDataAsync();
        await database.AddIssueAsync(data, DateTime.UtcNow.AddDays(5));
        database.Context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new CatalogService(database.Context).DeleteBookAsync(data.Book.Id, "Reason", data.User.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ConsumerService(database.Context).DeleteStudentAsync(data.Student.Id, "Reason", data.User.Id));
    }

    [Fact]
    public async Task Update_WorksWithARecordReadWithoutTracking_AfterItWasAddedInTheSameContext()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var catalog = new CatalogService(database.Context);
        await catalog.AddAuthorAsync(new Author { Name = "First Name" });
        var listed = await database.Context.Authors.AsNoTracking().SingleAsync();
        listed.Name = "Second Name";

        await catalog.UpdateAuthorAsync(listed);

        Assert.Equal("Second Name", await database.Context.Authors.AsNoTracking().Select(item => item.Name).SingleAsync());
    }

    [Fact]
    public async Task Members_RejectInvalidOrDuplicateContactData()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.LoginAsync("librarian");
        var consumers = library.Get<IConsumerService>();
        Student Create(string number) => new()
        {
            Name = "Member",
            RegistrationNumber = number,
            RollNumber = "1",
            Program = "BSCS",
            Department = "Computer Science",
            Batch = "2026",
            CNIC = "37301-1234567-1",
            Email = "member@test.invalid"
        };

        await consumers.AddStudentAsync(Create("232201001"));
        await Assert.ThrowsAnyAsync<Exception>(() => consumers.AddStudentAsync(Create("232201001")));
        await Assert.ThrowsAnyAsync<Exception>(() => consumers.AddStudentAsync(Create("ABC")));
        var badEmail = Create("232201002");
        badEmail.CNIC = null;
        badEmail.Email = "not an address";
        await Assert.ThrowsAnyAsync<Exception>(() => consumers.AddStudentAsync(badEmail));
        Assert.Equal(1, await library.Fresh().Students.CountAsync());
    }
}
