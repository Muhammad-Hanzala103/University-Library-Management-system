using System.Text;
using ClosedXML.Excel;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Services.Import;
using KicsitLibrary.Services.Logging;
using KicsitLibrary.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Tests;

public sealed class ImportServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kicsit-import-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static ImportService Service(LibraryServices library) => new(
        library.Fresh(), library.Get<ICatalogService>(), library.Get<IPermissionService>(), library.Get<IActivityLogService>());

    private string Csv(string text)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.csv");
        File.WriteAllText(path, text, new UTF8Encoding(true));
        return path;
    }

    private string Excel(params object[][] rows)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.xlsx");
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Data");
        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(rows[row][column]);
            }
        }

        workbook.SaveAs(path);
        return path;
    }

    private static async Task<LibraryServices> StartAsync()
    {
        var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.LoginAsync("librarian");
        return library;
    }

    [Fact]
    public async Task Books_OneRowPerCopy_BecomeOneTitleWithItsCopies()
    {
        await using var library = await StartAsync();
        var file = Excel(
            ["Acc No", "Book Title", "Author", "Publisher", "Category", "ISBN", "Year", "Price", "Rack", "Purchase Date"],
            ["A-1", "Clean Code", "Robert C. Martin", "Pearson", "Computer Science", 9780132350884d, 2008, 1250.5, "R1", new DateTime(2024, 3, 31)],
            ["A-2", "Clean Code", "Robert C. Martin", "Pearson", "Computer Science", 9780132350884d, 2008, 1250.5, "R1", new DateTime(2024, 3, 31)],
            ["A-3", "آگ کا دریا", "قرۃ العین حیدر; Second Author", "", "", "", "", "", "", ""]);

        var result = await Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = file }, 1);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal((3, 0, 0), (result.ReadyCount, result.ExistingCount, result.ProblemCount));
        var books = await library.Fresh().BookMasters
            .Include(item => item.BookCopies).Include(item => item.Publisher).Include(item => item.Category)
            .Include(item => item.BookAuthors).ThenInclude(item => item.Author)
            .OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(2, books.Count);
        Assert.Equal(("9780132350884", 2008, 1250.5m, "Pearson"), (books[0].ISBN, books[0].PublicationYear, books[0].PurchasePrice, books[0].Publisher.Name));
        Assert.Equal(new DateTime(2024, 3, 31), books[0].PurchaseDate);
        Assert.Equal([("A-1", 1, "R1"), ("A-2", 2, "R1")], books[0].BookCopies.OrderBy(item => item.CopyNumber).Select(item => (item.AccessionNumber, item.CopyNumber, item.RackNumber!)));
        Assert.Equal(("آگ کا دریا", 2, "General", "Not recorded"), (books[1].Title, books[1].BookAuthors.Count, books[1].Category.Name, books[1].Publisher.Name));
        Assert.All(books, book => Assert.StartsWith("KICSIT-T-", book.UniqueTitleNumber));
    }

    [Fact]
    public async Task ImportingTheSameFileTwice_AddsNothingTheSecondTime()
    {
        await using var library = await StartAsync();
        var request = new ImportRequest
        {
            Kind = ImportKind.Books,
            FilePath = Csv("Accession number,Title,Authors,Copies\nB-1,First,Writer,\n,Second,Writer,3\n")
        };

        var first = await Service(library).ImportAsync(request, 1);
        var second = await Service(library).ImportAsync(request, 1);

        Assert.True(first.Succeeded, first.Message);
        Assert.False(second.Succeeded);
        Assert.Equal(2, second.ExistingCount);
        var numbers = await library.Fresh().BookCopies.Select(item => item.AccessionNumber).ToListAsync();
        Assert.Equal(["B-1", "KICSIT-AC-00001", "KICSIT-AC-00002", "KICSIT-AC-00003"], numbers.Order());
    }

    [Fact]
    public async Task NewCopies_JoinATitleThatIsAlreadyInTheCatalog_AndContinueItsCopyNumbers()
    {
        await using var library = await StartAsync();
        await Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = Csv("Accession number,Title,Authors\nC-1,Known,Writer\n") }, 1);

        var result = await Service(library).ImportAsync(
            new ImportRequest { Kind = ImportKind.Books, FilePath = Csv("Accession number,Title,Authors\nC-2,known,WRITER\nC-3,Known,Writer\n") }, 1);

        Assert.True(result.Succeeded, result.Message);
        var context = library.Fresh();
        Assert.Equal(1, await context.BookMasters.CountAsync());
        Assert.Equal(1, await context.Authors.CountAsync(item => item.Name == "Writer"));
        Assert.Equal([1, 2, 3], (await context.BookCopies.Select(item => item.CopyNumber).ToListAsync()).Order());
    }

    [Fact]
    public async Task ProblemRows_AreExplained_AndTheOthersAreStillImported()
    {
        await using var library = await StartAsync();
        var request = new ImportRequest
        {
            Kind = ImportKind.Books,
            FilePath = Csv(
                "Accession number,Title,Authors,Category,ISBN,Publication year,Copies,Colour\n" +
                "D-1,Good,Writer,General,,2001,,red\n" +
                "D-1,Same number,Writer,General,,,,\n" +
                "D-2,,Writer,General,,,,\n" +
                "D-3,No author,,General,,,,\n" +
                "D-4,Bad values,Writer,Astrology,123,3001,2,\n")
        };

        var check = await Service(library).CheckAsync(request);

        Assert.True(check.Succeeded);
        Assert.Equal((1, 4), (check.ReadyCount, check.ProblemCount));
        Assert.Equal(["Colour"], check.UnknownColumns);
        Assert.Contains("more than once", check.Rows[1].Message);
        Assert.Contains("Title is missing", check.Rows[2].Message);
        Assert.Contains("Authors is missing", check.Rows[3].Message);
        foreach (var part in new[] { "Astrology", "ISBN", "publication year", "one row for each" })
        {
            Assert.Contains(part, check.Rows[4].Message);
        }

        Assert.Equal(0, await library.Fresh().BookMasters.CountAsync());
        Assert.True((await Service(library).ImportAsync(request, 1)).Succeeded);
        Assert.Equal("Good", (await library.Fresh().BookMasters.SingleAsync()).Title);
    }

    [Fact]
    public async Task MissingCategories_AreCreatedOnlyWhenAsked()
    {
        await using var library = await StartAsync();
        var file = Csv("Title,Authors,Category\nStars,Writer,Astronomy\n");

        Assert.Equal(1, (await Service(library).CheckAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = file })).ProblemCount);
        var result = await Service(library).ImportAsync(
            new ImportRequest { Kind = ImportKind.Books, FilePath = file, CreateMissingCategories = true }, 1);

        Assert.True(result.Succeeded, result.Message);
        Assert.True(await library.Fresh().Categories.AnyAsync(item => item.Name == "Astronomy"));
    }

    [Fact]
    public async Task AnIsbnOfAnotherTitle_IsReported()
    {
        await using var library = await StartAsync();
        await Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = Csv("Title,Authors,ISBN\nAlgorithms,Writer,978-0-262-03384-8\n") }, 1);

        var check = await Service(library).CheckAsync(
            new ImportRequest { Kind = ImportKind.Books, FilePath = Csv("Accession number,Title,Authors,ISBN\nE-1,Cooking,Writer,9780262033848\n") });

        Assert.Contains("belongs to 'Algorithms'", Assert.Single(check.Rows).Message);
    }

    [Fact]
    public async Task Students_AreCleanedAndChecked()
    {
        await using var library = await StartAsync();
        await library.AddStudentAsync("232201001", "used@test.invalid");
        var file = Excel(
            ["Reg No", "Student Name", "Program", "Department", "Batch", "CNIC", "Mobile", "Email"],
            [232201020, "Hani  Khan", "bscs", "computer science", 2023, 3730112345671d, 3015855940d, "hani@test.invalid"],
            [232201001, "Already There", "BSCS", "Computer Science", 2023, "", "", ""],
            ["ABC", "Bad Number", "BSCS", "Computer Science", 2023, "", "", ""],
            [232201021, "Bad Values", "BBA", "Computer Science", 2023, "123", "12", "used@test.invalid"]);

        var result = await Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.Students, FilePath = file }, 1);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal((1, 1, 2), (result.ReadyCount, result.ExistingCount, result.ProblemCount));
        var student = await library.Fresh().Students.SingleAsync(item => item.RegistrationNumber == "232201020");
        Assert.Equal(
            ("Hani Khan", "BSCS", "Computer Science", "2023", "37301-1234567-1", "03015855940", "232201020"),
            (student.Name, student.Program, student.Department, student.Batch, student.CNIC!, student.Phone, student.RollNumber));
        foreach (var part in new[] { "BBA", "CNIC", "phone", "another member" })
        {
            Assert.Contains(part, result.Rows[3].Message);
        }
    }

    [Fact]
    public async Task FacultyAndStaff_ReadTheCategory()
    {
        await using var library = await StartAsync();
        var file = Csv("Personnel number;Name;Department;Designation;Category;Joining date\nP-1;\"Raza; Ahmed\";Computer Science;Lecturer;Visiting faculty;15/08/2020\n");

        var result = await Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.FacultyAndStaff, FilePath = file }, 1);

        Assert.True(result.Succeeded, result.Message);
        var member = await library.Fresh().FacultyStaff.SingleAsync();
        Assert.Equal(("Raza; Ahmed", FacultyType.VisitingFaculty, new DateTime(2020, 8, 15)), (member.Name, member.FacultyType, member.JoiningDate));
    }

    [Theory]
    [InlineData("Titel,Authors\nA,B\n", "Missing: Title")]
    [InlineData("", "empty")]
    [InlineData("Title,Book title\nA,B\n", "appears twice")]
    public async Task UnusableFiles_AreRefusedWithAReason(string text, string reason)
    {
        await using var library = await StartAsync();
        var result = await Service(library).CheckAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = Csv(text) });
        Assert.False(result.Succeeded);
        Assert.Contains(reason, result.Message);
    }

    [Fact]
    public async Task OtherFileTypes_AndDamagedWorkbooks_AreRefused()
    {
        await using var library = await StartAsync();
        var damaged = Path.Combine(_folder, "damaged.xlsx");
        await File.WriteAllTextAsync(damaged, "not a workbook");
        foreach (var path in new[] { damaged, Path.Combine(_folder, "missing.xlsx"), Path.ChangeExtension(Csv("Title"), ".txt") })
        {
            Assert.False((await Service(library).CheckAsync(new ImportRequest { Kind = ImportKind.Books, FilePath = path })).Succeeded);
        }
    }

    [Theory]
    [InlineData(ImportKind.Books)]
    [InlineData(ImportKind.Students)]
    [InlineData(ImportKind.FacultyAndStaff)]
    public async Task Template_CanBeReadBack(ImportKind kind)
    {
        await using var library = await StartAsync();
        var service = Service(library);
        var path = Path.Combine(_folder, "template.xlsx");
        await service.CreateTemplateAsync(kind, path);

        var result = await service.CheckAsync(new ImportRequest { Kind = kind, FilePath = path });

        Assert.True(result.Succeeded, result.Message);
        Assert.Empty(result.Rows);
        Assert.Empty(result.UnknownColumns);
    }

    [Fact]
    public async Task Import_NeedsThePermissionOfTheRecords()
    {
        await using var library = await LibraryServices.CreateAsync(withEmail: false);
        await library.LoginAsync("viewer");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Service(library).ImportAsync(new ImportRequest { Kind = ImportKind.Students, FilePath = Csv("x") }, 1));
    }

    // ------------------------------------------------------------ labels
    [Fact]
    public async Task Labels_AreFoundByNumberRange_InReadingOrder()
    {
        await using var library = await StartAsync();
        await library.AddTitleAsync("Title", "ACC-10", "ACC-9", "ACC-2", "ACC-11", "OLD-10");

        var copies = await library.Get<ICatalogService>().GetCopiesForLabelsAsync("acc-9", "ACC-11", null);

        Assert.Equal(["ACC-9", "ACC-10", "ACC-11"], copies.Select(item => item.AccessionNumber));
        Assert.Equal("Title", copies[0].BookMaster.Title);
        Assert.Empty(await library.Get<ICatalogService>().GetCopiesForLabelsAsync(null, null, DateTime.Today.AddDays(2)));
        Assert.Equal(5, (await library.Get<ICatalogService>().GetCopiesForLabelsAsync(null, null, DateTime.Today.AddDays(-1))).Count);
    }

    [Theory]
    [InlineData("ACC-9", "ACC-10", -1)]
    [InlineData("ACC-0010", "acc-10", 0)]
    [InlineData("99999999999999999999", "100000000000000000000", -1)]
    [InlineData("A", "A-1", -1)]
    public void AccessionNumbers_SortAsPeopleReadThem(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(AccessionNumberComparer.Instance.Compare(left, right)));
}
