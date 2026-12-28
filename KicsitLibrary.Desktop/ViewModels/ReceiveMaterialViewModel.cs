using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class ReceiveMaterialViewModel : PageViewModel, INavigationTarget
    {
        private const string PayNow = "Pay now";
        private const string PayLater = "Pay later";
        private const string Waive = "Waive";

        private readonly ICirculationService _circulationService;
        private readonly IAuthenticationService _authService;
        private readonly IPermissionService _permissionService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private IReadOnlyList<SlipLine>? _lastSlip;
        private bool _mayIssue;

        private string _lastSlipTitle = "Return Slip";

        public ObservableCollection<PendingReturnItemViewModel> PendingReturns { get; } = [];
        public ObservableCollection<string> PaymentModes { get; } = [PayNow, PayLater];

        [ObservableProperty] private string _accessionNumber = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelectedItem))]
        [NotifyPropertyChangedFor(nameof(CanRenew))]
        private PendingReturnItemViewModel? _selectedItem;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasFine))]
        private decimal _totalFine;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPayNow))]
        [NotifyPropertyChangedFor(nameof(IsWaiver))]
        private string _paymentMode = PayNow;

        [ObservableProperty] private string _amountReceived = string.Empty;
        [ObservableProperty] private string _waiverReason = string.Empty;
        [ObservableProperty] private string _remarks = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(PrintReturnSlipCommand))]
        private bool _hasSlip;

        public bool HasSelectedItem => SelectedItem != null;
        public bool CanRenew => SelectedItem != null && _mayIssue;
        public bool HasItems => PendingReturns.Count > 0;
        public bool HasFine => TotalFine > 0;
        public bool IsPayNow => PaymentMode == PayNow;
        public bool IsWaiver => PaymentMode == Waive;

        public ReceiveMaterialViewModel(
            ICirculationService circulationService,
            IAuthenticationService authService,
            IPermissionService permissionService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _circulationService = circulationService ?? throw new ArgumentNullException(nameof(circulationService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            PendingReturns.CollectionChanged += (_, _) => ListChanged();
        }

        public Task OnNavigatedToAsync(object? parameter) => RunAsync(async () =>
        {
            if (await _permissionService.HasAnyAsync(Permissions.ManageFines))
            {
                PaymentModes.Add(Waive);
            }

            _mayIssue = await _permissionService.HasAnyAsync(Permissions.IssueBook);
            OnPropertyChanged(nameof(CanRenew));
        }, "Your permissions could not be read.");

        private void ListChanged()
        {
            UpdateTotals();
            OnPropertyChanged(nameof(HasItems));
            ConfirmReturnCommand.NotifyCanExecuteChanged();
        }

        private void UpdateTotals()
        {
            TotalFine = PendingReturns.Sum(item => item.CalculatedFine);
            AmountReceived = TotalFine.ToString("0.##", CultureInfo.InvariantCulture);
        }

        [RelayCommand]
        private Task LookupAsync() => RunAsync(async () =>
        {
            var number = AccessionNumber.Trim();
            if (number.Length == 0)
            {
                ErrorMessage = "Enter or scan the accession number.";
                return;
            }

            if (PendingReturns.FirstOrDefault(item => item.AccessionNumber.Equals(number, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                SelectedItem = existing;
                StatusMessage = $"{existing.AccessionNumber} is already in the return list.";
                AccessionNumber = string.Empty;
                return;
            }

            var issue = await _circulationService.GetActiveIssueAsync(number);
            if (issue == null)
            {
                ErrorMessage = $"No open loan was found for {number}.";
                return;
            }

            var added = new PendingReturnItemViewModel(
                issue,
                await _circulationService.GetReplacementSurchargeAsync(),
                await _circulationService.GetWaitingReservationCountAsync(issue.BookCopy.BookMasterId),
                UpdateTotals);
            PendingReturns.Add(added);
            SelectedItem = added;
            AccessionNumber = string.Empty;
        }, "The loan could not be loaded.");

        [RelayCommand]
        private void RemoveItem(PendingReturnItemViewModel? item)
        {
            if (item != null && PendingReturns.Remove(item))
            {
                SelectedItem = PendingReturns.LastOrDefault();
            }
        }

        [RelayCommand]
        private void OpenProfile()
        {
            if (SelectedItem != null)
            {
                _recordService.OpenMemberProfile(SelectedItem.BorrowerId, SelectedItem.Issue.MemberType);
            }
        }

        /// <summary>The member keeps the material for a new loan period instead of returning it.</summary>
        [RelayCommand]
        private async Task RenewLoanAsync()
        {
            if (SelectedItem is not { } item ||
                !_promptService.Confirm("Renew loan", $"Give {item.BorrowerName} a new loan period for {item.AccessionNumber}, starting today?", "Renew loan"))
            {
                return;
            }

            await RunAsync(async () =>
            {
                var renewed = await _circulationService.RenewBookAsync(item.Issue.Id, _authService.RequireUserId());
                var dueDate = renewed.ExpectedReturnDate.ToLocalTime().ToString("dd-MMM-yyyy");
                PendingReturns.Remove(item);
                SelectedItem = PendingReturns.LastOrDefault();
                _lastSlip =
                [
                    SlipLine.Heading(item.BookTitle),
                    new SlipLine("Issue number", item.IssueNumber),
                    new SlipLine("Accession number", item.AccessionNumber),
                    new SlipLine("Member", $"{item.BorrowerName} ({item.BorrowerNumber})"),
                    new SlipLine("Renewed on", DateTime.Now.ToString("dd-MMM-yyyy")),
                    new SlipLine("New due date", dueDate),
                    new SlipLine("Renewals used", renewed.RenewalCount.ToString()),
                    new SlipLine("Renewed by", _authService.CurrentUser?.FullName ?? string.Empty)
                ];
                _lastSlipTitle = "Renewal Slip";
                HasSlip = true;
                StatusMessage = $"{item.AccessionNumber} was renewed. The new due date is {dueDate}.";
            }, "The loan was not renewed.");
        }

        [RelayCommand(CanExecute = nameof(HasItems))]
        private async Task ConfirmReturnAsync()
        {
            ErrorMessage = StatusMessage = string.Empty;
            var received = 0m;
            if (HasFine && IsPayNow &&
                (!decimal.TryParse(AmountReceived, NumberStyles.Number, CultureInfo.InvariantCulture, out received) ||
                 received <= 0 || received > TotalFine))
            {
                ErrorMessage = $"Enter an amount from 1 to {TotalFine:N0}, or choose {PayLater}.";
                return;
            }

            if (HasFine && IsWaiver && string.IsNullOrWhiteSpace(WaiverReason))
            {
                ErrorMessage = "Enter the reason for the waiver.";
                return;
            }

            var fineText = !HasFine
                ? "No fine is due."
                : IsWaiver
                    ? $"The fine of Rs. {TotalFine:N0} will be waived."
                    : IsPayNow
                        ? $"Fine Rs. {TotalFine:N0}. Rs. {received:N0} will be recorded as received."
                        : $"The fine of Rs. {TotalFine:N0} will stay unpaid.";
            if (!_promptService.Confirm(
                    "Receive material",
                    $"Receive {PendingReturns.Count} item(s)? {fineText}",
                    "Receive material"))
            {
                return;
            }

            await RunAsync(() => ReceiveAsync(received), "The return was not completed.");
        }

        private async Task ReceiveAsync(decimal received)
        {
            var userId = _authService.RequireUserId();
            var slip = new List<SlipLine>();
            var failures = new List<string>();
            var completed = 0;
            foreach (var item in PendingReturns.ToList())
            {
                // The oldest entries are settled first when only part of the fine is paid.
                var payment = IsPayNow ? Math.Min(received, item.CalculatedFine) : 0;
                try
                {
                    var record = await _circulationService.ReceiveBookAsync(
                        item.AccessionNumber,
                        item.SelectedCondition,
                        payment,
                        IsWaiver && item.CalculatedFine > 0 ? WaiverReason.Trim() : null,
                        string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
                        userId);
                    received -= payment;
                    completed++;
                    AddSlipLines(slip, item, record.FineAmount, payment, record.FineCollectedOrUnpaid);
                    PendingReturns.Remove(item);
                }
                catch (Exception ex)
                {
                    failures.Add($"{item.AccessionNumber}: {ex.Message}");
                }
            }

            if (completed > 0)
            {
                slip.Add(new SlipLine("Received by", _authService.CurrentUser?.FullName ?? string.Empty));
                _lastSlip = slip;
                _lastSlipTitle = "Return Slip";
                HasSlip = true;
                StatusMessage = $"{completed} item(s) were received.";
                WaiverReason = Remarks = string.Empty;
                PaymentMode = PayNow;
            }

            SelectedItem = PendingReturns.LastOrDefault();
            ErrorMessage = failures.Count == 0 ? string.Empty : $"Not received. {string.Join(" ", failures)}";
        }

        private static void AddSlipLines(
            List<SlipLine> slip,
            PendingReturnItemViewModel item,
            decimal fine,
            decimal payment,
            string? fineState)
        {
            slip.Add(SlipLine.Heading(item.BookTitle));
            slip.Add(new SlipLine("Issue number", item.IssueNumber));
            slip.Add(new SlipLine("Accession number", item.AccessionNumber));
            slip.Add(new SlipLine("Member", $"{item.BorrowerName} ({item.BorrowerNumber})"));
            slip.Add(new SlipLine("Due date", item.DueDateDisplay));
            slip.Add(new SlipLine("Return date", DateTime.Now.ToString("dd-MMM-yyyy")));
            slip.Add(new SlipLine("Condition", item.SelectedCondition));
            if (fine > 0)
            {
                slip.Add(new SlipLine("Fine", $"Rs. {fine:N0} ({fineState})"));
                slip.Add(new SlipLine("Received amount", $"Rs. {payment:N0}"));
            }
        }

        [RelayCommand(CanExecute = nameof(HasSlip))]
        private void PrintReturnSlip() => _promptService.ShowSlip(_lastSlipTitle, _lastSlip!);

        [RelayCommand]
        private void ClearAll()
        {
            PendingReturns.Clear();
            SelectedItem = null;
            _lastSlip = null;
            HasSlip = false;
            AccessionNumber = WaiverReason = Remarks = string.Empty;
            PaymentMode = PayNow;
            StatusMessage = ErrorMessage = string.Empty;
        }
    }
}
