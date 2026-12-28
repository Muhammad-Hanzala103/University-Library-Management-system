using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class AuthorViewModel : ObservableObject
    {
        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IUserPromptService _promptService;

        [ObservableProperty]
        private ObservableCollection<Author> _authors = new();

        private readonly System.Collections.Generic.List<Author> _allAuthors = new();

        [ObservableProperty]
        private string _searchText = string.Empty;

        [ObservableProperty]
        private Author? _selectedAuthor;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private string _alternateName = string.Empty;

        [ObservableProperty]
        private string _biography = string.Empty;

        [ObservableProperty]
        private string _language = string.Empty;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormTitle))]
        [NotifyPropertyChangedFor(nameof(MergeTargets))]
        private bool _isEditMode;

        [ObservableProperty]
        private string _statusMessage = string.Empty;

        [ObservableProperty]
        private string _duplicateNotice = string.Empty;

        [ObservableProperty]
        private int? _mergeTargetId;

        /// <summary>The other authors, one of which can take over the titles of the edited one.</summary>
        public System.Collections.Generic.IReadOnlyList<Author> MergeTargets =>
            _allAuthors.FindAll(author => author.Id != SelectedAuthor?.Id);

        partial void OnNameChanged(string value)
        {
            var match = _allAuthors.Find(author =>
                author.Id != SelectedAuthor?.Id && author.Name.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
            DuplicateNotice = match == null ? string.Empty : $"{match.Name} is already in the list.";
        }

        [RelayCommand]
        private async Task MergeAsync()
        {
            ErrorMessage = StatusMessage = string.Empty;
            var author = SelectedAuthor;
            var target = _allAuthors.Find(item => item.Id == MergeTargetId);
            if (author == null || target == null)
            {
                ErrorMessage = "Choose the author entry that should stay.";
                return;
            }

            if (!_promptService.Confirm(
                    "Merge authors",
                    $"All titles of '{author.Name}' will belong to '{target.Name}', and '{author.Name}' will be archived.",
                    "Merge",
                    isDangerous: true))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var titles = await _catalogService.MergeAuthorsAsync(author.Id, target.Id, _authService.RequireUserId());
                ClearForm();
                await LoadAuthorsAsync();
                StatusMessage = $"{titles} title(s) moved to {target.Name}.";
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The authors were not merged. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        public string FormTitle => IsEditMode ? "Edit author" : "New author";

        public AuthorViewModel(ICatalogService catalogService, IAuthenticationService authService, IUserPromptService promptService)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _ = LoadAuthorsAsync();
        }

        public async Task LoadAuthorsAsync()
        {
            IsBusy = true;
            try
            {
                var authorsList = await _catalogService.GetAllAuthorsAsync();
                _allAuthors.Clear();
                _allAuthors.AddRange(authorsList);
                ApplyFilter();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to load authors: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        partial void OnSearchTextChanged(string value)
        {
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            Authors.Clear();
            var query = SearchText?.Trim() ?? string.Empty;
            foreach (var author in _allAuthors)
            {
                if (string.IsNullOrEmpty(query) ||
                    author.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    (author.AlternateName != null && author.AlternateName.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                    (author.Language != null && author.Language.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    Authors.Add(author);
                }
            }
        }

        [RelayCommand]
        private void SelectAuthorForEdit(Author? author)
        {
            if (author == null) return;
            
            SelectedAuthor = author;
            Name = author.Name;
            AlternateName = author.AlternateName ?? string.Empty;
            Biography = author.Biography ?? string.Empty;
            Language = author.Language ?? string.Empty;
            MergeTargetId = null;
            DuplicateNotice = StatusMessage = string.Empty;
            IsEditMode = true;
            OnPropertyChanged(nameof(MergeTargets));
            ErrorMessage = string.Empty;
        }

        [RelayCommand]
        private void ClearForm()
        {
            SelectedAuthor = null;
            Name = string.Empty;
            AlternateName = string.Empty;
            Biography = string.Empty;
            Language = string.Empty;
            MergeTargetId = null;
            IsEditMode = false;
            ErrorMessage = string.Empty;
        }

        [RelayCommand]
        private async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                ErrorMessage = "Author name is required.";
                return;
            }

            IsBusy = true;
            ErrorMessage = string.Empty;

            try
            {
                if (IsEditMode && SelectedAuthor != null)
                {
                    SelectedAuthor.Name = Name.Trim();
                    SelectedAuthor.AlternateName = string.IsNullOrWhiteSpace(AlternateName) ? null : AlternateName.Trim();
                    SelectedAuthor.Biography = string.IsNullOrWhiteSpace(Biography) ? null : Biography.Trim();
                    SelectedAuthor.Language = string.IsNullOrWhiteSpace(Language) ? null : Language.Trim();

                    await _catalogService.UpdateAuthorAsync(SelectedAuthor);
                }
                else
                {
                    var newAuthor = new Author
                    {
                        Name = Name.Trim(),
                        AlternateName = string.IsNullOrWhiteSpace(AlternateName) ? null : AlternateName.Trim(),
                        Biography = string.IsNullOrWhiteSpace(Biography) ? null : Biography.Trim(),
                        Language = string.IsNullOrWhiteSpace(Language) ? null : Language.Trim(),
                        ActiveStatus = true
                    };

                    await _catalogService.AddAuthorAsync(newAuthor);
                }

                ClearForm();
                await LoadAuthorsAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to save author: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task DeleteAsync(Author? author)
        {
            if (author == null) return;
            if (!_promptService.Confirm("Archive author", $"'{author.Name}' will be removed from the lists.", "Archive", isDangerous: true)) return;

            var currentUserId = _authService.RequireUserId();

            IsBusy = true;
            ErrorMessage = string.Empty;

            try
            {
                await _catalogService.DeleteAuthorAsync(author.Id, "Deleted via admin portal", currentUserId);
                ClearForm();
                await LoadAuthorsAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to delete author: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
