using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Reports.Providers;
using KicsitLibrary.Services.Dashboard;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

/// <summary>Rules that the librarian of the institute asked for.</summary>
public sealed class LibrarianRequirementTests
{
    private static async Task<LibraryServices> StartAsync(string user = "librarian")
    {
        var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.LoginAsync(user);
        return library;
    }

    private static FacultyStaff Faculty(string number, FacultyType type, string? cnic = null) => new()
    {
        PersonnelNumber = number,
        Name = "Member",
        FacultyType = type,
        Department = "Computer Science",
        Designation = "Lecturer",
        CNIC = cnic
    };

    private static int DaysUntil(IssueRecord issue) =>
        (DateTime.SpecifyKind(issue.ExpectedReturnDate, DateTimeKind.Utc).ToLocalTime().Date - DateTime.Today).Days;

    // ------------------------------------------------------------ circulation
    [Fact]
    public async Task LoanPeriod_IsTwoWeeksForStudentsAndAMonthForFaculty()
    {
        await using var library = await StartAsync();
        var student = await library.AddStudentAsync("232201001");
        var teacher = Faculty("P-10", FacultyType.PermanentFaculty);
        await library.Get<IConsumerService>().AddFacultyStaffAsync(teacher);
        await library.AddTitleAsync("Networks", "1", "2", "3", "4");
        var circulation = library.Get<ICirculationService>();

        Assert.Equal(14, DaysUntil(await circulation.IssueBookAsync("1", student.Id, MemberType.Student, 1)));
        Assert.Equal(30, DaysUntil(await circulation.IssueBookAsync("2", teacher.Id, MemberType.FacultyStaff, 1)));
        Assert.Equal(5, DaysUntil(await circulation.IssueBookAsync("3", student.Id, MemberType.Student, 1, DateTime.Today.AddDays(5))));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            circulation.IssueBookAsync("4", student.Id, MemberType.Student, 1, DateTime.Today.AddDays(-1)));
    }

    [Fact]
    public async Task VisitingFaculty_IsRegisteredAndFoundByCnic()
    {
        await using var library = await StartAsync();
        var members = library.Get<IConsumerService>();
        var visiting = Faculty(string.Empty, FacultyType.VisitingFaculty, "37301-1234567-1");
        await members.AddFacultyStaffAsync(visiting);

        Assert.Equal("37301-1234567-1", visiting.PersonnelNumber);
        var found = await library.Get<ICirculationService>().GetMemberDetailsAsync("3730112345671", MemberType.FacultyStaff);
        Assert.Equal(visiting.Id, Assert.IsType<FacultyStaff>(found).Id);

        await Assert.ThrowsAsync<ArgumentException>(() => members.AddFacultyStaffAsync(Faculty(string.Empty, FacultyType.VisitingFaculty)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            members.AddFacultyStaffAsync(Faculty(string.Empty, FacultyType.PermanentFaculty, "37301-1234567-2")));
    }

    // ------------------------------------------------------------ student status
    [Fact]
    public async Task FrozenStudent_CannotBorrowAndKeepsTheSemester()
    {
        await using var library = await StartAsync();
        var members = library.Get<IConsumerService>();
        await library.AddTitleAsync("Compilers", "1");
        var ids = new List<int>();
        foreach (var (number, program, semester) in new[]
                 {
                     ("1", "BSCS", "2nd"), ("2", "BSCS", "2nd"), ("3", "BSCS", "8th"), ("4", "MSCS", "4th"), ("5", "BSCS", ""), ("6", "BSCS", "Semester 3")
                 })
        {
            var added = await library.AddStudentAsync(number, null);
            var student = (await members.GetStudentByIdAsync(added.Id))!;
            student.Program = program;
            student.Semester = semester;
            if (number == "2")
            {
                student.SetAccountState(StudentStates.Frozen);
            }

            await members.UpdateStudentAsync(student);
            ids.Add(added.Id);
        }

        var frozen = await library.Fresh().Students.SingleAsync(item => item.Id == ids[1]);
        Assert.Equal(StudentStates.Frozen, frozen.AccountState);
        Assert.NotNull(frozen.StatusChangedAt);
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            library.Get<ICirculationService>().IssueBookAsync("1", ids[1], MemberType.Student, 1));
        Assert.Contains("Frozen since", blocked.Message);

        var plan = await members.PromoteSemestersAsync(1, checkOnly: true);
        Assert.Equal(new SemesterPromotion(2, 1, 2, 0, 1, null), plan);
        Assert.Equal("2nd", (await library.Fresh().Students.SingleAsync(item => item.Id == ids[0])).Semester);

        await members.PromoteSemestersAsync(1, checkOnly: false);
        var semesters = await library.Fresh().Students.OrderBy(item => item.Id).Select(item => item.Semester).ToListAsync();
        Assert.Equal(["3rd", "2nd", "8th", "4th", "", "4th"], semesters);
        Assert.NotNull((await members.PromoteSemestersAsync(1, checkOnly: true)).PreviousPromotion);
    }

    [Fact]
    public async Task MemberSearch_IgnoresUpperAndLowerCase()
    {
        await using var library = await StartAsync();
        await library.AddStudentAsync("77", "Student@Example.com");
        var members = library.Get<IConsumerService>();

        Assert.Single(await members.SearchStudentsAsync("STUDENT 77", null, null, null, null, null));
        Assert.True(await members.IsStudentEmailDuplicateAsync("student@example.COM"));
    }

    // ------------------------------------------------------------ catalog
    [Fact]
    public async Task AccessionNumbers_ContinueAsPlainNumbers()
    {
        await using var library = await StartAsync();
        var catalog = library.Get<ICatalogService>();
        Assert.Equal("0001", await catalog.AutoGenerateAccessionNumberAsync());

        await library.AddTitleAsync("Old", "4050", "KICSIT-AC-00012", "9780131103627");
        Assert.Equal("4051", await catalog.AutoGenerateAccessionNumberAsync());
        await library.AddTitleAsync("Earlier numbers", "KICSIT-AC-05000");
        Assert.Equal("5001", await catalog.AutoGenerateAccessionNumberAsync());
    }

    [Fact]
    public async Task Racks_AreCreatedInOneStepAndOncePerLibrary()
    {
        await using var library = await StartAsync();
        var catalog = library.Get<ICatalogService>();

        Assert.Equal(new RackPlanResult(5, 20), await catalog.CreateRacksAsync(new RackPlan("Library 1", 1, 5, 4)));
        Assert.Equal(new RackPlanResult(0, 0), await catalog.CreateRacksAsync(new RackPlan("library 1", 1, 5, 4)));
        Assert.Equal(new RackPlanResult(1, 6), await catalog.CreateRacksAsync(new RackPlan("Library 1", 5, 6, 5)));
        Assert.Equal(new RackPlanResult(1, 0), await catalog.CreateRacksAsync(new RackPlan("Library 2", 1, 1, 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.CreateRacksAsync(new RackPlan(null, 5, 1, 4)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.AddRackAsync(new Rack { LibraryName = "Library 1", Name = "1" }));

        var book = await library.AddTitleAsync("Placed");
        await catalog.AddCopyAsync(new BookCopy { AccessionNumber = "1", BookMasterId = book.Id, CopyNumber = 1, LibraryName = "Library 1", RackNumber = "1", ShelfNumber = "A" });
        var racks = await catalog.GetRackSummariesAsync();
        var first = racks.Single(rack => rack is { LibraryName: "Library 1", Name: "1" });
        Assert.Equal(("A, B, C, D", 1), (first.ShelfList, first.CopyCount));

        // The same rack number in the other library is empty and may leave.
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.DeleteRackAsync(first.Id, "Test", 1));
        await catalog.DeleteRackAsync(racks.Single(rack => rack.LibraryName == "Library 2").Id, "Test", 1);
        Assert.Equal(6, (await catalog.GetRackSummariesAsync()).Count);
    }

    [Fact]
    public async Task MergedAuthor_GivesAllTitlesToTheOther()
    {
        await using var library = await StartAsync();
        var catalog = library.Get<ICatalogService>();
        var keep = new Author { Name = "Robert Lafore" };
        var twin = new Author { Name = "R. Lafore" };
        await catalog.AddAuthorAsync(keep);
        await catalog.AddAuthorAsync(twin);
        var both = await library.AddTitleAsync("Both");
        var one = await library.AddTitleAsync("One");
        var context = library.Fresh();
        context.BookAuthors.AddRange(
            new BookAuthor { BookMasterId = both.Id, AuthorId = keep.Id },
            new BookAuthor { BookMasterId = both.Id, AuthorId = twin.Id },
            new BookAuthor { BookMasterId = one.Id, AuthorId = twin.Id });
        await context.SaveChangesAsync();

        Assert.Equal(2, await catalog.MergeAuthorsAsync(twin.Id, keep.Id, 1));

        context = library.Fresh();
        Assert.Equal([(both.Id, keep.Id), (one.Id, keep.Id)],
            (await context.BookAuthors.OrderBy(item => item.BookMasterId).ToListAsync()).Select(item => (item.BookMasterId, item.AuthorId)));
        Assert.Equal("Robert Lafore", (await context.Authors.SingleAsync()).Name);
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.MergeAuthorsAsync(keep.Id, keep.Id, 1));
    }

    [Fact]
    public async Task Category_HasOneParentLevelAndIsFoundThroughIt()
    {
        await using var library = await StartAsync();
        var catalog = library.Get<ICatalogService>();
        var parent = (await catalog.GetAllCategoriesAsync()).First(item => item.Name == "Computer Science");
        var child = new Category { Name = "Programming", ParentCategoryId = parent.Id };
        await catalog.AddCategoryAsync(child);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            catalog.AddCategoryAsync(new Category { Name = "Too deep", ParentCategoryId = child.Id }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            catalog.UpdateCategoryAsync(new Category { Id = parent.Id, Name = parent.Name, ParentCategoryId = parent.Id }));

        var book = await library.AddTitleAsync("C++");
        await library.Fresh().BookMasters.Where(item => item.Id == book.Id)
            .ExecuteUpdateAsync(item => item.SetProperty(title => title.CategoryId, child.Id));
        Assert.Equal(1, (await catalog.SearchCatalogAsync(new CatalogSearch { CategoryId = parent.Id })).TotalCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.DeleteCategoryAsync(parent.Id, "Test", 1));
    }

    [Fact]
    public async Task NewMaterial_NeedsItsStandardNumber_UnlessTheRuleIsOff()
    {
        await using var library = await StartAsync();
        var catalog = library.Get<ICatalogService>();
        var sample = await library.AddTitleAsync("Professional C++", "1");
        BookMaster Title(string name) => new()
        {
            Title = name,
            PublisherId = sample.PublisherId,
            CategoryId = sample.CategoryId,
            DepartmentCategoryId = sample.DepartmentCategoryId,
            LiteratureCategoryId = sample.LiteratureCategoryId
        };

        var missing = await Assert.ThrowsAsync<ArgumentException>(() => catalog.AddBookAsync(Title("Old Urdu book"), []));
        Assert.Contains("ISBN", missing.Message);
        await library.SetAsync("RequireStandardNumber", "False");
        await catalog.AddBookAsync(Title("Old Urdu book"), []);

        Assert.Contains("1 copy", await catalog.FindSameTitleAsync("  professional c++ "));
        Assert.Null(await catalog.FindSameTitleAsync("Professional C++", sample.Id));
        Assert.Null(await catalog.FindSameTitleAsync("Professional"));
    }

    [Fact]
    public async Task CopyStatus_OfALoanCannotBeChangedByHand()
    {
        await using var library = await StartAsync();
        var student = await library.AddStudentAsync("5");
        await library.AddTitleAsync("Lost and found", "1", "2");
        await library.Get<ICirculationService>().IssueBookAsync("1", student.Id, MemberType.Student, 1);
        var catalog = library.Get<ICatalogService>();
        async Task<BookCopy> CopyAsync(string number) => await library.Fresh().BookCopies.AsNoTracking().SingleAsync(item => item.AccessionNumber == number);

        var issued = await CopyAsync("1");
        issued.AvailabilityStatus = BookStatus.Available;
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.UpdateCopyAsync(issued));

        var free = await CopyAsync("2");
        free.AvailabilityStatus = BookStatus.Lost;
        await catalog.UpdateCopyAsync(free);
        Assert.Equal(BookStatus.Lost, (await CopyAsync("2")).AvailabilityStatus);
    }

    // ------------------------------------------------------------ reports and dashboard
    [Fact]
    public async Task UniqueTitlesAndNewArrivals_AreCountedForEachDepartment()
    {
        await using var library = await StartAsync();
        await library.AddTitleAsync("Many copies", "1", "2", "3");
        var old = await library.AddTitleAsync("Old stock", "4");
        await library.Fresh().BookMasters.Where(item => item.Id == old.Id)
            .ExecuteUpdateAsync(item => item.SetProperty(title => title.PurchaseDate, DateTime.Today.AddMonths(-6)));

        var titles = await new UniqueTitlesReportDataProvider(library.Fresh()).GenerateAsync([], "Test");
        Assert.Equal(2, titles.Rows.Count);
        Assert.Equal(3, titles.Rows.Single(row => Equals(row["Title"], "Many copies"))["Copies"]);
        Assert.Equal(2, (await new NewArrivalsReportDataProvider(library.Fresh()).GenerateAsync([], "Test")).Rows.Count);

        var context = library.Fresh();
        context.VisitRecords.AddRange(
            new VisitRecord { VisitNumber = "V-1", OrganizationName = "PEC", CreatedByUserId = 1, NextFollowUpDate = DateTime.Today.AddDays(10) },
            new VisitRecord { VisitNumber = "V-2", OrganizationName = "HEC", CreatedByUserId = 1, NextFollowUpDate = DateTime.Today.AddDays(11) });
        await context.SaveChangesAsync();
        var stats = await new DashboardService(library.Fresh()).GetDashboardStatsAsync();
        Assert.Equal((3, 5, 1), (stats.NewArrivals, stats.NewArrivalMonths, stats.UpcomingVisits));
        Assert.StartsWith("PEC on", stats.NextVisit);
        Assert.EndsWith(" 2", Assert.Single(stats.TitlesByDepartment));
    }

    [Fact]
    public async Task BuiltInAccounts_LoseTheirFirstPassword()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.LoginAsync("librarian");
        await library.LoginAsync("superadmin");
        var user = library.Authentication.CurrentUser!;
        Assert.True(user.RequiresPasswordChange);
        Assert.True(await library.Fresh().Users.AllAsync(item => item.IsActive));

        Assert.True(await library.Authentication.ChangePasswordAsync(user.Id, LibraryServices.PasswordOf("superadmin"), "Library2026"));
        Assert.False(user.RequiresPasswordChange);

        // The librarian works already and is asked at the next sign in. The unused accounts are closed.
        var open = await library.Fresh().Users.Where(item => item.IsActive).OrderBy(item => item.Username).Select(item => item.Username).ToListAsync();
        Assert.Equal(["librarian", "superadmin"], open);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => library.Authentication.LoginAsync("assistant", LibraryServices.PasswordOf("assistant")));

        Assert.NotNull(await library.Authentication.LoginAsync("superadmin", "Library2026"));
        var assistant = await library.Fresh().Users.SingleAsync(item => item.Username == "assistant");
        var opened = await library.Get<IAccountService>().ReactivateAsync(assistant.Id);
        Assert.True(opened.Succeeded, opened.Message);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => library.Authentication.LoginAsync("assistant", LibraryServices.PasswordOf("assistant")));
        Assert.NotNull(await library.Authentication.LoginAsync("assistant", opened.TemporaryPassword!));
        Assert.True(library.Authentication.CurrentUser!.RequiresPasswordChange);
    }

    [Fact]
    public void MemberLists_ComeFromTheSettings()
    {
        try
        {
            LibraryValidator.UseLists("BSCS, BSDS , bscs", null);
            Assert.Equal(["BSCS", "BSDS"], LibraryValidator.Programs);
            LibraryValidator.UseLists(" , ", null);
            Assert.Equal(2, LibraryValidator.Programs.Count);
        }
        finally
        {
            LibraryValidator.UseLists(LibraryValidator.DefaultPrograms, LibraryValidator.DefaultDepartments);
        }

        Assert.Contains("Computer Engineering", LibraryValidator.Departments);
    }
}
