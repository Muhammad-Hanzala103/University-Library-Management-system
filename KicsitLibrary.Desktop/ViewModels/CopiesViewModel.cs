using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class CopiesViewModel : ObservableObject
    {
        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IUserPromptService _promptService;
        private readonly ICatalogDialogService _dialogService;
        
        public BookMaster BookMaster { get; }

        [ObservableProperty]
        private ObservableCollection<BookCopy> _copies = new();

        // New Copy Fields
        [ObservableProperty]
        private string _accessionNumber = string.Empty;

        [ObservableProperty]
        private string _barcode = string.Empty;

        [ObservableProperty]
        private string _qrCode = string.Empty;

        [ObservableProperty]
        private string _rackName = string.Empty;

        [ObservableProperty]
        private string _shelfName = string.Empty;

        [ObservableProperty]
        private string _rowNumber = string.Empty;

        [ObservableProperty]
        private string _customLocation = string.Empty;

        [ObservableProperty]
        private string _source = "Purchased";

        [ObservableProperty]
        private string _remarks = string.Empty;

        [ObservableProperty]
        private string _physicalCondition = "Normal";

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private string _statusMessage = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        public CopiesViewModel(ICatalogService catalogService, IAuthenticationService authService, IUserPromptService promptService, ICatalogDialogService dialogService, BookMaster bookMaster)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            BookMaster = bookMaster ?? throw new ArgumentNullException(nameof(bookMaster));

            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            IsBusy = true;
            try
            {
                await LoadCopiesAsync();
                await AutoGenerateAccessionCommand.ExecuteAsync(null);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The copies could not be prepared. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task LoadCopiesAsync()
        {
            IsBusy = true;
            try
            {
                var copiesList = await _catalogService.GetCopiesByBookIdAsync(BookMaster.Id);
                Copies.Clear();
                foreach (var copy in copiesList)
                {
                    Copies.Add(copy);
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to load copies: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task AutoGenerateAccessionAsync()
        {
            try
            {
                AccessionNumber = await _catalogService.AutoGenerateAccessionNumberAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to auto-generate accession number: {ex.Message}";
            }
        }

        [RelayCommand]
        private async Task AddCopyAsync()
        {
            ErrorMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(AccessionNumber))
            {
                ErrorMessage = "Accession Number is required.";
                return;
            }

            IsBusy = true;
            try
            {
                var isDuplicate = await _catalogService.IsAccessionNumberDuplicateAsync(AccessionNumber.Trim());
                if (isDuplicate)
                {
                    ErrorMessage = $"Accession Number '{AccessionNumber}' is already used. An archived copy also keeps its number.";
                    IsBusy = false;
                    return;
                }

                // Determine Copy Number
                var nextCopyNumber = Copies.Any() ? Copies.Max(c => c.CopyNumber) + 1 : 1;

                // Concatenate final location detail
                var place = string.Join(
                    ", ",
                    new[] { ("Rack", RackName), ("Shelf", ShelfName), ("Row", RowNumber) }
                        .Where(item => !string.IsNullOrWhiteSpace(item.Item2))
                        .Select(item => $"{item.Item1} {item.Item2.Trim()}"));
                var locationText = place.Length > 0 ? place : CustomLocation.Trim();

                var newCopy = new BookCopy
                {
                    AccessionNumber = AccessionNumber.Trim(),
                    BookMasterId = BookMaster.Id,
                    CopyNumber = nextCopyNumber,
                    Barcode = string.IsNullOrWhiteSpace(Barcode) ? AccessionNumber.Trim() : Barcode.Trim(),
                    QRCode = string.IsNullOrWhiteSpace(QrCode) ? null : QrCode.Trim(),
                    RackNumber = string.IsNullOrWhiteSpace(RackName) ? null : RackName.Trim(),
                    ShelfNumber = string.IsNullOrWhiteSpace(ShelfName) ? null : ShelfName.Trim(),
                    RowNumber = string.IsNullOrWhiteSpace(RowNumber) ? null : RowNumber.Trim(),
                    Location = locationText,
                    Source = string.IsNullOrWhiteSpace(Source) ? null : Source.Trim(),
                    Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
                    PhysicalCondition = PhysicalCondition,
                    AvailabilityStatus = BookStatus.Available
                };

                await _catalogService.AddCopyAsync(newCopy);

                // Clear input fields and refresh list
                Barcode = string.Empty;
                QrCode = string.Empty;
                RowNumber = string.Empty;
                CustomLocation = string.Empty;
                Source = "Purchased";
                Remarks = string.Empty;

                StatusMessage = $"Copy {newCopy.AccessionNumber} was added.";
                await LoadCopiesAsync();
                await AutoGenerateAccessionAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The copy was not added. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void PrintLabels()
        {
            ErrorMessage = StatusMessage = string.Empty;
            if (Copies.Count == 0)
            {
                ErrorMessage = "Add a copy first. Each copy gets its own label.";
                return;
            }

            _dialogService.ShowLabels(Copies.ToList(), BookMaster);
        }

        [RelayCommand]
        private async Task DeleteCopyAsync(BookCopy? copy)
        {
            if (copy == null) return;
            var reason = _promptService.AskForText(
                "Archive copy",
                $"Copy {copy.AccessionNumber} will leave the catalog. Its loan history is kept.",
                "Reason",
                "Archive",
                isDangerous: true);
            if (reason == null) return;

            IsBusy = true;
            ErrorMessage = string.Empty;

            try
            {
                var userId = _authService.RequireUserId();
                await _catalogService.DeleteCopyAsync(copy.Id, reason, userId);
                await LoadCopiesAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The copy was not archived. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
