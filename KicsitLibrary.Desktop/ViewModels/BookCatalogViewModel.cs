using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One catalog row. Availability is counted from the physical copies.</summary>
    public sealed class CatalogRow(BookMaster book)
    {
        public int Id { get; } = book.Id;
        public string Code { get; } = book.UniqueTitleNumber;
        public string Title { get; } = book.Title;
        public string Authors { get; } = string.Join(", ", book.BookAuthors.Select(item => item.Author?.Name).Where(name => name != null));
        public string MaterialType { get; } = book.MaterialType.ToString();
        public string Category { get; } = book.Category?.Name ?? string.Empty;
        public string Publisher { get; } = book.Publisher?.Name ?? string.Empty;
        public string Edition { get; } = book.Edition ?? string.Empty;
        public string Language { get; } = book.Language ?? string.Empty;
        public string Year { get; } = book.PublicationYear > 0 ? book.PublicationYear.ToString() : string.Empty;
        public string Identifier { get; } = book.ISBN ?? book.ISSN ?? string.Empty;
        public string Description { get; } = book.Notes ?? book.Contents ?? string.Empty;
        public int TotalCopies { get; } = book.BookCopies.Count;
        public int AvailableCopies { get; } = book.BookCopies.Count(copy => copy.AvailabilityStatus == BookStatus.Available);
        public string Availability => TotalCopies == 0 ? "None" : $"{AvailableCopies} of {TotalCopies}";
        public bool IsAvailable => AvailableCopies > 0;
        public IReadOnlyList<BookCopy> Copies { get; } = book.BookCopies.OrderBy(copy => copy.CopyNumber).ToList();
        public string Location { get; } = string.Join("; ", book.BookCopies
            .Select(copy => ShelfPlace.Describe(copy.LibraryName, copy.RackNumber, copy.ShelfNumber))
            .Where(place => place.Length > 0)
            .Distinct());
    }

    public partial class BookCatalogViewModel : PageViewModel, INavigationTarget
    {
        private const string AllTypes = "All types";
        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IPermissionService _permissionService;
        private readonly ICatalogDialogService _dialogService;
        private readonly IUserPromptService _promptService;
        private const string SearchFailure = "The catalog could not be searched.";
        private bool _isReady;
        private int _page = 1;

        public IReadOnlyList<string> MaterialTypes { get; } = [AllTypes, .. Enum.GetNames<MaterialType>()];
        public IReadOnlyList<string> SortOptions { get; } = ["Title", "Newest first", "Publication year"];

        [ObservableProperty] private ObservableCollection<CatalogRow> _books = [];
        [ObservableProperty] private ObservableCollection<Author> _authors = [];
        [ObservableProperty] private ObservableCollection<Category> _categories = [];
        [ObservableProperty] private ObservableCollection<Publisher> _publishers = [];

        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedMaterialType = AllTypes;
        [ObservableProperty] private string _selectedSort = "Title";
        [ObservableProperty] private int? _selectedAuthorId;
        [ObservableProperty] private int? _selectedCategoryId;
        [ObservableProperty] private int? _selectedPublisherId;
        [ObservableProperty] private ObservableCollection<DepartmentCategory> _departments = [];
        [ObservableProperty] private int? _selectedDepartmentId;
        [ObservableProperty] private bool _availableOnly;
        [ObservableProperty] private bool _newArrivalsOnly;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        private CatalogRow? _selectedBook;

        [ObservableProperty] private string _pageSummary = string.Empty;
        [ObservableProperty] private bool _isEmpty;
        [ObservableProperty] private bool _canManage;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
        [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
        private int _pageCount = 1;

        public bool HasSelection => SelectedBook != null;

        public BookCatalogViewModel(
            ICatalogService catalogService,
            IAuthenticationService authService,
            IPermissionService permissionService,
            ICatalogDialogService dialogService,
            IUserPromptService promptService)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            CanManage = await _permissionService.HasAnyAsync(Permissions.ManageBooks);
            await RefreshAsync();
            _isReady = true;
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedMaterialTypeChanged(string value) => FilterChanged();
        partial void OnSelectedSortChanged(string value) => FilterChanged();
        partial void OnSelectedAuthorIdChanged(int? value) => FilterChanged();
        partial void OnSelectedCategoryIdChanged(int? value) => FilterChanged();
        partial void OnSelectedPublisherIdChanged(int? value) => FilterChanged();
        partial void OnSelectedDepartmentIdChanged(int? value) => FilterChanged();
        partial void OnNewArrivalsOnlyChanged(bool value) => FilterChanged();
        partial void OnAvailableOnlyChanged(bool value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(() => LoadPageAsync(1), SearchFailure);
            }
        }

        private async Task LoadFiltersAsync()
        {
            // One database context runs one query at a time.
            Authors = new ObservableCollection<Author>(await _catalogService.GetAllAuthorsAsync());
            Categories = new ObservableCollection<Category>(await _catalogService.GetAllCategoriesAsync());
            Departments = new ObservableCollection<DepartmentCategory>(await _catalogService.GetAllDepartmentCategoriesAsync());
            Publishers = new ObservableCollection<Publisher>(await _catalogService.GetAllPublishersAsync());
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(async () =>
        {
            await LoadFiltersAsync();
            await LoadPageAsync(_page);
        }, SearchFailure);

        private async Task LoadPageAsync(int page)
        {
            var selectedId = SelectedBook?.Id;
            var result = await _catalogService.SearchCatalogAsync(new CatalogSearch
            {
                Text = SearchText,
                MaterialType = Enum.TryParse<MaterialType>(SelectedMaterialType, out var type) ? type : null,
                AuthorId = SelectedAuthorId,
                CategoryId = SelectedCategoryId,
                PublisherId = SelectedPublisherId,
                AvailableOnly = AvailableOnly,
                DepartmentCategoryId = SelectedDepartmentId,
                PurchasedSince = NewArrivalsOnly ? DateTime.Today.AddMonths(-await _catalogService.GetNewArrivalMonthsAsync()) : null,
                Sort = (CatalogSort)Math.Max(0, SortOptions.ToList().IndexOf(SelectedSort)),
                Page = page
            });
            _page = result.Page;
            Books = new ObservableCollection<CatalogRow>(result.Items.Select(book => new CatalogRow(book)));
            SelectedBook = Books.FirstOrDefault(book => book.Id == selectedId) ?? Books.FirstOrDefault();
            PageCount = result.PageCount;
            NextPageCommand.NotifyCanExecuteChanged();
            PreviousPageCommand.NotifyCanExecuteChanged();
            PageSummary = $"Page {result.Page} of {result.PageCount}, {result.TotalCount} title(s)";
            IsEmpty = result.TotalCount == 0;
        }

        private bool CanGoForward() => _page < PageCount;
        private bool CanGoBack() => _page > 1;

        [RelayCommand(CanExecute = nameof(CanGoForward))]
        private Task NextPageAsync() => RunAsync(() => LoadPageAsync(_page + 1), SearchFailure);

        [RelayCommand(CanExecute = nameof(CanGoBack))]
        private Task PreviousPageAsync() => RunAsync(() => LoadPageAsync(_page - 1), SearchFailure);

        [RelayCommand]
        private async Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedMaterialType = AllTypes;
            SelectedSort = "Title";
            SelectedAuthorId = SelectedCategoryId = SelectedPublisherId = SelectedDepartmentId = null;
            AvailableOnly = NewArrivalsOnly = false;
            _isReady = true;
            await RunAsync(() => LoadPageAsync(1), SearchFailure);
        }

        [RelayCommand]
        private Task AddBookAsync() => ShowFormAsync(null, "The material was added to the catalog. Add its copies next.");

        [RelayCommand]
        private Task EditBookAsync(CatalogRow? book) =>
            book == null ? Task.CompletedTask : ShowFormAsync(book.Id, "The material was updated.");

        private async Task ShowFormAsync(int? bookId, string message)
        {
            if (await _dialogService.ShowMaterialFormAsync(bookId))
            {
                await RefreshAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand]
        private async Task ManageCopiesAsync(CatalogRow? book)
        {
            if (book != null && await _dialogService.ShowCopiesAsync(book.Id))
            {
                await RunAsync(() => LoadPageAsync(_page), SearchFailure);
            }
        }

        [RelayCommand]
        private async Task DeleteBookAsync(CatalogRow? book)
        {
            if (book == null)
            {
                return;
            }

            var reason = _promptService.AskForText(
                "Archive material",
                $"'{book.Title}' and its {book.TotalCopies} copy(ies) will leave the catalog. The history is kept.",
                "Reason",
                "Archive",
                isDangerous: true);
            if (reason == null)
            {
                return;
            }

            await RunAsync(async () =>
            {
                await _catalogService.DeleteBookAsync(book.Id, reason, _authService.RequireUserId());
                await LoadPageAsync(_page);
                StatusMessage = $"'{book.Title}' was archived.";
            }, "The material was not archived.");
        }
    }
}
