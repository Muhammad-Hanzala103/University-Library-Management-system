using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services
{
    public interface ICatalogDialogService
    {
        /// <summary>Opens a catalog dialog from the sidebar. Returns true when catalog data may have changed.</summary>
        Task<bool> ShowAsync(string dialogKey);

        Task<bool> ShowMaterialFormAsync(int? bookMasterId);
        Task<bool> ShowCopiesAsync(int bookMasterId);

        /// <summary>Opens label printing, filled with these copies.</summary>
        void ShowLabels(IReadOnlyList<BookCopy> copies, BookMaster? book = null);
    }

    /// <summary>Each dialog runs in its own scope, so it never shares or outlives a database context.</summary>
    public sealed class CatalogDialogService(IServiceScopeFactory scopeFactory) : ICatalogDialogService
    {
        public Task<bool> ShowAsync(string dialogKey) => dialogKey switch
        {
            NavigationCatalog.AddMaterialDialog => ShowMaterialFormAsync(null),
            NavigationCatalog.AuthorsDialog => ShowAsync<AuthorViewModel>(new AuthorWindow()),
            NavigationCatalog.PublishersDialog => ShowAsync<PublisherViewModel>(new PublisherWindow()),
            NavigationCatalog.CategoriesDialog => ShowAsync<CategoriesViewModel>(new CategoriesWindow()),
            NavigationCatalog.RacksDialog => ShowAsync<RacksViewModel>(new RacksWindow()),
            NavigationCatalog.LabelsDialog => ShowLabelsAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(dialogKey))
        };

        public async Task<bool> ShowMaterialFormAsync(int? bookMasterId)
        {
            using var scope = scopeFactory.CreateScope();
            var services = scope.ServiceProvider;
            var book = await LoadAsync(services, bookMasterId);
            var viewModel = new BookFormViewModel(
                services.GetRequiredService<ICatalogService>(),
                services.GetRequiredService<IAuthenticationService>(),
                services.GetRequiredService<IBookMetadataService>(),
                book);
            return DialogHost.ShowDialog(new BookFormWindow { DataContext = viewModel });
        }

        public async Task<bool> ShowCopiesAsync(int bookMasterId)
        {
            using var scope = scopeFactory.CreateScope();
            var services = scope.ServiceProvider;
            var book = await LoadAsync(services, bookMasterId) ??
                       throw new InvalidOperationException("The material was not found.");
            var viewModel = new CopiesViewModel(
                services.GetRequiredService<ICatalogService>(),
                services.GetRequiredService<IAuthenticationService>(),
                services.GetRequiredService<IUserPromptService>(),
                this,
                book);
            DialogHost.ShowDialog(new CopiesWindow { DataContext = viewModel });
            return true;
        }

        public void ShowLabels(IReadOnlyList<BookCopy> copies, BookMaster? book = null)
        {
            using var scope = scopeFactory.CreateScope();
            var catalogService = scope.ServiceProvider.GetRequiredService<ICatalogService>();
            DialogHost.ShowDialog(new LabelPrintWindow { DataContext = new LabelPrintViewModel(catalogService, copies, book) });
        }

        private Task<bool> ShowLabelsAsync()
        {
            ShowLabels([]);
            return Task.FromResult(false);
        }

        private Task<bool> ShowAsync<TViewModel>(Window window) where TViewModel : notnull
        {
            using var scope = scopeFactory.CreateScope();
            window.DataContext = scope.ServiceProvider.GetRequiredService<TViewModel>();
            DialogHost.ShowDialog(window);
            return Task.FromResult(true);
        }

        private static async Task<BookMaster?> LoadAsync(IServiceProvider services, int? bookMasterId) =>
            bookMasterId.HasValue
                ? await services.GetRequiredService<ICatalogService>().GetBookByIdAsync(bookMasterId.Value)
                : null;
    }
}
