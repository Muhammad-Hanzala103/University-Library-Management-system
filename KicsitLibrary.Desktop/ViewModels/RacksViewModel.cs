using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>The racks and shelves of each library. A whole row of racks is created in one step.</summary>
    public partial class RacksViewModel : PageViewModel
    {
        private const string LoadFailure = "The racks could not be loaded.";
        private readonly ICatalogService _catalogService;
        private readonly IAuthenticationService _authService;
        private readonly IUserPromptService _promptService;

        public ObservableCollection<RackSummary> Racks { get; } = [];
        public ObservableCollection<string> Libraries { get; } = [];

        [ObservableProperty] private string _libraryName = "Library 1";
        [ObservableProperty] private string _firstRack = "1";
        [ObservableProperty] private string _lastRack = "5";
        [ObservableProperty] private string _shelvesPerRack = "4";
        [ObservableProperty] private string _preview = string.Empty;

        public bool IsEmpty => Racks.Count == 0;

        public RacksViewModel(ICatalogService catalogService, IAuthenticationService authService, IUserPromptService promptService)
        {
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            UpdatePreview();
            _ = RunAsync(LoadAsync, LoadFailure);
        }

        partial void OnFirstRackChanged(string value) => UpdatePreview();
        partial void OnLastRackChanged(string value) => UpdatePreview();
        partial void OnShelvesPerRackChanged(string value) => UpdatePreview();

        private void UpdatePreview() => Preview = ReadPlan() is { } plan && plan.LastRack >= plan.FirstRack
            ? $"{plan.LastRack - plan.FirstRack + 1} rack(s)" + (plan.ShelvesPerRack is > 0 and <= 26
                ? $", each with {(plan.ShelvesPerRack == 1 ? "shelf A" : $"shelves A to {(char)('A' + plan.ShelvesPerRack - 1)}")}."
                : " without shelves.")
            : "Enter whole numbers.";

        private RackPlan? ReadPlan() =>
            int.TryParse(FirstRack, out var first) && int.TryParse(LastRack, out var last) && int.TryParse(ShelvesPerRack, out var shelves)
                ? new RackPlan(LibraryName, first, last, shelves)
                : null;

        private async Task LoadAsync()
        {
            var racks = await _catalogService.GetRackSummariesAsync();
            Racks.Clear();
            foreach (var rack in racks)
            {
                Racks.Add(rack);
            }

            foreach (var library in racks.Select(rack => rack.LibraryName).OfType<string>().Distinct().Where(name => !Libraries.Contains(name)))
            {
                Libraries.Add(library);
            }

            OnPropertyChanged(nameof(IsEmpty));
        }

        [RelayCommand]
        private Task CreateAsync() => RunAsync(async () =>
        {
            if (ReadPlan() is not { } plan)
            {
                ErrorMessage = "Enter whole numbers for the racks and shelves.";
                return;
            }

            var result = await _catalogService.CreateRacksAsync(plan);
            await LoadAsync();
            if (result.AddedRacks + result.AddedShelves == 0)
            {
                ErrorMessage = "These racks and shelves exist already. Nothing was added.";
            }
            else
            {
                StatusMessage = $"{result.AddedRacks} rack(s) and {result.AddedShelves} shelves were added.";
            }
        }, "The racks were not created.");

        [RelayCommand]
        private async Task ArchiveAsync(RackSummary? rack)
        {
            if (rack == null ||
                !_promptService.Confirm("Archive rack", $"Rack {rack.Name} and its shelves will leave the lists.", "Archive", isDangerous: true))
            {
                return;
            }

            await RunAsync(async () =>
            {
                await _catalogService.DeleteRackAsync(rack.Id, "Archived in the rack list", _authService.RequireUserId());
                await LoadAsync();
                StatusMessage = $"Rack {rack.Name} was archived.";
            }, "The rack was not archived.");
        }
    }
}
