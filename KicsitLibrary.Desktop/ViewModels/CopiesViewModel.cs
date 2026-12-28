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
        private string _libraryName = string.Empty;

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
        private BookStatus _status = BookStatus.Available;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEditing))]
        [NotifyPropertyChangedFor(nameof(FormTitle))]
        [NotifyPropertyChangedFor(nameof(SaveText))]
        [NotifyPropertyChangedFor(nameof(CanChangeStatus))]
        private BookCopy? _editing;

        private IReadOnlyList<RackSummary> _racks = [];

        public bool IsEditing => Editing != null;
        public string FormTitle => Editing == null ? "Add a copy" : $"Edit copy {Editing.AccessionNumber}";
        public string SaveText => Editing == null ? "Add Copy" : "Save Copy";

        /// <summary>Loans and reservations set their own status, so it cannot be changed here.</summary>
        public bool CanChangeStatus => Editing is { AvailabilityStatus: not (BookStatus.Issued or BookStatus.Reserved) };

        public IReadOnlyList<BookStatus> Statuses { get; } =
            [BookStatus.Available, BookStatus.Damaged, BookStatus.UnderRepair, BookStatus.Lost, BookStatus.Missing, BookStatus.Withdrawn];
        public IReadOnlyList<string> Conditions { get; } = ["Normal", "Minor damage", "Major damage", "Repaired"];
        public IReadOnlyList<string> Sources => MaterialOptions.Sources;
        public ObservableCollection<string> LibraryChoices { get; } = [];
        public ObservableCollection<string> RackChoices { get; } = [];
        public ObservableCollection<string> ShelfChoices { get; } = [];

        partial void OnLibraryNameChanged(string value) => UpdateRackChoices();
        partial void OnRackNameChanged(string value) => UpdateShelfChoices();

        private void UpdateRackChoices()
        {
            Fill(RackChoices, _racks.Where(rack => IsSame(rack.LibraryName, LibraryName)).Select(rack => rack.Name));
            UpdateShelfChoices();
        }

        private void UpdateShelfChoices() => Fill(
            ShelfChoices,
            _racks.Where(rack => IsSame(rack.LibraryName, LibraryName) && IsSame(rack.Name, RackName)).SelectMany(rack => rack.Shelves));

        private static bool IsSame(string? left, string? right) =>
            string.Equals(left?.Trim() ?? string.Empty, right?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        private static void Fill(ObservableCollection<string> list, IEnumerable<string> values)
        {
            var wanted = values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.SequenceEqual(wanted))
            {
                return;
            }

            list.Clear();
            foreach (var value in wanted)
            {
                list.Add(value);
            }
        }

        private async Task LoadRacksAsync()
        {
            _racks = await _catalogService.GetRackSummariesAsync();
            Fill(LibraryChoices, _racks.Select(rack => rack.LibraryName ?? string.Empty).Where(name => name.Length > 0));
            if (LibraryName.Length == 0 && LibraryChoices.Count == 1)
            {
                LibraryName = LibraryChoices[0];
            }

            UpdateRackChoices();
        }

        [RelayCommand]
        private void EditCopy(BookCopy? copy)
        {
            if (copy == null)
            {
                return;
            }

            ErrorMessage = StatusMessage = string.Empty;
            Editing = copy;
            AccessionNumber = copy.AccessionNumber;
            Barcode = copy.Barcode ?? string.Empty;
            QrCode = copy.QRCode ?? string.Empty;
            LibraryName = copy.LibraryName ?? string.Empty;
            RackName = copy.RackNumber ?? string.Empty;
            ShelfName = copy.ShelfNumber ?? string.Empty;
            RowNumber = copy.RowNumber ?? string.Empty;
            CustomLocation = ShelfPlace.Describe(copy.LibraryName, copy.RackNumber, copy.ShelfNumber, copy.RowNumber).Length == 0
                ? copy.Location ?? string.Empty
                : string.Empty;
            Source = copy.Source ?? string.Empty;
            PhysicalCondition = copy.PhysicalCondition;
            Remarks = copy.Remarks ?? string.Empty;
            Status = copy.AvailabilityStatus;
        }

        [RelayCommand]
        private async Task CancelEditAsync()
        {
            Editing = null;
            Barcode = QrCode = RowNumber = CustomLocation = Remarks = ErrorMessage = string.Empty;
            Source = "Purchased";
            PhysicalCondition = "Normal";
            Status = BookStatus.Available;
            await AutoGenerateAccessionAsync();
        }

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
                await LoadRacksAsync();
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
                var isDuplicate = await _catalogService.IsAccessionNumberDuplicateAsync(AccessionNumber.Trim(), Editing?.Id);
                if (isDuplicate)
                {
                    ErrorMessage = $"Accession Number '{AccessionNumber}' is already used. An archived copy also keeps its number.";
                    IsBusy = false;
                    return;
                }

                // Determine Copy Number
                var nextCopyNumber = Copies.Any() ? Copies.Max(c => c.CopyNumber) + 1 : 1;

                // Concatenate final location detail
                var place = ShelfPlace.Describe(LibraryName, RackName, ShelfName, RowNumber);
                var locationText = place.Length > 0 ? place : CustomLocation.Trim();

                // The list keeps its own objects. A rejected change must not stay on the screen as if it were saved.
                var isNew = Editing == null;
                var newCopy = new BookCopy
                {
                    Id = Editing?.Id ?? 0,
                    CreatedAt = Editing?.CreatedAt ?? DateTime.UtcNow,
                    TenantId = Editing?.TenantId ?? "default",
                    CurrentHolderType = Editing?.CurrentHolderType,
                    CurrentHolderId = Editing?.CurrentHolderId,
                    LastIssuedDate = Editing?.LastIssuedDate,
                    LastReceivedDate = Editing?.LastReceivedDate,
                    AccessionNumber = Editing?.AccessionNumber ?? AccessionNumber.Trim(),
                    BookMasterId = BookMaster.Id,
                    CopyNumber = Editing?.CopyNumber ?? nextCopyNumber,
                    LibraryName = string.IsNullOrWhiteSpace(LibraryName) ? null : LibraryName.Trim(),
                    Barcode = string.IsNullOrWhiteSpace(Barcode) ? AccessionNumber.Trim() : Barcode.Trim(),
                    QRCode = string.IsNullOrWhiteSpace(QrCode) ? null : QrCode.Trim(),
                    RackNumber = string.IsNullOrWhiteSpace(RackName) ? null : RackName.Trim(),
                    ShelfNumber = string.IsNullOrWhiteSpace(ShelfName) ? null : ShelfName.Trim(),
                    RowNumber = string.IsNullOrWhiteSpace(RowNumber) ? null : RowNumber.Trim(),
                    Location = locationText,
                    Source = string.IsNullOrWhiteSpace(Source) ? null : Source.Trim(),
                    Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
                    PhysicalCondition = PhysicalCondition,
                    AvailabilityStatus = Editing == null ? BookStatus.Available : CanChangeStatus ? Status : Editing.AvailabilityStatus
                };

                await (isNew ? _catalogService.AddCopyAsync(newCopy) : _catalogService.UpdateCopyAsync(newCopy));

                // Rack and shelf stay filled, because the next copy usually stands beside this one.
                Editing = null;
                Status = BookStatus.Available;
                PhysicalCondition = "Normal";
                Barcode = string.Empty;
                QrCode = string.Empty;
                RowNumber = string.Empty;
                CustomLocation = string.Empty;
                Source = "Purchased";
                Remarks = string.Empty;

                StatusMessage = $"Copy {newCopy.AccessionNumber} was {(isNew ? "added" : "saved")}.";
                await LoadCopiesAsync();
                await AutoGenerateAccessionAsync();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The copy was not saved. {ex.Message}";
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
