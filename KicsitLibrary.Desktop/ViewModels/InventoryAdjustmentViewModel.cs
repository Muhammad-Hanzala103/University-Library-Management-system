using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class InventoryAdjustmentViewModel(IInventoryService service, InventoryItemListItem item)
        : PageViewModel, IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        public string ItemName { get; } = item.ItemName;

        [ObservableProperty] private string _quantity = item.Quantity.ToString();
        [ObservableProperty] private string _availableQuantity = item.AvailableQuantity.ToString();
        [ObservableProperty] private string _damagedQuantity = item.DamagedQuantity.ToString();
        [ObservableProperty] private string _reason = string.Empty;

        [RelayCommand]
        private Task SaveAsync() => RunAsync(async () =>
        {
            if (!QuantityFields.TryRead(Quantity, AvailableQuantity, DamagedQuantity, out var total, out var available, out var damaged))
            {
                ErrorMessage = "Enter whole numbers for the quantities.";
                return;
            }

            var result = await service.AdjustInventoryQuantityAsync(item.InventoryItemId, new InventoryAdjustmentRequest
            {
                Quantity = total,
                AvailableQuantity = available,
                DamagedQuantity = damaged,
                Reason = Reason
            });
            Report(result.Succeeded, result.Message, result.ErrorMessage);
            if (result.Succeeded)
            {
                CloseRequested?.Invoke(true);
            }
        }, "The quantities were not saved.");

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
