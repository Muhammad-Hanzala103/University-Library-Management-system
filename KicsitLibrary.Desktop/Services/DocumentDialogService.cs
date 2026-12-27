using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services;

public interface IDocumentDialogService
{
    Task<bool> ShowUploadAsync();
    Task ShowDetailsAsync(int documentUploadId);
}

public sealed class DocumentDialogService(IServiceScopeFactory scopeFactory)
    : IDocumentDialogService
{
    public Task<bool> ShowUploadAsync()
    {
        using var scope = scopeFactory.CreateScope();
        var viewModel = scope.ServiceProvider.GetRequiredService<DocumentUploadViewModel>();
        return Task.FromResult(DialogHost.ShowDialog(new DocumentUploadWindow { DataContext = viewModel }));
    }

    public async Task ShowDetailsAsync(int documentUploadId)
    {
        using var scope = scopeFactory.CreateScope();
        var viewModel = scope.ServiceProvider.GetRequiredService<DocumentDetailsViewModel>();
        await viewModel.LoadAsync(documentUploadId);
        DialogHost.ShowDialog(new DocumentDetailsWindow { DataContext = viewModel });
    }
}
