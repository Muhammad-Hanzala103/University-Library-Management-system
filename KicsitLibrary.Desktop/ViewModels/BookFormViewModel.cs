using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public class AuthorSelection : ObservableObject
    {
        public Author Author { get; }
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
        public AuthorSelection(Author author, bool isSelected = false)
        {
            Author = author;
            IsSelected = isSelected;
        }
    }

    public partial class BookFormViewModel : ObservableObject, IDialogViewModel
    {
        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IBookMetadataService _metadataService;
        private readonly BookMaster? _editingBook;
        private readonly LiveCheck _titleCheck;

        [ObservableProperty]
        private string _windowTitle = "Add Material";

        // Dropdown data
        [ObservableProperty]
        private ObservableCollection<Publisher> _publishers = new();

        [ObservableProperty]
        private ObservableCollection<Category> _categories = new();

        [ObservableProperty]
        private ObservableCollection<DepartmentCategory> _departmentCategories = new();

        [ObservableProperty]
        private ObservableCollection<LiteratureCategory> _literatureCategories = new();

        [ObservableProperty]
        private ObservableCollection<AuthorSelection> _authors = new();

        public IReadOnlyList<MaterialType> MaterialTypes { get; } = Enum.GetValues<MaterialType>();

        [ObservableProperty]
        private MaterialType _selectedMaterialType = MaterialType.Book;

        // Form Fields
        [ObservableProperty]
        private string _title = string.Empty;

        [ObservableProperty]
        private string _titleNotice = string.Empty;

        partial void OnTitleChanged(string value)
        {
            if (!IsBusy)
            {
                _titleCheck.Request();
            }
        }

        // Choices as the library uses them. An older value stays in its list.
        public IReadOnlyList<string> Formats => MaterialOptions.Formats.With(_editingBook?.Format);
        public IReadOnlyList<string> Bindings => MaterialOptions.Bindings.With(_editingBook?.BindingType);
        public IReadOnlyList<string> Sources => MaterialOptions.Sources.With(_editingBook?.Source);
        public IReadOnlyList<string> Languages => MaterialOptions.Languages.With(_editingBook?.Language);
        public bool IsStoreRequired => Source == MaterialOptions.Purchased;

        [ObservableProperty]
        private string _subTitle = string.Empty;

        [ObservableProperty]
        private string _edition = string.Empty;

        [ObservableProperty]
        private int _selectedPublisherId;

        [ObservableProperty]
        private string _publicationPlace = string.Empty;

        [ObservableProperty]
        private int _publicationYear = DateTime.Now.Year;

        [ObservableProperty]
        private int? _copyrightYear;

        [ObservableProperty]
        private string _series = string.Empty;

        [ObservableProperty]
        private string _language = "English";

        [ObservableProperty]
        private string _format = "Book";

        [ObservableProperty]
        private string _bindingType = "Paper Back Binding";

        [ObservableProperty]
        private string _physicalDescription = string.Empty;

        [ObservableProperty]
        private string _keywords = string.Empty;

        [ObservableProperty]
        private string _notes = string.Empty;

        [ObservableProperty]
        private string _contents = string.Empty;

        [ObservableProperty]
        private string _isbn = string.Empty;

        [ObservableProperty]
        private string _issn = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsStoreRequired))]
        private string _source = MaterialOptions.Purchased;

        [ObservableProperty]
        private string _storeName = string.Empty;

        [ObservableProperty]
        private string _billNumber = string.Empty;

        [ObservableProperty]
        private string _bookCoverPath = string.Empty;

        [ObservableProperty]
        private int _selectedCategoryId;

        [ObservableProperty]
        private int _selectedDepartmentCategoryId;

        [ObservableProperty]
        private int _selectedLiteratureCategoryId;

        [ObservableProperty]
        private string _subject = string.Empty;

        [ObservableProperty]
        private string _classificationNumber = string.Empty;

        [ObservableProperty]
        private string _callNumber = string.Empty;

        [ObservableProperty]
        private string _deweyNumber = string.Empty;

        [ObservableProperty]
        private DateTime _purchaseDate = DateTime.Now;

        [ObservableProperty]
        private decimal _purchasePrice;

        [ObservableProperty]
        private string _invoiceFilePath = string.Empty;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        public event Action<bool>? CloseRequested;

        public BookFormViewModel(
            ICatalogService catalogService, 
            IAuthenticationService authService, 
            IBookMetadataService metadataService, 
            BookMaster? editingBook)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _metadataService = metadataService ?? throw new ArgumentNullException(nameof(metadataService));
            _editingBook = editingBook;
            _titleCheck = new LiveCheck(async () => TitleNotice = await _catalogService.FindSameTitleAsync(Title, _editingBook?.Id) ?? string.Empty);

            if (_editingBook != null)
            {
                WindowTitle = $"Edit: {_editingBook.Title}";
            }

            _ = InitializeFormAsync();
        }

        private async Task InitializeFormAsync()
        {
            IsBusy = true;
            try
            {
                // Fetch drop downs
                var publishersList = await _catalogService.GetAllPublishersAsync();
                var categoriesList = await _catalogService.GetAllCategoriesAsync();
                var deptsList = await _catalogService.GetAllDepartmentCategoriesAsync();
                var litsList = await _catalogService.GetAllLiteratureCategoriesAsync();
                var authorsList = await _catalogService.GetAllAuthorsAsync();

                Publishers = new ObservableCollection<Publisher>(publishersList);
                Categories = new ObservableCollection<Category>(categoriesList);
                DepartmentCategories = new ObservableCollection<DepartmentCategory>(deptsList);
                LiteratureCategories = new ObservableCollection<LiteratureCategory>(litsList);

                // Populate authors list with selection helper
                var selectedAuthorIds = _editingBook?.BookAuthors.Select(ba => ba.AuthorId).ToList() ?? new List<int>();
                Authors.Clear();
                foreach (var author in authorsList)
                {
                    Authors.Add(new AuthorSelection(author, selectedAuthorIds.Contains(author.Id)));
                }

                OnPropertyChanged(nameof(VisibleAuthors));

                // If editing, map existing book properties
                if (_editingBook != null)
                {
                    Title = _editingBook.Title;
                    SubTitle = _editingBook.SubTitle ?? string.Empty;
                    Edition = _editingBook.Edition ?? string.Empty;
                    SelectedPublisherId = _editingBook.PublisherId;
                    PublicationPlace = _editingBook.PublicationPlace ?? string.Empty;
                    PublicationYear = _editingBook.PublicationYear;
                    CopyrightYear = _editingBook.CopyrightYear;
                    Series = _editingBook.Series ?? string.Empty;
                    Language = _editingBook.Language ?? "English";
                    Format = _editingBook.Format ?? string.Empty;
                    BindingType = _editingBook.BindingType ?? string.Empty;
                    PhysicalDescription = _editingBook.PhysicalDescription ?? string.Empty;
                    Keywords = _editingBook.Keywords ?? string.Empty;
                    Notes = _editingBook.Notes ?? string.Empty;
                    Contents = _editingBook.Contents ?? string.Empty;
                    Isbn = _editingBook.ISBN ?? string.Empty;
                    Issn = _editingBook.ISSN ?? string.Empty;
                    Source = _editingBook.Source ?? string.Empty;
                    StoreName = _editingBook.StoreName ?? _editingBook.Supplier ?? string.Empty;
                    BillNumber = _editingBook.BillNumber ?? string.Empty;
                    BookCoverPath = _editingBook.BookImage ?? string.Empty;
                    SelectedCategoryId = _editingBook.CategoryId;
                    SelectedDepartmentCategoryId = _editingBook.DepartmentCategoryId;
                    SelectedLiteratureCategoryId = _editingBook.LiteratureCategoryId;
                    Subject = _editingBook.Subject ?? string.Empty;
                    ClassificationNumber = _editingBook.ClassificationNumber ?? string.Empty;
                    CallNumber = _editingBook.CallNumber ?? string.Empty;
                    DeweyNumber = _editingBook.DeweyNumber ?? string.Empty;
                    PurchaseDate = _editingBook.PurchaseDate;
                    PurchasePrice = _editingBook.PurchasePrice;
                    InvoiceFilePath = _editingBook.InvoiceFile ?? string.Empty;
                    SelectedMaterialType = _editingBook.MaterialType;
                }
                else
                {
                    // Set defaults for new book
                    SelectedPublisherId = Publishers.FirstOrDefault()?.Id ?? 0;
                    SelectedCategoryId = Categories.FirstOrDefault()?.Id ?? 0;
                    SelectedDepartmentCategoryId = DepartmentCategories.FirstOrDefault()?.Id ?? 0;
                    SelectedLiteratureCategoryId = LiteratureCategories.FirstOrDefault()?.Id ?? 0;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to initialize form: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        // Quick additions, so a new author or publisher does not interrupt the form.
        [ObservableProperty]
        private string _authorSearchText = string.Empty;

        [ObservableProperty]
        private string _newPublisherName = string.Empty;

        public IEnumerable<AuthorSelection> VisibleAuthors => Authors
            .Where(item => item.IsSelected || string.IsNullOrWhiteSpace(AuthorSearchText) ||
                           item.Author.Name.Contains(AuthorSearchText.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.IsSelected)
            .ThenBy(item => item.Author.Name);

        partial void OnAuthorSearchTextChanged(string value) => OnPropertyChanged(nameof(VisibleAuthors));

        [RelayCommand]
        private async Task AddAuthorAsync()
        {
            ErrorMessage = string.Empty;
            var name = AuthorSearchText.Trim();
            if (name.Length < 2)
            {
                ErrorMessage = "Type the author name first.";
                return;
            }

            try
            {
                var existing = Authors.FirstOrDefault(item => item.Author.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    var author = new Author { Name = name };
                    await _catalogService.AddAuthorAsync(author);
                    existing = new AuthorSelection(author);
                    Authors.Add(existing);
                }

                existing.IsSelected = true;
                AuthorSearchText = string.Empty;
                OnPropertyChanged(nameof(VisibleAuthors));
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The author was not added. {ex.Message}";
            }
        }

        [RelayCommand]
        private async Task AddPublisherAsync()
        {
            ErrorMessage = string.Empty;
            var name = NewPublisherName.Trim();
            if (name.Length < 2)
            {
                ErrorMessage = "Type the publisher name first.";
                return;
            }

            try
            {
                var existing = Publishers.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    existing = new Publisher { Name = name };
                    await _catalogService.AddPublisherAsync(existing);
                    Publishers.Add(existing);
                }

                SelectedPublisherId = existing.Id;
                NewPublisherName = string.Empty;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The publisher was not added. {ex.Message}";
            }
        }

        [RelayCommand]
        private void UploadCover()
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "Image Files (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
                Title = "Select Book Cover Image"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    var securePath = SecureUploadFile(openFileDialog.FileName, "Covers");
                    BookCoverPath = securePath;
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"Upload failed: {ex.Message}";
                }
            }
        }

        [RelayCommand]
        private void UploadInvoice()
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "Documents (*.pdf;*.jpg;*.jpeg;*.png)|*.pdf;*.jpg;*.jpeg;*.png",
                Title = "Select Invoice Document"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    var securePath = SecureUploadFile(openFileDialog.FileName, "Invoices");
                    InvoiceFilePath = securePath;
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"Upload failed: {ex.Message}";
                }
            }
        }

        private string SecureUploadFile(string sourceFilePath, string subFolder)
        {
            var fileInfo = new FileInfo(sourceFilePath);
            var maxFileSizeMb = 10; // Read from settings or use 10MB default
            var allowedSize = maxFileSizeMb * 1024 * 1024;

            if (fileInfo.Length > allowedSize)
            {
                throw new InvalidOperationException($"File size exceeds the limit of {maxFileSizeMb}MB.");
            }

            // Create target folder in local app data directory
            var appDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KicsitLibrary", "Uploads", subFolder);
            if (!Directory.Exists(appDataFolder))
            {
                Directory.CreateDirectory(appDataFolder);
            }

            var uniqueFileName = $"{Guid.NewGuid()}{fileInfo.Extension}";
            var destinationPath = Path.Combine(appDataFolder, uniqueFileName);

            File.Copy(sourceFilePath, destinationPath, true);
            return destinationPath;
        }

        [RelayCommand]
        private async Task SaveAsync()
        {
            ErrorMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(Title))
            {
                ErrorMessage = "Title is required.";
                return;
            }

            if (PublicationYear < 1000 || PublicationYear > DateTime.Now.Year + 1)
            {
                ErrorMessage = $"Publication year must be between 1000 and {DateTime.Now.Year + 1}.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(Isbn) && Isbn.Count(char.IsLetterOrDigit) is not (10 or 13))
            {
                ErrorMessage = "ISBN must have 10 or 13 characters.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(Issn) && Issn.Count(char.IsLetterOrDigit) != 8)
            {
                ErrorMessage = "ISSN must have 8 characters, for example 1234-5678.";
                return;
            }

            if (SelectedPublisherId == 0)
            {
                ErrorMessage = "Publisher is required.";
                return;
            }

            if (SelectedCategoryId == 0)
            {
                ErrorMessage = "Category is required.";
                return;
            }

            if (SelectedDepartmentCategoryId == 0)
            {
                ErrorMessage = "Department classification is required.";
                return;
            }

            if (SelectedLiteratureCategoryId == 0)
            {
                ErrorMessage = "Literature classification is required.";
                return;
            }

            var selectedAuthorIds = Authors.Where(a => a.IsSelected).Select(a => a.Author.Id).ToList();
            if (SelectedMaterialType == MaterialType.Book && !selectedAuthorIds.Any())
            {
                ErrorMessage = "At least one author must be selected.";
                return;
            }

            // A record from before this rule can still be corrected without its store.
            if (IsStoreRequired && string.IsNullOrWhiteSpace(StoreName) && _editingBook == null)
            {
                ErrorMessage = "Enter the store. It is required for purchased material.";
                return;
            }

            if (PurchasePrice < 0)
            {
                ErrorMessage = "Purchase price cannot be negative.";
                return;
            }

            await _titleCheck.StopAsync();
            IsBusy = true;
            try
            {
                var book = _editingBook ?? new BookMaster();

                book.Title = Title.Trim();
                book.SubTitle = string.IsNullOrWhiteSpace(SubTitle) ? null : SubTitle.Trim();
                book.Edition = string.IsNullOrWhiteSpace(Edition) ? null : Edition.Trim();
                book.PublisherId = SelectedPublisherId;
                book.PublicationPlace = string.IsNullOrWhiteSpace(PublicationPlace) ? null : PublicationPlace.Trim();
                book.PublicationYear = PublicationYear;
                book.CopyrightYear = CopyrightYear;
                book.Series = string.IsNullOrWhiteSpace(Series) ? null : Series.Trim();
                book.Language = string.IsNullOrWhiteSpace(Language) ? null : Language.Trim();
                book.Format = string.IsNullOrWhiteSpace(Format) ? null : Format.Trim();
                book.BindingType = string.IsNullOrWhiteSpace(BindingType) ? null : BindingType.Trim();
                book.PhysicalDescription = string.IsNullOrWhiteSpace(PhysicalDescription) ? null : PhysicalDescription.Trim();
                book.Keywords = string.IsNullOrWhiteSpace(Keywords) ? null : Keywords.Trim();
                book.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
                book.Contents = string.IsNullOrWhiteSpace(Contents) ? null : Contents.Trim();
                book.ISBN = string.IsNullOrWhiteSpace(Isbn) ? null : Isbn.Trim();
                book.ISSN = string.IsNullOrWhiteSpace(Issn) ? null : Issn.Trim();
                book.Source = string.IsNullOrWhiteSpace(Source) ? null : Source.Trim();
                book.StoreName = string.IsNullOrWhiteSpace(StoreName) ? null : StoreName.Trim();
                book.BillNumber = string.IsNullOrWhiteSpace(BillNumber) ? null : BillNumber.Trim();
                book.BookImage = string.IsNullOrWhiteSpace(BookCoverPath) ? null : BookCoverPath;
                book.CategoryId = SelectedCategoryId;
                book.DepartmentCategoryId = SelectedDepartmentCategoryId;
                book.LiteratureCategoryId = SelectedLiteratureCategoryId;
                book.Subject = string.IsNullOrWhiteSpace(Subject) ? null : Subject.Trim();
                book.ClassificationNumber = string.IsNullOrWhiteSpace(ClassificationNumber) ? null : ClassificationNumber.Trim();
                book.CallNumber = string.IsNullOrWhiteSpace(CallNumber) ? null : CallNumber.Trim();
                book.DeweyNumber = string.IsNullOrWhiteSpace(DeweyNumber) ? null : DeweyNumber.Trim();
                book.AccessionType ??= book.Source;
                book.PurchaseDate = PurchaseDate;
                book.PurchasePrice = PurchasePrice;
                book.Supplier ??= book.StoreName;
                book.InvoiceFile = string.IsNullOrWhiteSpace(InvoiceFilePath) ? null : InvoiceFilePath;
                if (_editingBook == null)
                {
                    book.Status = BookStatus.Available;
                }

                book.MaterialType = SelectedMaterialType;

                if (_editingBook != null)
                {
                    book.UpdatedByUserId = _authService.RequireUserId();
                    await _catalogService.UpdateBookAsync(book, selectedAuthorIds);
                }
                else
                {
                    book.CreatedByUserId = _authService.RequireUserId();
                    await _catalogService.AddBookAsync(book, selectedAuthorIds);
                }

                CloseRequested?.Invoke(true);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The material was not saved. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task FetchMetadataAsync()
        {
            ErrorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(Isbn))
            {
                ErrorMessage = "Please enter an ISBN to fetch metadata.";
                return;
            }

            await _titleCheck.StopAsync();
            IsBusy = true;
            try
            {
                var result = await _metadataService.FetchByIsbnAsync(Isbn);
                if (result == null)
                {
                    ErrorMessage = "No book details found for the entered ISBN.";
                    return;
                }

                if (!string.IsNullOrWhiteSpace(result.Title))
                {
                    Title = result.Title;
                }
                if (!string.IsNullOrWhiteSpace(result.SubTitle))
                {
                    SubTitle = result.SubTitle;
                }
                if (!string.IsNullOrWhiteSpace(result.Description))
                {
                    Notes = result.Description;
                }
                if (result.PublicationYear.HasValue)
                {
                    PublicationYear = result.PublicationYear.Value;
                }
                if (!string.IsNullOrWhiteSpace(result.Edition))
                {
                    Edition = result.Edition;
                }
                if (!string.IsNullOrWhiteSpace(result.Language))
                {
                    Language = result.Language;
                }

                // Match or create Publisher
                if (!string.IsNullOrWhiteSpace(result.Publisher))
                {
                    var matchedPub = Publishers.FirstOrDefault(p => p.Name.Equals(result.Publisher, StringComparison.OrdinalIgnoreCase));
                    if (matchedPub != null)
                    {
                        SelectedPublisherId = matchedPub.Id;
                    }
                    else
                    {
                        var newPub = new Publisher { Name = result.Publisher.Trim() };
                        await _catalogService.AddPublisherAsync(newPub);
                        Publishers.Add(newPub);
                        SelectedPublisherId = newPub.Id;
                    }
                }

                // Match or create Authors
                if (result.Authors.Any())
                {
                    foreach (var authorName in result.Authors)
                    {
                        var matchedAuthorSel = Authors.FirstOrDefault(a => a.Author.Name.Equals(authorName, StringComparison.OrdinalIgnoreCase));
                        if (matchedAuthorSel != null)
                        {
                            matchedAuthorSel.IsSelected = true;
                        }
                        else
                        {
                            var newAuthor = new Author { Name = authorName.Trim(), Biography = "Auto-created via ISBN metadata fetch" };
                            await _catalogService.AddAuthorAsync(newAuthor);
                            var selection = new AuthorSelection(newAuthor, true);
                            Authors.Add(selection);
                        }
                    }

                    OnPropertyChanged(nameof(VisibleAuthors));
                }

                // Download cover image if exists
                if (!string.IsNullOrWhiteSpace(result.CoverImageUrl))
                {
                    try
                    {
                        using var client = new HttpClient();
                        var imageBytes = await client.GetByteArrayAsync(result.CoverImageUrl);
                        var tempFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
                        await File.WriteAllBytesAsync(tempFile, imageBytes);
                        
                        var securePath = SecureUploadFile(tempFile, "Covers");
                        BookCoverPath = securePath;
                        
                        try
                        {
                            File.Delete(tempFile);
                        }
                        catch
                        {
                            // Ignore temp file deletion failure
                        }
                    }
                    catch (Exception ex)
                    {
                        ErrorMessage = $"Failed to download cover image: {ex.Message}";
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to fetch book metadata: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(false);
        }
    }
}
