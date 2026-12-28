using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed class MaterialCard(BookCopy copy, string? blockReason)
    {
        public BookCopy Copy { get; } = copy;
        public string? BlockReason { get; } = blockReason;
        public string AccessionNumber => Copy.AccessionNumber;
        public string Title => Copy.BookMaster.Title;
        public string Authors { get; } = string.Join(", ", copy.BookMaster.BookAuthors.Select(item => item.Author?.Name).Where(name => name != null));
        public string MaterialType => Copy.BookMaster.MaterialType.ToString();
        public string Publisher => Copy.BookMaster.Publisher?.Name ?? "Not recorded";
        public string Edition => string.IsNullOrWhiteSpace(Copy.BookMaster.Edition) ? "None" : Copy.BookMaster.Edition;
        public string Location { get; } = DescribePlace(copy);
        public string Status => Copy.AvailabilityStatus == BookStatus.Available ? "Available" : Copy.AvailabilityStatus.ToString();
        public bool CanIssue => BlockReason == null;

        private static string DescribePlace(BookCopy copy)
        {
            var place = ShelfPlace.Describe(copy.LibraryName, copy.RackNumber, copy.ShelfNumber, copy.RowNumber);
            return place.Length > 0 ? place : string.IsNullOrWhiteSpace(copy.Location) ? "Not recorded" : copy.Location;
        }
    }

    public partial class IssueMaterialViewModel : PageViewModel, INavigationTarget
    {
        private readonly ICirculationService _circulationService;
        private readonly IConsumerService _consumerService;
        private readonly IAuthenticationService _authService;
        private readonly INavigationService _navigationService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private bool _isApplyingMember;
        private int _pendingLimit;
        private decimal _pendingFines;
        private string _memberMessage = string.Empty;
        private IReadOnlyList<SlipLine>? _lastSlip;

        public IReadOnlyList<MemberCategory> Categories => MemberCategory.All;
        public ObservableCollection<MemberCard> Suggestions { get; } = [];
        public ObservableCollection<MaterialCard> Cart { get; } = [];
        public ObservableCollection<MemberLoanRow> ActiveIssues { get; } = [];

        [ObservableProperty] private MemberCategory _selectedCategory = MemberCategory.All[0];
        [ObservableProperty] private string _memberSearch = string.Empty;
        [ObservableProperty] private string _memberNumber = string.Empty;
        [ObservableProperty] private string _accessionNumber = string.Empty;
        [ObservableProperty] private bool _showSuggestions;
        [ObservableProperty] private MemberCard? _selectedSuggestion;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMember))]
        [NotifyPropertyChangedFor(nameof(CanReserve))]
        private MemberCard? _member;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMaterial))]
        [NotifyPropertyChangedFor(nameof(CanReserve))]
        private MaterialCard? _material;

        [ObservableProperty] private string _loanSummary = string.Empty;
        [ObservableProperty] private string _fineSummary = string.Empty;
        [ObservableProperty] private DateTime? _dueDate;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(IssueMaterialCommand))]
        private bool _isEligible;

        [ObservableProperty] private string _eligibilityMessage = "Select a member and scan the material.";

        public bool HasMember => Member != null;
        public bool HasMaterial => Material != null;
        public bool HasCart => Cart.Count > 0;
        public bool HasActiveIssues => ActiveIssues.Count > 0;
        public string CartSummary => Cart.Count == 1 ? "1 item" : $"{Cart.Count} items";
        public bool CanPrintSlip => _lastSlip != null || HasActiveIssues;
        public bool CanReserve => Material != null && _navigationService.CanNavigateTo(ViewNames.Reservations);

        public IssueMaterialViewModel(
            ICirculationService circulationService,
            IConsumerService consumerService,
            IAuthenticationService authService,
            INavigationService navigationService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _circulationService = circulationService ?? throw new ArgumentNullException(nameof(circulationService));
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            Cart.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(HasCart));
                OnPropertyChanged(nameof(CartSummary));
            };
        }

        public Task OnNavigatedToAsync(object? parameter) => ResetDueDateAsync();

        /// <summary>Students and faculty have different loan periods. Staff may still choose another day.</summary>
        private Task ResetDueDateAsync() => RunAsync(async () =>
            DueDate = DateTime.Today.AddDays(await _circulationService.GetIssueDaysAsync(SelectedCategory.Type)),
            "The loan period could not be read.");

        // ==========================================
        // MEMBER
        // ==========================================
        partial void OnSelectedCategoryChanged(MemberCategory value)
        {
            if (!_isApplyingMember)
            {
                // A number belongs to one category only, so an earlier member must never stay selected.
                MemberSearch = MemberNumber = string.Empty;
                ForgetMember();
                _ = ResetDueDateAsync();
            }
        }

        partial void OnMemberNumberChanged(string value)
        {
            if (!_isApplyingMember && Member != null)
            {
                ForgetMember();
            }
        }

        partial void OnMemberSearchChanged(string value)
        {
            if (_isApplyingMember)
            {
                return;
            }

            ShowSuggestions = false;
            if (value.Trim().Length >= 2)
            {
                _ = RunDelayedAsync(LoadSuggestionsAsync, "The member search failed.");
            }
        }

        private async Task LoadSuggestionsAsync()
        {
            var matches = await MemberCard.SearchAsync(_consumerService, SelectedCategory.Type, MemberSearch);
            Suggestions.Clear();
            foreach (var match in matches)
            {
                Suggestions.Add(match);
            }

            ShowSuggestions = Suggestions.Count > 0;
            ErrorMessage = Suggestions.Count == 0 ? $"No member matches {MemberSearch.Trim()}." : string.Empty;
        }

        partial void OnSelectedSuggestionChanged(MemberCard? value)
        {
            if (value != null)
            {
                ShowSuggestions = false;
                _ = RunAsync(() => ShowMemberAsync(value), "The member could not be checked.");
            }
        }

        [RelayCommand]
        private Task ValidateEligibilityAsync() => RunAsync(async () =>
        {
            var number = MemberNumber.Trim();
            if (number.Length == 0)
            {
                ErrorMessage = $"Enter the {(SelectedCategory.Type == MemberType.Student ? "registration" : "personnel")} number or pick a member from the search.";
                return;
            }

            var member = MemberCard.From(await _circulationService.GetMemberDetailsAsync(number, SelectedCategory.Type));
            if (member == null)
            {
                ForgetMember();
                ErrorMessage = $"No {SelectedCategory.Name.ToLowerInvariant()} member has the number {number}.";
                return;
            }

            await ShowMemberAsync(member);
        }, "The member could not be checked.");

        private async Task ShowMemberAsync(MemberCard member)
        {
            _isApplyingMember = true;
            MemberSearch = member.Name;
            MemberNumber = member.Number;
            _isApplyingMember = false;
            Member = member;
            await RefreshMemberAsync();
            if (Material is { } material)
            {
                // A held copy may be reserved for exactly this member.
                await ShowMaterialAsync(material.Copy, addToCart: false);
            }
        }

        private async Task RefreshMemberAsync()
        {
            var member = Member!;
            var result = await _circulationService.CheckMemberEligibilityAsync(member.Id, member.Type);
            _pendingLimit = Math.Max(0, result.MaxAllowedLimit - result.CurrentIssuedCount);
            _pendingFines = result.PendingFinesTotal;
            _memberMessage = result.EligibilityMessage == "Eligible" ? string.Empty : result.EligibilityMessage;
            LoanSummary = $"{result.CurrentIssuedCount} of {result.MaxAllowedLimit}";
            FineSummary = $"Rs. {_pendingFines:N0}";

            ActiveIssues.Clear();
            foreach (var issue in await _circulationService.GetActiveIssuesByMemberAsync(member.Id, member.Type))
            {
                ActiveIssues.Add(new MemberLoanRow(issue));
            }

            IssuesChanged();
            UpdateEligibility();
        }

        private void ForgetMember()
        {
            Member = null;
            SelectedSuggestion = null;
            Suggestions.Clear();
            ShowSuggestions = false;
            ActiveIssues.Clear();
            LoanSummary = FineSummary = _memberMessage = string.Empty;
            IssuesChanged();
            UpdateEligibility();
        }

        [RelayCommand]
        private void OpenProfile()
        {
            if (Member != null)
            {
                _recordService.OpenMemberProfile(Member.Id, Member.Type);
            }
        }

        // ==========================================
        // MATERIAL
        // ==========================================
        [RelayCommand]
        private Task LookupMaterialAsync() => RunAsync(async () =>
        {
            var number = AccessionNumber.Trim();
            if (number.Length == 0)
            {
                ErrorMessage = "Enter or scan the accession number.";
                return;
            }

            var copy = await _circulationService.GetCopyDetailsForCirculationAsync(number);
            if (copy == null)
            {
                Material = null;
                ErrorMessage = $"No material has the accession number {number}.";
                return;
            }

            await ShowMaterialAsync(copy, addToCart: true);
        }, "The material could not be checked.");

        private async Task ShowMaterialAsync(BookCopy copy, bool addToCart)
        {
            var reason = await _circulationService.GetCopyBlockReasonAsync(copy, Member?.Id, SelectedCategory.Type);
            Material = new MaterialCard(copy, reason);
            if (reason != null)
            {
                // The material card shows the reason.
                Cart.Remove(Cart.FirstOrDefault(item => item.Copy.Id == copy.Id)!);
            }
            else if (Cart.Any(item => item.Copy.Id == copy.Id))
            {
                if (addToCart)
                {
                    StatusMessage = $"{copy.AccessionNumber} is already in this checkout.";
                }
            }
            else if (addToCart || Cart.Count == 0)
            {
                Cart.Add(Material);
                StatusMessage = $"{copy.BookMaster.Title} was added to this checkout.";
                AccessionNumber = string.Empty;
            }

            UpdateEligibility();
        }

        [RelayCommand]
        private void RemoveFromCart(MaterialCard? item)
        {
            if (item != null && Cart.Remove(item))
            {
                UpdateEligibility();
            }
        }

        // ==========================================
        // CHECKOUT
        // ==========================================
        private void UpdateEligibility()
        {
            EligibilityMessage = Member == null
                ? "Select a member first."
                : _memberMessage.Length > 0
                    ? _memberMessage
                    : Cart.Count == 0
                        ? "The member may borrow. Scan the material."
                        : Cart.Count > _pendingLimit
                            ? $"The member may borrow {_pendingLimit} more item(s), but {Cart.Count} are selected."
                            : $"Ready to issue {CartSummary}.";
            IsEligible = Member != null && _memberMessage.Length == 0 && Cart.Count > 0 && Cart.Count <= _pendingLimit;
        }

        [RelayCommand(CanExecute = nameof(IsEligible))]
        private Task IssueMaterialAsync() => RunAsync(async () =>
        {
            var member = Member!;
            if (DueDate is not { } dueDate || dueDate.Date < DateTime.Today)
            {
                ErrorMessage = "Choose a due date from today on.";
                return;
            }

            var userId = _authService.RequireUserId();
            var issued = new List<IssueRecord>();
            var failures = new List<string>();
            foreach (var item in Cart.ToList())
            {
                try
                {
                    issued.Add(await _circulationService.IssueBookAsync(item.AccessionNumber, member.Id, member.Type, userId, dueDate));
                    Cart.Remove(item);
                }
                catch (Exception ex)
                {
                    failures.Add($"{item.AccessionNumber}: {ex.Message}");
                }
            }

            if (issued.Count > 0)
            {
                _lastSlip = CreateSlip(member, issued);
                Material = null;
            }

            await RefreshMemberAsync();
            StatusMessage = issued.Count switch
            {
                0 => string.Empty,
                1 => $"{issued[0].AccessionNumber} was issued to {member.Name}. Issue number {issued[0].IssueNumber}, due {issued[0].ExpectedReturnDate.ToLocalTime():dd-MMM-yyyy}.",
                _ => $"{issued.Count} items were issued to {member.Name}."
            };
            ErrorMessage = failures.Count == 0 ? string.Empty : $"Not issued. {string.Join(" ", failures)}";
        }, "The material was not issued.");

        [RelayCommand]
        private async Task RenewLoanAsync(MemberLoanRow? loan)
        {
            if (loan == null || Member is not { } member ||
                !_promptService.Confirm("Renew loan", $"Give {member.Name} a new loan period for {loan.AccessionNumber}, starting today?", "Renew loan"))
            {
                return;
            }

            await RunAsync(async () =>
            {
                var renewed = await _circulationService.RenewBookAsync(loan.IssueId, _authService.RequireUserId());
                await RefreshMemberAsync();
                StatusMessage = $"{loan.AccessionNumber} was renewed. The new due date is {renewed.ExpectedReturnDate.ToLocalTime():dd-MMM-yyyy}.";
            }, "The loan was not renewed.");
        }

        [RelayCommand]
        private void ReserveInstead()
        {
            if (Material == null)
            {
                ErrorMessage = "Look up the material that should be reserved first.";
                return;
            }

            _navigationService.NavigateTo(
                ViewNames.Reservations,
                new ReservationRequest(Material.Copy.BookMasterId, Material.AccessionNumber, Member));
        }

        [RelayCommand]
        private void PrintSlip()
        {
            if (_lastSlip != null)
            {
                _promptService.ShowSlip("Issue Slip", _lastSlip);
            }
            else if (Member != null && ActiveIssues.Count > 0)
            {
                _promptService.ShowSlip("Current Loans", CreateLoanSlip(Member));
            }
            else
            {
                ErrorMessage = "There is nothing to print yet. Issue material or select a member with loans.";
            }
        }

        [RelayCommand]
        private void ClearForm()
        {
            _isApplyingMember = true;
            MemberSearch = MemberNumber = AccessionNumber = string.Empty;
            _isApplyingMember = false;
            _lastSlip = null;
            Material = null;
            Cart.Clear();
            ForgetMember();
            StatusMessage = ErrorMessage = string.Empty;
            _ = ResetDueDateAsync();
        }

        private void IssuesChanged()
        {
            OnPropertyChanged(nameof(HasActiveIssues));
            OnPropertyChanged(nameof(CanPrintSlip));
        }

        private List<SlipLine> CreateSlip(MemberCard member, IReadOnlyList<IssueRecord> issued)
        {
            var lines = MemberLines(member);
            foreach (var record in issued)
            {
                lines.Add(SlipLine.Heading(record.BookCopy.BookMaster.Title));
                lines.Add(new SlipLine("Issue number", record.IssueNumber));
                lines.Add(new SlipLine("Accession number", record.AccessionNumber));
                lines.Add(new SlipLine("Issue date", record.IssueDate.ToLocalTime().ToString("dd-MMM-yyyy")));
                lines.Add(new SlipLine("Due date", record.ExpectedReturnDate.ToLocalTime().ToString("dd-MMM-yyyy")));
            }

            lines.Add(new SlipLine("Fine per day", $"Rs. {issued[0].FinePerDay:N0} after the due date"));
            lines.Add(new SlipLine("Issued by", _authService.CurrentUser?.FullName ?? string.Empty));
            return lines;
        }

        private List<SlipLine> CreateLoanSlip(MemberCard member)
        {
            var lines = MemberLines(member);
            foreach (var issue in ActiveIssues)
            {
                lines.Add(SlipLine.Heading(issue.Title));
                lines.Add(new SlipLine("Issue number", issue.IssueNumber));
                lines.Add(new SlipLine("Accession number", issue.AccessionNumber));
                lines.Add(new SlipLine("Due date", $"{issue.DueOn:dd-MMM-yyyy} ({issue.State})"));
            }

            return lines;
        }

        private static List<SlipLine> MemberLines(MemberCard member) =>
        [
            new("Member", member.Name),
            new("Member number", member.Number),
            new("Department", member.Department)
        ];
    }
}
