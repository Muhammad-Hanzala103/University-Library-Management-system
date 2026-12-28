using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services;

public interface IRestoreDialogService
{
    Task ShowRestorePreviewAsync(string backupFilePath);
}

public sealed class RestoreDialogService(IServiceScopeFactory scopeFactory)
    : IRestoreDialogService
{
    public async Task ShowRestorePreviewAsync(string backupFilePath)
    {
        using var scope = scopeFactory.CreateScope();
        var viewModel = scope.ServiceProvider.GetRequiredService<RestorePreviewViewModel>();
        await viewModel.LoadAsync(backupFilePath);
        DialogHost.ShowDialog(new RestorePreviewWindow { DataContext = viewModel });
    }
}
