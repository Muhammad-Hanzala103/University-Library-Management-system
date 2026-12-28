using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class InventoryItemFormViewModel(IInventoryService service) : PageViewModel, IDialogViewModel
    {
        private int? _itemId;

        public event Action<bool>? CloseRequested;

        public IReadOnlyList<InventoryItemType> ItemTypes { get; } = Enum.GetValues<InventoryItemType>();

        [ObservableProperty] private string _windowTitle = "Add Inventory Item";
        [ObservableProperty] private string _itemName = string.Empty;
        [ObservableProperty] private InventoryItemType _itemType;
        [ObservableProperty] private string _quantity = "1";
        [ObservableProperty] private string _availableQuantity = "1";
        [ObservableProperty] private string _damagedQuantity = "0";
        [ObservableProperty] private string _location = string.Empty;
        [ObservableProperty] private string _condition = "Good";
        [ObservableProperty] private DateTime? _purchaseDate = DateTime.Today;
        [ObservableProperty] private string _purchasePrice = "0";
        [ObservableProperty] private string _supplier = string.Empty;
        [ObservableProperty] private string _remarks = string.Empty;

        public async Task LoadAsync(int? itemId)
        {
            _itemId = itemId;
            if (!itemId.HasValue)
            {
                return;
            }

            var item = await service.GetInventoryItemDetailsAsync(itemId.Value);
            WindowTitle = "Edit Inventory Item";
            ItemName = item.ItemName;
            ItemType = item.ItemType;
            Quantity = item.Quantity.ToString();
            AvailableQuantity = item.AvailableQuantity.ToString();
            DamagedQuantity = item.DamagedQuantity.ToString();
            Location = item.Location;
            Condition = item.Condition;
            PurchaseDate = item.PurchaseDate;
            PurchasePrice = item.PurchasePrice.ToString("0.##", CultureInfo.InvariantCulture);
            Supplier = item.Supplier;
            Remarks = item.Remarks;
        }

        [RelayCommand]
        private Task SaveAsync() => RunAsync(async () =>
        {
            if (!QuantityFields.TryRead(Quantity, AvailableQuantity, DamagedQuantity, out var total, out var available, out var damaged))
            {
                ErrorMessage = "Enter whole numbers for the quantities.";
                return;
            }

            if (!decimal.TryParse(PurchasePrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) || price < 0)
            {
                ErrorMessage = "Enter a purchase price of 0 or more.";
                return;
            }

            if (PurchaseDate == null)
            {
                ErrorMessage = "Choose the purchase date.";
                return;
            }

            var request = new InventoryItemDetails
            {
                ItemName = ItemName,
                ItemType = ItemType,
                Quantity = total,
                AvailableQuantity = available,
                DamagedQuantity = damaged,
                Location = Location,
                Condition = Condition,
                PurchaseDate = PurchaseDate.Value,
                PurchasePrice = price,
                Supplier = Supplier,
                Remarks = Remarks
            };
            var result = _itemId.HasValue
                ? await service.UpdateInventoryItemAsync(_itemId.Value, request)
                : await service.CreateInventoryItemAsync(request);
            Report(result.Succeeded, result.Message, result.ErrorMessage);
            if (result.Succeeded)
            {
                CloseRequested?.Invoke(true);
            }
        }, "The item was not saved.");

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }

    internal static class QuantityFields
    {
        public static bool TryRead(
            string totalText, string availableText, string damagedText,
            out int total, out int available, out int damaged)
        {
            available = damaged = 0;
            return int.TryParse(totalText, out total) &&
                   int.TryParse(availableText, out available) &&
                   int.TryParse(damagedText, out damaged);
        }
    }
}
