using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One entry of a list on the categories window. Id 0 stands for a main category without a parent.</summary>
    public sealed record CategoryRow(int Id, string Name, string? Description = null, int? ParentId = null, string? ParentName = null)
    {
        public string Details => ParentName == null ? Description ?? string.Empty : $"Part of {ParentName}. {Description}".Trim();
    }

    /// <summary>The three lists that group the material: departments, subject categories and literature types.</summary>
    public partial class CategoriesViewModel : PageViewModel
    {
        public const string DepartmentList = "Departments";
        public const string SubjectList = "Subject categories";
        public const string LiteratureList = "Literature types";
        private const string LoadFailure = "The list could not be loaded.";
        private static readonly CategoryRow NoParent = new(0, "None");

        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IUserPromptService _promptService;
        private IReadOnlyList<CategoryRow> _allRows = [];

        public IReadOnlyList<string> Lists { get; } = [DepartmentList, SubjectList, LiteratureList];
        public ObservableCollection<CategoryRow> Rows { get; } = [];
        public ObservableCollection<CategoryRow> Parents { get; } = [NoParent];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasParents))]
        [NotifyPropertyChangedFor(nameof(FormTitle))]
        [NotifyPropertyChangedFor(nameof(ListHelp))]
        private string _selectedList = DepartmentList;

        [ObservableProperty] private string _searchText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormTitle))]
        private CategoryRow? _editing;

        [ObservableProperty] private string _name = string.Empty;
        [ObservableProperty] private string _description = string.Empty;
        // Refilling the choices clears the selection for a moment, so the value may be empty.
        [ObservableProperty] private int? _parentId = 0;
        [ObservableProperty] private string _duplicateNotice = string.Empty;

        public bool HasParents => SelectedList == SubjectList;

        public string FormTitle => (Editing == null ? "Add " : "Edit ") + SelectedList switch
        {
            DepartmentList => "department",
            SubjectList => "subject category",
            _ => "literature type"
        };

        public string ListHelp => SelectedList switch
        {
            DepartmentList => "For example CS or CE. Unique titles are counted for each department.",
            SubjectList => "Subjects of the material. A subject may belong to a main category.",
            _ => "For example Urdu, English, History or Islam."
        };

        public CategoriesViewModel(ICatalogService catalogService, IAuthenticationService authService, IUserPromptService promptService)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _ = RunAsync(LoadAsync, LoadFailure);
        }

        partial void OnSelectedListChanged(string value)
        {
            ClearForm();
            SearchText = string.Empty;
            _ = RunAsync(LoadAsync, LoadFailure);
        }

        partial void OnSearchTextChanged(string value) => ApplyFilter();

        partial void OnNameChanged(string value)
        {
            var match = _allRows.FirstOrDefault(row =>
                row.Id != Editing?.Id && row.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
            DuplicateNotice = match == null ? string.Empty : $"{match.Name} is already in this list.";
        }

        private async Task LoadAsync()
        {
            switch (SelectedList)
            {
                case DepartmentList:
                    _allRows = (await _catalogService.GetAllDepartmentCategoriesAsync())
                        .Select(item => new CategoryRow(item.Id, item.Name, item.Description)).ToList();
                    break;
                case LiteratureList:
                    _allRows = (await _catalogService.GetAllLiteratureCategoriesAsync())
                        .Select(item => new CategoryRow(item.Id, item.Name, item.Description)).ToList();
                    break;
                default:
                    var categories = (await _catalogService.GetAllCategoriesAsync()).ToList();
                    var names = categories.ToDictionary(item => item.Id, item => item.Name);

                    // Every main category is followed by the categories that belong to it.
                    _allRows = categories
                        .Select(item => new CategoryRow(
                            item.Id, item.Name, item.Description, item.ParentCategoryId,
                            item.ParentCategoryId is { } parent ? names.GetValueOrDefault(parent) : null))
                        .OrderBy(row => row.ParentName ?? row.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(row => row.ParentName != null)
                        .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var selected = ParentId ?? 0;
                    Parents.Clear();
                    foreach (var row in _allRows.Where(row => row.ParentId == null).Prepend(NoParent))
                    {
                        Parents.Add(row);
                    }

                    ParentId = selected;
                    break;
            }

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var term = SearchText.Trim();
            Rows.Clear();
            foreach (var row in _allRows.Where(row =>
                         term.Length == 0 ||
                         new[] { row.Name, row.Description, row.ParentName }
                             .Any(text => text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)))
            {
                Rows.Add(row);
            }
        }

        [RelayCommand]
        private void Edit(CategoryRow? row)
        {
            if (row == null)
            {
                return;
            }

            Editing = row;
            Name = row.Name;
            Description = row.Description ?? string.Empty;
            ParentId = row.ParentId ?? 0;
        }

        [RelayCommand]
        private void ClearForm()
        {
            Editing = null;
            Name = Description = string.Empty;
            ParentId = 0;
        }

        [RelayCommand]
        private Task SaveAsync() => RunAsync(async () =>
        {
            var name = Name.Trim();
            if (name.Length == 0)
            {
                ErrorMessage = "The name is required.";
                return;
            }

            if (DuplicateNotice.Length > 0)
            {
                ErrorMessage = DuplicateNotice;
                return;
            }

            var description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
            var id = Editing?.Id ?? 0;
            switch (SelectedList)
            {
                case DepartmentList:
                    await StoreAsync(id, name, description, _catalogService.GetAllDepartmentCategoriesAsync, _catalogService.AddDepartmentCategoryAsync, _catalogService.UpdateDepartmentCategoryAsync,
                        (item, itemName, text) => { item.Name = itemName; item.Description = text; });
                    break;
                case LiteratureList:
                    await StoreAsync(id, name, description, _catalogService.GetAllLiteratureCategoriesAsync, _catalogService.AddLiteratureCategoryAsync, _catalogService.UpdateLiteratureCategoryAsync,
                        (item, itemName, text) => { item.Name = itemName; item.Description = text; });
                    break;
                default:
                    var parent = ParentId is 0 ? null : ParentId;
                    await StoreAsync(id, name, description, _catalogService.GetAllCategoriesAsync, _catalogService.AddCategoryAsync, _catalogService.UpdateCategoryAsync,
                        (item, itemName, text) => { item.Name = itemName; item.Description = text; item.ParentCategoryId = parent; });
                    break;
            }

            ClearForm();
            await LoadAsync();
            StatusMessage = $"{name} was saved.";
        }, "The entry was not saved.");

        private static async Task StoreAsync<T>(
            int id,
            string name,
            string? description,
            Func<Task<IEnumerable<T>>> load,
            Func<T, Task> add,
            Func<T, Task> update,
            Action<T, string, string?> fill) where T : EntityBase, new()
        {
            // A separate object is saved, so a rejected change never reaches the list.
            var item = new T();
            if (id != 0)
            {
                var saved = (await load()).First(entry => entry.Id == id);
                item.Id = id;
                item.CreatedAt = saved.CreatedAt;
                item.TenantId = saved.TenantId;
            }

            fill(item, name, description);
            await (id == 0 ? add(item) : update(item));
        }

        [RelayCommand]
        private async Task ArchiveAsync(CategoryRow? row)
        {
            if (row == null ||
                !_promptService.Confirm("Archive entry", $"'{row.Name}' will leave the lists.", "Archive", isDangerous: true))
            {
                return;
            }

            await RunAsync(async () =>
            {
                var userId = _authService.RequireUserId();
                const string reason = "Archived in the category lists";
                await (SelectedList switch
                {
                    DepartmentList => _catalogService.DeleteDepartmentCategoryAsync(row.Id, reason, userId),
                    LiteratureList => _catalogService.DeleteLiteratureCategoryAsync(row.Id, reason, userId),
                    _ => _catalogService.DeleteCategoryAsync(row.Id, reason, userId)
                });
                ClearForm();
                await LoadAsync();
                StatusMessage = $"{row.Name} was archived.";
            }, "The entry was not archived.");
        }
    }
}
