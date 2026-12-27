using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services
{
    public interface IReservationDialogService
    {
        /// <summary>Returns a confirmation text, or null when nothing was created.</summary>
        Task<string?> ShowCreateAsync(ReservationRequest? request = null);

        Task ShowQueueAsync(int bookMasterId, string bookTitle);
    }

    public sealed class ReservationDialogService(IServiceScopeFactory scopeFactory) : IReservationDialogService
    {
        public async Task<string?> ShowCreateAsync(ReservationRequest? request = null)
        {
            using var scope = scopeFactory.CreateScope();
            var viewModel = scope.ServiceProvider.GetRequiredService<ReservationFormViewModel>();
            await viewModel.LoadAsync(request);
            return DialogHost.ShowDialog(new ReservationFormWindow { DataContext = viewModel }) ? viewModel.CreatedMessage : null;
        }

        public async Task ShowQueueAsync(int bookMasterId, string bookTitle)
        {
            using var scope = scopeFactory.CreateScope();
            var queue = await scope.ServiceProvider.GetRequiredService<IReservationService>().GetReservationQueueAsync(bookMasterId);
            DialogHost.ShowDialog(new ReservationQueueWindow { DataContext = new ReservationQueueViewModel(bookTitle, queue) });
        }
    }
}
