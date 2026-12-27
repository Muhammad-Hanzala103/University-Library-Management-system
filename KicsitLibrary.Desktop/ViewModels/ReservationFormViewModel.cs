using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>Creates a reservation from a searched member and a searched title.</summary>
    public partial class ReservationFormViewModel : PageViewModel, IDialogViewModel
    {
        private readonly IReservationService _reservationService;
        private readonly IConsumerService _consumerService;
        private readonly ICatalogService _catalogService;

        public event Action<bool>? CloseRequested;

        public IReadOnlyList<MemberCategory> Categories => MemberCategory.All;
        public ObservableCollection<MemberCard> Members { get; } = [];
        public ObservableCollection<CatalogRow> Materials { get; } = [];

        [ObservableProperty] private MemberCategory _selectedCategory = MemberCategory.All[0];
        [ObservableProperty] private string _memberSearch = string.Empty;
        [ObservableProperty] private string _materialSearch = string.Empty;
        [ObservableProperty] private MemberCard? _selectedMember;
        [ObservableProperty] private CatalogRow? _selectedMaterial;
        [ObservableProperty] private string _remarks = string.Empty;
        [ObservableProperty] private string _eligibilityMessage = "Select a member and a title.";
        [ObservableProperty] private string _createdMessage = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
        private bool _isEligible;

        public ReservationFormViewModel(
            IReservationService reservationService,
            IConsumerService consumerService,
            ICatalogService catalogService)
        {
            _reservationService = reservationService ?? throw new ArgumentNullException(nameof(reservationService));
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        }

        /// <summary>Shows the first records, or the title and member another page already selected.</summary>
        public async Task LoadAsync(ReservationRequest? request)
        {
            if (request?.Member != null)
            {
                SelectedCategory = MemberCategory.For(request.Member.Type);
                MemberSearch = request.Member.Number;
            }

            MaterialSearch = request?.AccessionNumber ?? string.Empty;
            await RunAsync(async () =>
            {
                await LoadMembersAsync();
                await LoadMaterialsAsync();
            }, "The lists could not be loaded.");
            SelectedMember = Members.FirstOrDefault(item => item.Id == request?.Member?.Id);
            SelectedMaterial = Materials.FirstOrDefault(item => item.Id == request?.BookMasterId);
        }

        partial void OnSelectedCategoryChanged(MemberCategory value)
        {
            Members.Clear();
            _ = RunDelayedAsync(LoadMembersAsync, "The member search failed.");
        }

        partial void OnMemberSearchChanged(string value) =>
            _ = RunDelayedAsync(LoadMembersAsync, "The member search failed.");

        partial void OnMaterialSearchChanged(string value) =>
            _ = RunDelayedAsync(LoadMaterialsAsync, "The material search failed.");

        partial void OnSelectedMemberChanged(MemberCard? value) => CheckSelection();
        partial void OnSelectedMaterialChanged(CatalogRow? value) => CheckSelection();

        private async Task LoadMembersAsync()
        {
            var matches = await MemberCard.SearchAsync(_consumerService, SelectedCategory.Type, MemberSearch, 30);
            Members.Clear();
            foreach (var match in matches)
            {
                Members.Add(match);
            }
        }

        private async Task LoadMaterialsAsync()
        {
            var page = await _catalogService.SearchCatalogAsync(new CatalogSearch { Text = MaterialSearch, PageSize = 30 });
            Materials.Clear();
            foreach (var book in page.Items)
            {
                Materials.Add(new CatalogRow(book));
            }
        }

        private void CheckSelection()
        {
            IsEligible = false;
            EligibilityMessage = "Select a member and a title.";
            if (SelectedMember is not { } member || SelectedMaterial is not { } material)
            {
                return;
            }

            _ = RunAsync(async () =>
            {
                var result = await _reservationService.CheckReservationEligibilityAsync(material.Id, member.Id, member.Type);
                if (SelectedMember == member && SelectedMaterial == material)
                {
                    IsEligible = result.IsEligible;
                    EligibilityMessage = result.Message;
                }
            }, "The reservation could not be checked.");
        }

        [RelayCommand(CanExecute = nameof(IsEligible))]
        private Task CreateAsync() => RunAsync(async () =>
        {
            var result = await _reservationService.CreateReservationAsync(
                SelectedMaterial!.Id,
                SelectedMember!.Id,
                SelectedMember.Type,
                Remarks);
            if (!result.Succeeded)
            {
                ErrorMessage = result.ErrorMessage ?? result.Message;
                return;
            }

            CreatedMessage = $"Reservation {result.Reservation!.ReservationNumber} was created for {SelectedMember.Name}.";
            CloseRequested?.Invoke(true);
        }, "The reservation was not created.");

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
