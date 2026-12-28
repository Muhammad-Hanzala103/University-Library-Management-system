using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One loan on the return desk. The fine uses the same policy as the saved return.</summary>
    public partial class PendingReturnItemViewModel : ObservableObject
    {
        private readonly decimal _surcharge;
        private readonly Action _onFineChanged;

        public IssueRecord Issue { get; }
        public int WaitingReservations { get; }
        public string IssueNumber => Issue.IssueNumber;
        public string AccessionNumber => Issue.AccessionNumber;
        public string BookTitle => Issue.BookCopy.BookMaster.Title;
        public string BorrowerName => Issue.Student?.Name ?? Issue.FacultyStaff?.Name ?? "Unknown member";
        public string BorrowerNumber => Issue.Student?.RegistrationNumber ?? Issue.FacultyStaff?.PersonnelNumber ?? string.Empty;
        public string BorrowerTypeDisplay => MemberCategory.For(Issue.MemberType).Name;
        public int BorrowerId => (Issue.MemberType == MemberType.Student ? Issue.StudentId : Issue.FacultyStaffId) ?? 0;
        public string IssueDateDisplay => Issue.IssueDate.ToLocalTime().ToString("dd-MMM-yyyy");
        public string DueDateDisplay => Issue.ExpectedReturnDate.ToLocalTime().ToString("dd-MMM-yyyy");
        public string QueueMessage => WaitingReservations == 0
            ? "No reservation is waiting for this title."
            : $"{WaitingReservations} reservation(s) waiting. The copy will be held for the next member.";
        public bool HasQueue => WaitingReservations > 0;

        public IReadOnlyList<string> Conditions { get; } =
            [ReturnFineCalculator.NormalCondition, ReturnFineCalculator.DamagedCondition, ReturnFineCalculator.LostCondition];

        [ObservableProperty] private int _overdueDays;
        [ObservableProperty] private decimal _calculatedFine;
        [ObservableProperty] private string _fineBreakdown = string.Empty;
        [ObservableProperty] private string _selectedCondition = ReturnFineCalculator.NormalCondition;

        public PendingReturnItemViewModel(IssueRecord issue, decimal surcharge, int waitingReservations, Action onFineChanged)
        {
            Issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _surcharge = surcharge;
            WaitingReservations = waitingReservations;
            _onFineChanged = onFineChanged ?? throw new ArgumentNullException(nameof(onFineChanged));
            UpdateFine();
        }

        partial void OnSelectedConditionChanged(string value)
        {
            UpdateFine();
            _onFineChanged();
        }

        private void UpdateFine()
        {
            var fine = ReturnFineCalculator.Calculate(
                Issue.ExpectedReturnDate,
                DateTime.UtcNow,
                Issue.FinePerDay,
                SelectedCondition,
                Issue.BookCopy.BookMaster.PurchasePrice,
                _surcharge);
            OverdueDays = fine.OverdueDays;
            CalculatedFine = fine.Total;
            var overdue = fine.OverdueDays > 0
                ? $"{fine.OverdueDays} day(s) x Rs. {Issue.FinePerDay:N0} = Rs. {fine.OverdueAmount:N0}"
                : "Returned on time";
            FineBreakdown = fine.ReplacementAmount > 0
                ? $"{overdue}. Replacement Rs. {fine.ReplacementAmount:N0}"
                : overdue;
        }
    }
}
