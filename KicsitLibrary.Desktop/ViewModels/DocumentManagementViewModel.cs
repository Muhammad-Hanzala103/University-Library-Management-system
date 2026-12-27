using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class DocumentManagementViewModel : PageViewModel, INavigationTarget
{
    private readonly IDocumentService _documentService;
    private readonly IDocumentDialogService _dialogService;
    private readonly IUserPromptService _promptService;

    public IReadOnlyList<string> DocumentTypeOptions { get; } =
        ["All", .. Enum.GetNames<DocumentType>().Select(Labels.Split)];

    public IReadOnlyList<string> ActiveStatusOptions { get; } =
        ["All", "Active", "Inactive"];

    [ObservableProperty] private ObservableCollection<DocumentListItem> _documents = [];
    [ObservableProperty] private string _resultSummary = string.Empty;
    [ObservableProperty] private ObservableCollection<DocumentTypeSummary> _summary = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ViewDetailsCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenDocumentCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyToCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreSelectedCommand))]
    private DocumentListItem? _selectedDocument;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _selectedDocumentType = "All";
    [ObservableProperty] private string _selectedActiveStatus = "All";
    [ObservableProperty] private string _uploadedBy = string.Empty;
    [ObservableProperty] private DateTime? _fromDate;
    [ObservableProperty] private DateTime? _toDate;
    [ObservableProperty] private bool _expiredOnly;
    [ObservableProperty] private bool _missingFileOnly;
    [ObservableProperty] private string _relatedEntityType = string.Empty;
    [ObservableProperty] private string _relatedEntityIdText = string.Empty;

    public DocumentManagementViewModel(
        IDocumentService documentService,
        IDocumentDialogService dialogService,
        IUserPromptService promptService)
    {
        _documentService = documentService;
        _dialogService = dialogService;
        _promptService = promptService;
    }

    public Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

    private bool HasActiveSelection() => SelectedDocument is { ActiveStatus: not "Inactive" };
    private bool HasInactiveSelection() => SelectedDocument is { ActiveStatus: "Inactive" };
    private bool HasSelection() => SelectedDocument != null;

    [RelayCommand]
    public Task RefreshAsync() => RunAsync(LoadAsync, "The documents could not be loaded.");

    private async Task LoadAsync()
    {
        var selectedId = SelectedDocument?.DocumentUploadId;
        Documents = new ObservableCollection<DocumentListItem>(
            await _documentService.GetDocumentsAsync(new DocumentFilter
            {
                SearchText = SearchText,
                DocumentType = SelectedDocumentType == "All" ? string.Empty : SelectedDocumentType.Replace(" ", string.Empty),
                ActiveStatus = SelectedActiveStatus == "All" ? string.Empty : SelectedActiveStatus,
                UploadedBy = UploadedBy,
                FromDate = FromDate,
                ToDate = ToDate,
                ExpiredOnly = ExpiredOnly,
                MissingFileOnly = MissingFileOnly,
                RelatedEntityType = RelatedEntityType,
                RelatedEntityId = int.TryParse(RelatedEntityIdText, out var id) ? id : null
            }));
        SelectedDocument = Documents.FirstOrDefault(item => item.DocumentUploadId == selectedId);
        ResultSummary = $"{Documents.Count} document(s)";
        Summary = new ObservableCollection<DocumentTypeSummary>(
            await _documentService.GetDocumentSummaryAsync());
    }

    [RelayCommand]
    private async Task UploadDocumentAsync()
    {
        if (await _dialogService.ShowUploadAsync())
        {
            await RefreshAsync();
            StatusMessage = "The document was uploaded.";
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ViewDetailsAsync() => _dialogService.ShowDetailsAsync(SelectedDocument!.DocumentUploadId);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task OpenDocumentAsync() => RunAsync(async () =>
    {
        var result = await _documentService.OpenDocumentAsync(SelectedDocument!.DocumentUploadId);
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }, "The document could not be opened.");

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task CopyToAsync()
    {
        if (DocumentCopy.ChooseFolder(SelectedDocument!.OriginalFileName) is { } folder)
        {
            await RunAsync(async () =>
            {
                var result = await _documentService.CopyDocumentToAsync(SelectedDocument!.DocumentUploadId, folder);
                Report(result.Succeeded, $"The document was copied as {result.FileName}.", result.ErrorMessage ?? result.Message);
            }, "The document was not copied.");
        }
    }

    [RelayCommand(CanExecute = nameof(HasActiveSelection))]
    private Task DeleteSelectedAsync()
    {
        var document = SelectedDocument!;
        var reason = _promptService.AskForText(
            "Archive document",
            $"{document.DocumentTitle} will leave the active list. The stored file is kept.",
            "Reason",
            "Archive",
            isDangerous: true);
        return reason == null
            ? Task.CompletedTask
            : RunAsync(async () =>
            {
                var result = await _documentService.SoftDeleteDocumentAsync(document.DocumentUploadId, reason);
                await LoadAsync();
                Report(result.Succeeded, $"{document.DocumentTitle} was archived.", result.ErrorMessage ?? result.Message);
            }, "The document was not archived.");
    }

    [RelayCommand(CanExecute = nameof(HasInactiveSelection))]
    private Task RestoreSelectedAsync() => RunAsync(async () =>
    {
        var document = SelectedDocument!;
        var result = await _documentService.RestoreDocumentAsync(document.DocumentUploadId);
        await LoadAsync();
        Report(result.Succeeded, $"{document.DocumentTitle} was restored.", result.ErrorMessage ?? result.Message);
    }, "The document was not restored.");

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        SearchText = UploadedBy = RelatedEntityType = RelatedEntityIdText = string.Empty;
        SelectedDocumentType = SelectedActiveStatus = "All";
        FromDate = ToDate = null;
        ExpiredOnly = MissingFileOnly = false;
        return RefreshAsync();
    }
}

internal static class DocumentCopy
{
    /// <summary>Asks where a copy should be saved. Returns null when the person cancels.</summary>
    public static string? ChooseFolder(string fileName)
    {
        var dialog = new OpenFolderDialog { Title = $"Choose a folder for {fileName}" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
