using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class DocumentDetailsViewModel(IDocumentService documentService)
    : PageViewModel, IDialogViewModel
{
    public event Action<bool>? CloseRequested;

    [ObservableProperty] private DocumentDetails? _details;

    public Task LoadAsync(int documentUploadId) => RunAsync(async () =>
    {
        Details = await documentService.GetDocumentDetailsAsync(documentUploadId) ??
                  throw new InvalidOperationException("It was not found or your account may not see it.");
        if (!Details.FileExists)
        {
            ErrorMessage = Details.FileStatusMessage;
        }
    }, "The document could not be opened.");

    [RelayCommand]
    private Task OpenAsync() => RunAsync(async () =>
    {
        var result = await documentService.OpenDocumentAsync(Details!.DocumentUploadId);
        Report(result.Succeeded, result.Message, result.ErrorMessage);
    }, "The document could not be opened.");

    [RelayCommand]
    private async Task CopyToAsync()
    {
        if (Details != null && DocumentCopy.ChooseFolder(Details.OriginalFileName) is { } folder)
        {
            await RunAsync(async () =>
            {
                var result = await documentService.CopyDocumentToAsync(Details.DocumentUploadId, folder);
                Report(result.Succeeded, $"The document was copied as {result.FileName}.", result.ErrorMessage ?? result.Message);
            }, "The document was not copied.");
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(true);
}
