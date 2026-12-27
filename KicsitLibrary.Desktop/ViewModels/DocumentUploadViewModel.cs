using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class DocumentUploadViewModel(
    IDocumentService documentService,
    IAuthenticationService authenticationService) : PageViewModel, IDialogViewModel
{
    public event Action<bool>? CloseRequested;

    public IReadOnlyList<string> DocumentTypes { get; } =
        Enum.GetNames<DocumentType>().Select(Labels.Split).ToList();

    [ObservableProperty] private string _documentTitle = string.Empty;
    [ObservableProperty] private string _selectedDocumentType = Labels.Split(nameof(DocumentType.GeneralDocument));
    [ObservableProperty] private string _versionNumber = "1.0";
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _sourceFilePath = string.Empty;
    [ObservableProperty] private DateTime? _expiryDate;
    [ObservableProperty] private string _relatedEntityType = string.Empty;
    [ObservableProperty] private string _relatedEntityIdText = string.Empty;
    [ObservableProperty] private string _remarks = string.Empty;

    [RelayCommand]
    private void BrowseFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select document",
            Filter = "Allowed documents (*.pdf;*.docx;*.xlsx;*.jpg;*.jpeg;*.png)|*.pdf;*.docx;*.xlsx;*.jpg;*.jpeg;*.png|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog() == true)
        {
            SourceFilePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private Task ValidateAsync() => RunAsync(async () =>
    {
        var result = await documentService.ValidateDocumentAsync(SourceFilePath);
        Report(
            result.Succeeded,
            $"{result.OriginalFileName} can be uploaded ({result.FileSizeBytes / 1024d:N0} KB).",
            result.ErrorMessage ?? result.Message);
    }, "The file could not be checked.");

    [RelayCommand]
    private Task UploadAsync() => RunAsync(async () =>
    {
        var result = await documentService.UploadDocumentAsync(new DocumentUploadRequest
        {
            DocumentTitle = DocumentTitle,
            DocumentType = SelectedDocumentType.Replace(" ", string.Empty),
            Description = Description,
            SourceFilePath = SourceFilePath,
            UploadedByUserId = authenticationService.RequireUserId(),
            UploadedByUserName = authenticationService.CurrentUser!.FullName,
            RelatedEntityType = RelatedEntityType,
            RelatedEntityId = int.TryParse(RelatedEntityIdText, out var id) ? id : null,
            VersionNumber = VersionNumber,
            ExpiryDate = ExpiryDate,
            Remarks = Remarks
        });
        Report(result.Succeeded, result.Message, result.ErrorMessage);
        if (result.Succeeded)
        {
            CloseRequested?.Invoke(true);
        }
    }, "The document was not uploaded.");

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
