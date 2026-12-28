using System.Globalization;
using ClosedXML.Excel;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using KicsitLibrary.Services.Catalog;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Import;

/// <summary>
/// Adds many books or members from a file. Checking and importing prepare the rows in the same way, so the
/// check shows exactly what the import will do.
/// </summary>
public sealed class ImportService(
    KicsitLibraryDbContext context,
    ICatalogService catalogService,
    IPermissionService permissionService,
    IActivityLogService activityLogService) : IImportService
{
    private const string DefaultCategory = "General";
    private const string NotRecorded = "Not recorded";
    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "dd-MMM-yyyy", "d-MMM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy"];

    public IReadOnlyList<ImportColumn> GetColumns(ImportKind kind) => ImportColumns.For(kind);

    // ------------------------------------------------------------ template
    public Task CreateTemplateAsync(ImportKind kind, string filePath, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var columns = ImportColumns.For(kind);
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet(kind == ImportKind.FacultyAndStaff ? "Faculty and Staff" : kind.ToString());
        var guide = workbook.AddWorksheet("Guide");
        guide.Cell(1, 1).Value = "Column";
        guide.Cell(1, 2).Value = "Required";
        guide.Cell(1, 3).Value = "What to write";
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var heading = sheet.Cell(1, index + 1);
            heading.Value = column.Name;
            heading.Style.Font.Bold = true;
            heading.Style.Fill.BackgroundColor = XLColor.FromHtml(column.IsRequired ? "#FDE68A" : "#E2E8F0");

            // Text keeps leading zeros and long numbers such as an ISBN as they were typed.
            sheet.Column(index + 1).Style.NumberFormat.Format = "@";
            sheet.Column(index + 1).Width = Math.Max(14, column.Name.Length + 4);
            guide.Cell(index + 2, 1).Value = column.Name;
            guide.Cell(index + 2, 2).Value = column.IsRequired ? "Yes" : "No";
            guide.Cell(index + 2, 3).Value = column.Help;
        }

        guide.Row(1).Style.Font.Bold = true;
        guide.Columns(1, 2).AdjustToContents();
        guide.Column(3).Width = 90;
        guide.Column(3).Style.Alignment.WrapText = true;
        sheet.SheetView.FreezeRows(1);
        workbook.SaveAs(filePath);
    }, cancellationToken);

    // ------------------------------------------------------------ check and import
    public async Task<ImportResult> CheckAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        await RequireAsync(request.Kind);
        try
        {
            var plan = await PrepareAsync(request, cancellationToken);
            return plan.ToResult(plan.Rows.Count == 0 ? "The file has column names but no rows." : "The file was checked. Nothing is saved yet.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new ImportResult { Message = ex.Message };
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    public async Task<ImportResult> ImportAsync(ImportRequest request, int userId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(request.Kind);
        try
        {
            var plan = await PrepareAsync(request, cancellationToken);
            var ready = plan.Rows.Count(row => row.State == ImportRowState.Ready);
            if (ready == 0)
            {
                return plan.ToResult("There is no new row to import.", succeeded: false);
            }

            foreach (var book in plan.Entities.OfType<BookMaster>())
            {
                book.CreatedByUserId = userId;
            }

            // One save is one transaction: either every ready row is stored or none.
            context.AddRange(plan.Entities);
            await context.SaveChangesAsync(cancellationToken);
            var message = $"{ready:N0} row(s) were imported. {plan.Rows.Count - ready:N0} were left out.";
            await activityLogService.LogActivityAsync(
                "Data Import",
                $"{request.Kind} from {Path.GetFileName(request.FilePath)}. {message}",
                userId);
            return plan.ToResult(message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new ImportResult { Message = ex.Message };
        }
        catch (DbUpdateException ex)
        {
            return new ImportResult { Message = $"Nothing was imported. {ex.InnerException?.Message ?? ex.Message}" };
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    private Task RequireAsync(ImportKind kind) =>
        permissionService.RequireAnyAsync(kind == ImportKind.Books ? Permissions.ManageBooks : Permissions.ManageMembers);

    private async Task<ImportPlan> PrepareAsync(ImportRequest request, CancellationToken cancellationToken)
    {
        var file = await Task.Run(() => ImportFile.Read(request.FilePath, ImportColumns.For(request.Kind)), cancellationToken);
        var plan = new ImportPlan(file.UnknownColumns);
        await (request.Kind switch
        {
            ImportKind.Books => PrepareBooksAsync(file, request.CreateMissingCategories, plan, cancellationToken),
            ImportKind.Students => PrepareStudentsAsync(file, plan, cancellationToken),
            _ => PrepareFacultyAndStaffAsync(file, plan, cancellationToken)
        });
        return plan;
    }

    // ------------------------------------------------------------ members
    private async Task PrepareStudentsAsync(ImportFile file, ImportPlan plan, CancellationToken cancellationToken)
    {
        var existing = await context.Students.IgnoreQueryFilters().AsNoTracking()
            .Select(item => new { item.RegistrationNumber, item.CNIC, item.Email, item.IsDeleted })
            .ToListAsync(cancellationToken);
        var numbers = existing.ToDictionary(item => item.RegistrationNumber, item => item.IsDeleted, StringComparer.OrdinalIgnoreCase);
        var contacts = new UsedContacts(existing.Where(item => !item.IsDeleted).Select(item => (item.CNIC, (string?)item.Email)));
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in file.Rows)
        {
            var number = row["Registration number"];
            if (AddKnownNumber(plan, row, number, numbers, inFile))
            {
                continue;
            }

            var problems = new List<string>();
            if (!LibraryValidator.IsRegistrationNumberValid(number))
            {
                problems.Add("The registration number must contain numbers only.");
            }

            var student = new Student
            {
                RegistrationNumber = number,
                Name = Required(row, "Name", problems),
                Program = Choice(row, "Program", LibraryValidator.Programs, problems),
                Department = Choice(row, "Department", LibraryValidator.Departments, problems),
                Batch = row["Batch"],
                RollNumber = row["Roll number"] is { Length: > 0 } roll ? roll : number,
                AdmissionNumber = row["Admission number"],
                FatherName = row["Father name"],
                Semester = row["Semester"],
                Session = row["Session"],
                CNIC = Cnic(row, problems),
                Email = Email(row, problems),
                Phone = Phone(row, problems),
                Address = row["Address"]
            };
            contacts.Check(student.CNIC, student.Email, problems);
            plan.Add(row, number, student.Name, problems, student);
        }
    }

    private async Task PrepareFacultyAndStaffAsync(ImportFile file, ImportPlan plan, CancellationToken cancellationToken)
    {
        var existing = await context.FacultyStaff.IgnoreQueryFilters().AsNoTracking()
            .Select(item => new { item.PersonnelNumber, item.CNIC, item.IsDeleted })
            .ToListAsync(cancellationToken);
        var numbers = existing.ToDictionary(item => item.PersonnelNumber, item => item.IsDeleted, StringComparer.OrdinalIgnoreCase);
        var contacts = new UsedContacts(existing.Where(item => !item.IsDeleted).Select(item => (item.CNIC, (string?)null)));
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in file.Rows)
        {
            var number = row["Personnel number"];
            if (number.Length == 0 &&
                Enum.TryParse<FacultyType>(ImportColumns.Normalize(row["Category"]), ignoreCase: true, out var category) &&
                category is FacultyType.VisitingFaculty or FacultyType.Guest &&
                LibraryValidator.DigitsOnly(row["CNIC"]).Length == 13)
            {
                number = LibraryValidator.FormatCnic(row["CNIC"]);
            }

            if (AddKnownNumber(plan, row, number, numbers, inFile))
            {
                continue;
            }

            var problems = new List<string>();
            var member = new FacultyStaff
            {
                PersonnelNumber = number,
                Name = Required(row, "Name", problems),
                Department = Choice(row, "Department", LibraryValidator.Departments, problems),
                Designation = Required(row, "Designation", problems),
                FacultyType = EnumValue(row, "Category", FacultyType.PermanentFaculty, problems),
                CNIC = Cnic(row, problems),
                Email = Email(row, problems),
                Phone = Phone(row, problems),
                JoiningDate = Date(row, "Joining date", problems),
                Address = row["Address"]
            };
            contacts.Check(member.CNIC, null, problems);
            plan.Add(row, number, member.Name, problems, member);
        }
    }

    /// <summary>Returns true when the number already decides what happens with the row.</summary>
    private static bool AddKnownNumber(
        ImportPlan plan,
        ImportFileRow row,
        string number,
        Dictionary<string, bool> existing,
        HashSet<string> inFile)
    {
        if (number.Length == 0)
        {
            plan.Add(row, number, row["Name"], ["The number is missing."]);
        }
        else if (existing.TryGetValue(number, out var isArchived))
        {
            if (isArchived)
            {
                plan.Add(row, number, row["Name"], ["The number belongs to an archived member."]);
            }
            else
            {
                plan.AddExisting(row, number, row["Name"], "This member is already registered and is not changed.");
            }
        }
        else if (!inFile.Add(number))
        {
            plan.Add(row, number, row["Name"], ["The number appears more than once in the file."]);
        }
        else
        {
            return false;
        }

        return true;
    }

    // ------------------------------------------------------------ books
    private async Task PrepareBooksAsync(ImportFile file, bool createCategories, ImportPlan plan, CancellationToken cancellationToken)
    {
        var copies = await context.BookCopies.IgnoreQueryFilters().AsNoTracking()
            .Select(item => new { item.AccessionNumber, item.Barcode, item.IsDeleted })
            .ToListAsync(cancellationToken);
        var numbers = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var copy in copies)
        {
            numbers[copy.AccessionNumber] = copy.IsDeleted;
        }

        var barcodes = copies.Where(item => !string.IsNullOrWhiteSpace(item.Barcode)).Select(item => item.Barcode!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var titles = new TitleIndex(await context.BookMasters
            .Include(item => item.BookAuthors).ThenInclude(item => item.Author)
            .AsSplitQuery()
            .ToListAsync(cancellationToken));
        var copyNumbers = await context.BookCopies.IgnoreQueryFilters()
            .GroupBy(item => item.BookMasterId)
            .Select(group => new { group.Key, Last = group.Max(item => item.CopyNumber) })
            .ToDictionaryAsync(item => item.Key, item => item.Last, cancellationToken);
        var authors = new NameIndex<Author>(await context.Authors.ToListAsync(cancellationToken), item => item.Name);
        var publishers = new NameIndex<Publisher>(await context.Publishers.ToListAsync(cancellationToken), item => item.Name);
        var categories = new NameIndex<Category>(await context.Categories.ToListAsync(cancellationToken), item => item.Name);
        var departments = new NameIndex<DepartmentCategory>(await context.DepartmentCategories.ToListAsync(cancellationToken), item => item.Name);
        var literature = new NameIndex<LiteratureCategory>(await context.LiteratureCategories.ToListAsync(cancellationToken), item => item.Name);

        var usedInFile = file.Rows.Select(row => row["Accession number"]).Where(number => number.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nextCopy = new Sequence(await catalogService.AutoGenerateAccessionNumberAsync(),
            number => numbers.ContainsKey(number) || usedInFile.Contains(number) || barcodes.Contains(number));
        var nextTitle = new Sequence(await catalogService.GenerateUniqueTitleNumberAsync(), _ => false);

        foreach (var row in file.Rows)
        {
            var accession = row["Accession number"];
            var title = row["Title"];
            if (numbers.TryGetValue(accession, out var isArchived))
            {
                if (isArchived)
                {
                    plan.Add(row, accession, title, ["The accession number belongs to an archived copy."]);
                }
                else
                {
                    plan.AddExisting(row, accession, title, "This copy is already in the catalog and is not changed.");
                }

                continue;
            }

            var problems = new List<string>();
            if (accession.Length > 0 && !inFile.Add(accession))
            {
                problems.Add("The accession number appears more than once in the file.");
            }
            else if (accession.Length > 50)
            {
                problems.Add("The accession number is longer than 50 characters.");
            }
            else if (accession.Length > 0 && barcodes.Contains(accession))
            {
                problems.Add("The accession number is used as the barcode of another copy.");
            }

            var details = ReadTitle(row, problems);
            var count = ReadCopies(row, accession, problems);
            var category = FindSection(row, "Category", categories, createCategories, name => new Category { Name = name }, problems);
            var department = FindSection(row, "Department", departments, createCategories, name => new DepartmentCategory { Name = name }, problems);
            var literatureType = FindSection(row, "Literature type", literature, createCategories, name => new LiteratureCategory { Name = name }, problems);
            var book = titles.Find(details, out var conflict);
            if (conflict != null)
            {
                problems.Add(conflict);
            }

            if (problems.Count > 0)
            {
                plan.Add(row, accession, title, problems);
                continue;
            }

            if (book is { Id: > 0 } && accession.Length == 0)
            {
                // Without a number nobody can tell a new copy from a second import of the same file.
                plan.AddExisting(row, accession, title, "This title is already in the catalog. Give accession numbers to add copies.");
                continue;
            }

            if (book == null)
            {
                book = details.Book;
                book.UniqueTitleNumber = nextTitle.Take();
                book.Publisher = publishers.GetOrAdd(row["Publisher"] is { Length: > 0 } publisher ? publisher : NotRecorded, name => new Publisher { Name = name });
                book.Category = category!;
                book.DepartmentCategory = department!;
                book.LiteratureCategory = literatureType!;
                foreach (var name in details.Authors)
                {
                    book.BookAuthors.Add(new BookAuthor { Author = authors.GetOrAdd(name, value => new Author { Name = value }) });
                }

                titles.Add(book, details);
                plan.Entities.Add(book);
            }

            var last = copyNumbers.GetValueOrDefault(book.Id);
            if (book.Id == 0)
            {
                last = book.BookCopies.Count;
            }

            var first = string.Empty;
            for (var index = 1; index <= count; index++)
            {
                var number = accession.Length > 0 ? accession : nextCopy.Take();
                first = first.Length == 0 ? number : first;
                var copy = new BookCopy
                {
                    AccessionNumber = number,
                    Barcode = number,
                    CopyNumber = last + index,
                    LibraryName = Optional(row["Library"]),
                    RackNumber = Optional(row["Rack"]),
                    ShelfNumber = Optional(row["Shelf"]),
                    Location = Optional(ShelfPlace.Describe(row["Library"], row["Rack"], row["Shelf"])),
                    Source = "Import"
                };
                if (book.Id == 0)
                {
                    book.BookCopies.Add(copy);
                }
                else
                {
                    copy.BookMasterId = book.Id;
                    plan.Entities.Add(copy);
                }
            }

            if (book.Id > 0)
            {
                copyNumbers[book.Id] = last + count;
            }

            plan.AddReady(row, first, title, book.Id > 0
                ? "New copy of a title that is already in the catalog."
                : count == 1 ? string.Empty : $"{count} copies.");
        }
    }

    private static TitleDetails ReadTitle(ImportFileRow row, List<string> problems)
    {
        var type = EnumValue(row, "Material type", MaterialType.Book, problems);
        var authors = row["Authors"].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (type == MaterialType.Book && authors.Count == 0)
        {
            problems.Add("Authors is missing.");
        }

        var isbn = row["ISBN"];
        if (isbn.Length > 0 && TitleIndex.Identifier(isbn).Length is not (10 or 13))
        {
            problems.Add("The ISBN must have 10 or 13 characters.");
        }

        if (row["ISSN"].Length > 0 && TitleIndex.Identifier(row["ISSN"]).Length != 8)
        {
            problems.Add("The ISSN must have 8 characters.");
        }

        var year = 0;
        if (row["Publication year"].Length > 0 &&
            (!int.TryParse(row["Publication year"], NumberStyles.None, CultureInfo.InvariantCulture, out year) ||
             year < 1000 || year > DateTime.Now.Year + 1))
        {
            problems.Add($"The publication year must be between 1000 and {DateTime.Now.Year + 1}.");
        }

        var price = 0m;
        if (row["Price"].Length > 0 &&
            (!decimal.TryParse(row["Price"], NumberStyles.Number, CultureInfo.InvariantCulture, out price) || price < 0))
        {
            problems.Add("The price must be a number such as 1250.");
        }

        var title = Required(row, "Title", problems);
        if (title.Length > 300)
        {
            problems.Add("The title is longer than 300 characters.");
        }

        return new TitleDetails(
            new BookMaster
            {
                Title = title,
                SubTitle = Optional(row["Subtitle"]),
                MaterialType = type,
                ISBN = Optional(isbn),
                ISSN = Optional(row["ISSN"]),
                Edition = Optional(row["Edition"]),
                PublicationYear = year,
                Language = row["Language"] is { Length: > 0 } language ? language : "English",
                CallNumber = Optional(row["Call number"]),
                DeweyNumber = Optional(row["Dewey number"]),
                PurchasePrice = price,
                PurchaseDate = Date(row, "Purchase date", problems),
                Supplier = Optional(row["Supplier"])
            },
            authors);
    }

    private static int ReadCopies(ImportFileRow row, string accession, List<string> problems)
    {
        if (row["Copies"].Length == 0)
        {
            return 1;
        }

        if (!int.TryParse(row["Copies"], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count is < 1 or > 500)
        {
            problems.Add("Copies must be a number from 1 to 500.");
            return 1;
        }

        if (count > 1 && accession.Length > 0)
        {
            problems.Add("Use one row for each accession number, or leave the accession number empty.");
        }

        return count;
    }

    private static T? FindSection<T>(
        ImportFileRow row,
        string column,
        NameIndex<T> sections,
        bool canCreate,
        Func<string, T> create,
        List<string> problems) where T : class
    {
        var name = row[column] is { Length: > 0 } text ? text : DefaultCategory;
        var section = sections.Find(name);
        if (section == null && (canCreate || name == DefaultCategory))
        {
            section = sections.GetOrAdd(name, create);
        }

        if (section == null)
        {
            problems.Add($"{column} '{name}' does not exist.");
        }

        return section;
    }

    // ------------------------------------------------------------ cell values
    private static string? Optional(string text) => text.Length == 0 ? null : text;

    private static string Required(ImportFileRow row, string column, List<string> problems)
    {
        if (row[column].Length == 0)
        {
            problems.Add($"{column} is missing.");
        }

        return row[column];
    }

    private static string Choice(ImportFileRow row, string column, IReadOnlyList<string> allowed, List<string> problems)
    {
        var text = Required(row, column, problems);
        var match = allowed.FirstOrDefault(item => ImportColumns.Normalize(item) == ImportColumns.Normalize(text));
        if (match == null && text.Length > 0)
        {
            problems.Add($"{column} '{text}' is not known. Use {string.Join(", ", allowed)}.");
        }

        return match ?? text;
    }

    private static T EnumValue<T>(ImportFileRow row, string column, T fallback, List<string> problems) where T : struct, Enum
    {
        var text = ImportColumns.Normalize(row[column]);
        if (text.Length == 0)
        {
            return fallback;
        }

        foreach (var value in Enum.GetValues<T>())
        {
            if (value.ToString().Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        problems.Add($"{column} '{row[column]}' is not known.");
        return fallback;
    }

    private static DateTime Date(ImportFileRow row, string column, List<string> problems)
    {
        if (row[column].Length == 0)
        {
            return DateTime.Today;
        }

        if (DateTime.TryParseExact(row[column], DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        problems.Add($"{column} '{row[column]}' is not a date such as 2024-03-31.");
        return DateTime.Today;
    }

    private static string? Cnic(ImportFileRow row, List<string> problems)
    {
        if (row["CNIC"].Length == 0)
        {
            return null;
        }

        if (LibraryValidator.DigitsOnly(row["CNIC"]).Length != 13)
        {
            problems.Add("The CNIC must have 13 digits.");
        }

        return LibraryValidator.FormatCnic(row["CNIC"]);
    }

    private static string Email(ImportFileRow row, List<string> problems)
    {
        if (row["Email"].Length > 0 && !LibraryValidator.IsEmailValid(row["Email"]))
        {
            problems.Add($"The email address '{row["Email"]}' is not valid.");
        }

        return row["Email"];
    }

    private static string Phone(ImportFileRow row, List<string> problems)
    {
        // Excel drops the first zero of a mobile number that it takes for an amount.
        var phone = row["Phone"];
        if (phone.Length == 10 && phone[0] == '3' && phone.All(char.IsAsciiDigit))
        {
            phone = $"0{phone}";
        }

        if (phone.Length > 0 && !LibraryValidator.IsPhoneValid(phone))
        {
            problems.Add($"The phone number '{phone}' is not valid.");
        }

        return phone;
    }

    // ------------------------------------------------------------ helpers
    private sealed class ImportPlan(IReadOnlyList<string> unknownColumns)
    {
        public List<ImportRow> Rows { get; } = [];
        public List<object> Entities { get; } = [];

        public void Add(ImportFileRow row, string number, string name, IReadOnlyCollection<string> problems, object? entity = null)
        {
            if (problems.Count > 0)
            {
                Rows.Add(new ImportRow(row.Number, number, name, ImportRowState.Problem, string.Join(" ", problems)));
                return;
            }

            AddReady(row, number, name, string.Empty);
            Entities.Add(entity!);
        }

        public void AddReady(ImportFileRow row, string number, string name, string message) =>
            Rows.Add(new ImportRow(row.Number, number, name, ImportRowState.Ready, message));

        public void AddExisting(ImportFileRow row, string number, string name, string message) =>
            Rows.Add(new ImportRow(row.Number, number, name, ImportRowState.AlreadyExists, message));

        public ImportResult ToResult(string message, bool succeeded = true) =>
            new() { Succeeded = succeeded, Message = message, Rows = Rows, UnknownColumns = unknownColumns };
    }

    /// <summary>CNIC and email address must belong to one person only.</summary>
    private sealed class UsedContacts
    {
        private readonly HashSet<string> _cnics = [];
        private readonly HashSet<string> _emails = new(StringComparer.OrdinalIgnoreCase);

        public UsedContacts(IEnumerable<(string? Cnic, string? Email)> existing)
        {
            foreach (var (cnic, email) in existing)
            {
                _cnics.Add(cnic ?? string.Empty);
                _emails.Add(email ?? string.Empty);
            }
        }

        public void Check(string? cnic, string? email, List<string> problems)
        {
            if (!string.IsNullOrEmpty(cnic) && !_cnics.Add(cnic))
            {
                problems.Add("The CNIC belongs to another member.");
            }

            if (!string.IsNullOrEmpty(email) && !_emails.Add(email))
            {
                problems.Add("The email address belongs to another member.");
            }
        }
    }

    private sealed class NameIndex<T> where T : class
    {
        private readonly Dictionary<string, T> _items = new(StringComparer.OrdinalIgnoreCase);

        public NameIndex(IEnumerable<T> items, Func<T, string> name)
        {
            foreach (var item in items)
            {
                _items.TryAdd(name(item).Trim(), item);
            }
        }

        public T? Find(string name) => _items.GetValueOrDefault(name);

        public T GetOrAdd(string name, Func<string, T> create)
        {
            if (!_items.TryGetValue(name, out var item))
            {
                item = create(name);
                _items[name] = item;
            }

            return item;
        }
    }

    /// <summary>Counts on from a number such as KICSIT-AC-00042.</summary>
    private sealed class Sequence
    {
        private readonly string _prefix;
        private readonly int _digits;
        private readonly Func<string, bool> _isUsed;
        private int _next;

        public Sequence(string first, Func<string, bool> isUsed)
        {
            _prefix = first.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            _digits = first.Length - _prefix.Length;
            _next = int.Parse(first[_prefix.Length..], CultureInfo.InvariantCulture);
            _isUsed = isUsed;
        }

        public string Take()
        {
            string number;
            do
            {
                number = _prefix + (_next++).ToString($"D{_digits}", CultureInfo.InvariantCulture);
            }
            while (_isUsed(number));
            return number;
        }
    }

    private sealed record TitleDetails(BookMaster Book, IReadOnlyList<string> Authors);

    /// <summary>Finds the title a row belongs to, by ISBN or else by title, authors and edition.</summary>
    private sealed class TitleIndex
    {
        private readonly Dictionary<string, BookMaster> _byIsbn = [];
        private readonly Dictionary<string, BookMaster> _byText = [];

        public TitleIndex(IEnumerable<BookMaster> books)
        {
            foreach (var book in books)
            {
                Add(book, book.BookAuthors.Select(item => item.Author?.Name ?? string.Empty));
            }
        }

        public static string Identifier(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

        public void Add(BookMaster book, TitleDetails details) => Add(book, details.Authors);

        public BookMaster? Find(TitleDetails details, out string? conflict)
        {
            conflict = null;
            var isbn = Identifier(details.Book.ISBN ?? string.Empty);
            if (isbn.Length > 0 && _byIsbn.TryGetValue(isbn, out var known))
            {
                var left = ImportColumns.Normalize(known.Title);
                var right = ImportColumns.Normalize(details.Book.Title);
                if (!left.StartsWith(right, StringComparison.Ordinal) && !right.StartsWith(left, StringComparison.Ordinal))
                {
                    conflict = $"The ISBN belongs to '{known.Title}'.";
                }

                return known;
            }

            // The same words with another ISBN are another publication.
            return _byText.TryGetValue(Key(details.Book, details.Authors), out var match) &&
                   (isbn.Length == 0 || string.IsNullOrWhiteSpace(match.ISBN))
                ? match
                : null;
        }

        private void Add(BookMaster book, IEnumerable<string> authors)
        {
            if (!string.IsNullOrWhiteSpace(book.ISBN))
            {
                _byIsbn.TryAdd(Identifier(book.ISBN), book);
            }

            _byText.TryAdd(Key(book, authors), book);
        }

        private static string Key(BookMaster book, IEnumerable<string> authors) => string.Join(
            '|',
            authors.Select(ImportColumns.Normalize).Order(StringComparer.Ordinal)
                .Prepend(ImportColumns.Normalize(book.Edition ?? string.Empty))
                .Prepend(ImportColumns.Normalize(book.Title))
                .Prepend(book.MaterialType.ToString()));
    }
}
