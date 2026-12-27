using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One copy in the list. Only selected copies are printed.</summary>
    public sealed partial class LabelRow(BookCopy copy, BookMaster? book, Action onChanged) : ObservableObject
    {
        public BookLabel Label { get; } = new(
            copy.AccessionNumber,
            book?.Title ?? string.Empty,
            string.Join("  ", new[]
            {
                book?.CallNumber ?? book?.DeweyNumber,
                string.IsNullOrWhiteSpace(copy.RackNumber) ? null : $"Rack {copy.RackNumber}",
                string.IsNullOrWhiteSpace(copy.ShelfNumber) ? null : $"Shelf {copy.ShelfNumber}"
            }.Where(text => !string.IsNullOrWhiteSpace(text))));

        public string AccessionNumber => Label.AccessionNumber;
        public string Title => Label.Title;
        public string Shelf => Label.Shelf;

        [ObservableProperty] private bool _isSelected = true;

        partial void OnIsSelectedChanged(bool value) => onChanged();
    }

    /// <summary>Finds copies and prints a barcode label for each of them.</summary>
    public partial class LabelPrintViewModel : PageViewModel, IDialogViewModel
    {
        private readonly ICatalogService _catalogService;
        private bool _isLoading;

        public event Action<bool>? CloseRequested;

        public ObservableCollection<LabelRow> Copies { get; } = [];
        public IReadOnlyList<LabelLayout> Layouts => LabelLayout.All;

        [ObservableProperty] private string _fromNumber = string.Empty;
        [ObservableProperty] private string _toNumber = string.Empty;
        [ObservableProperty] private DateTime? _addedSince;
        [ObservableProperty] private LabelLayout _selectedLayout = LabelLayout.All[0];
        [ObservableProperty] private string _firstPosition = "1";
        [ObservableProperty] private ImageSource? _preview;
        [ObservableProperty] private string _summary = string.Empty;
        [ObservableProperty] private string _warning = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(PrintCommand))]
        private bool _canPrint;

        public LabelPrintViewModel(ICatalogService catalogService, IReadOnlyList<BookCopy> copies, BookMaster? book = null)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            Load(copies, book);
        }

        partial void OnSelectedLayoutChanged(LabelLayout value) => Refresh();
        partial void OnFirstPositionChanged(string value) => Refresh();

        private void Load(IReadOnlyList<BookCopy> copies, BookMaster? book)
        {
            _isLoading = true;
            Copies.Clear();
            foreach (var copy in copies)
            {
                Copies.Add(new LabelRow(copy, copy.BookMaster ?? book, Refresh));
            }

            _isLoading = false;
            Refresh();
        }

        private LabelSheet CreateSheet() => new(
            SelectedLayout,
            Copies.Where(copy => copy.IsSelected).Select(copy => copy.Label).ToList(),
            UiPreferences.Current.LibraryName,
            int.TryParse(FirstPosition, out var position) ? position : 1);

        private void Refresh()
        {
            if (_isLoading)
            {
                return;
            }

            var selected = Copies.Count(copy => copy.IsSelected);
            var isPositionValid = int.TryParse(FirstPosition, out var position) && position >= 1 && position <= SelectedLayout.LabelsPerPage;
            var sheet = CreateSheet();
            Preview = sheet.CreatePreview();
            Summary = selected == 0 ? "No copy is selected." : $"{selected:N0} label(s) on {sheet.PageCount:N0} page(s).";
            var unreadable = Copies.Where(copy => copy.IsSelected && !BarcodeGenerator.CanEncode(copy.AccessionNumber)).ToList();
            Warning = !isPositionValid
                ? $"The first free label must be from 1 to {SelectedLayout.LabelsPerPage}."
                : unreadable.Count > 0
                    ? $"{unreadable.Count} number(s) such as {unreadable[0].AccessionNumber} have characters that a barcode cannot hold. They are printed as text only."
                    : string.Empty;
            CanPrint = selected > 0 && isPositionValid;
        }

        [RelayCommand]
        private Task FindCopiesAsync() => RunAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(FromNumber) && string.IsNullOrWhiteSpace(ToNumber) && AddedSince == null)
            {
                ErrorMessage = "Enter an accession number range or the day the copies were added.";
                return;
            }

            var copies = await _catalogService.GetCopiesForLabelsAsync(FromNumber, ToNumber, AddedSince);
            Load(copies, null);
            if (copies.Count == 0)
            {
                ErrorMessage = "No copy matches.";
            }
        }, "The copies could not be loaded.");

        [RelayCommand]
        private void SelectAll() => SetSelection(true);

        [RelayCommand]
        private void SelectNone() => SetSelection(false);

        private void SetSelection(bool isSelected)
        {
            _isLoading = true;
            foreach (var copy in Copies)
            {
                copy.IsSelected = isSelected;
            }

            _isLoading = false;
            Refresh();
        }

        [RelayCommand(CanExecute = nameof(CanPrint))]
        private void Print()
        {
            StatusMessage = ErrorMessage = string.Empty;
            try
            {
                if (CreateSheet().Print())
                {
                    StatusMessage = "The labels were sent to the printer. Print at 100 percent size and scan one label as a test.";
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The labels could not be printed. {ex.Message}";
            }
        }

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(true);
    }
}
