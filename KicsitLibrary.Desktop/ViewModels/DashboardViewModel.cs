using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One number on the dashboard. A card opens its page when the user may see it.</summary>
    public sealed record DashboardCard(string Title, string Value, string Detail, string Glyph, string Tone, string ViewName)
    {
        public string Hint => $"Open {ViewName}";
    }

    public partial class DashboardViewModel : PageViewModel, INavigationTarget
    {
        private readonly IDashboardService _dashboardService;
        private readonly INavigationService _navigationService;
        private readonly IAuthenticationService _authService;

        [ObservableProperty] private IReadOnlyList<DashboardCard> _attentionCards = [];
        [ObservableProperty] private IReadOnlyList<DashboardCard> _holdingCards = [];
        [ObservableProperty] private IReadOnlyList<DashboardCard> _memberCards = [];
        [ObservableProperty] private IReadOnlyList<DashboardCard> _officeCards = [];
        [ObservableProperty] private string _greeting = string.Empty;
        [ObservableProperty] private string _updatedAt = string.Empty;

        public bool CanIssue => _navigationService.CanNavigateTo(ViewNames.IssueMaterial);
        public bool CanReceive => _navigationService.CanNavigateTo(ViewNames.ReceiveMaterial);
        public bool CanReserve => _navigationService.CanNavigateTo(ViewNames.Reservations);
        public bool CanViewReports => _navigationService.CanNavigateTo(ViewNames.Reports);

        public DashboardViewModel(
            IDashboardService dashboardService,
            INavigationService navigationService,
            IAuthenticationService authService)
        {
            _dashboardService = dashboardService ?? throw new ArgumentNullException(nameof(dashboardService));
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        }

        public Task OnNavigatedToAsync(object? parameter)
        {
            var hour = DateTime.Now.Hour;
            var part = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
            Greeting = $"{part}, {_authService.CurrentUser?.FullName}";
            return LoadStatsAsync();
        }

        [RelayCommand]
        public Task LoadStatsAsync() => RunAsync(async () =>
        {
            Show(await _dashboardService.GetDashboardStatsAsync());
            UpdatedAt = $"Updated {DateTime.Now:hh:mm tt}";
        }, "The statistics could not be loaded.");

        private void Show(DashboardStats stats)
        {
            AttentionCards =
            [
                new("Overdue loans", $"{stats.OverdueBooks:N0}", "Not returned by the due date", "\uE814", stats.OverdueBooks > 0 ? "Danger" : "Normal", ViewNames.OverdueReminders),
                new("Unpaid fines", $"Rs. {stats.PendingFines:N0}", $"Rs. {stats.FineCollectedToday:N0} collected today", "\uE8C7", stats.PendingFines > 0 ? "Warning" : "Normal", ViewNames.Fines),
                new("Ready for pickup", $"{stats.ReadyForPickupReservations:N0}", $"{stats.ActiveReservations:N0} active reservation(s)", "\uE823", "Normal", ViewNames.Reservations),
                new("Waiting notices", $"{stats.PendingNotifications:N0}", "Not delivered or not read yet", "\uEA8F", "Normal", ViewNames.Notifications)
            ];
            HoldingCards =
            [
                new("Titles", $"{stats.TotalUniqueTitles:N0}", stats.TitlesByDepartment.Count == 0 ? $"{stats.TotalAccessionCopies:N0} copies in total" : $"{string.Join(", ", stats.TitlesByDepartment.Take(4))}. {stats.TotalAccessionCopies:N0} copies in total", "\uE82D", "Normal", ViewNames.BookCatalog),
                new("Available copies", $"{stats.AvailableBooks:N0}", "On the shelf now", "\uE73E", "Normal", ViewNames.BookCatalog),
                new("On loan", $"{stats.IssuedBooks:N0}", "With members", "\uE898", "Normal", ViewNames.ReceiveMaterial),
                new("Held copies", $"{stats.ReservedBooks:N0}", "Set aside for reservations", "\uE72E", "Normal", ViewNames.Reservations),
                new("Lost copies", $"{stats.LostBooks:N0}", "Marked as lost", "\uE711", stats.LostBooks > 0 ? "Warning" : "Normal", ViewNames.StockVerification),
                new("Damaged copies", $"{stats.DamagedBooks:N0}", "Need repair or replacement", "\uE90F", stats.DamagedBooks > 0 ? "Warning" : "Normal", ViewNames.StockVerification)
            ];
            MemberCards =
            [
                new("Students", $"{stats.TotalStudents:N0}", $"{stats.ClearedStudents:N0} cleared", "\uE716", "Normal", ViewNames.Students),
                new("Permanent faculty", $"{stats.TotalFaculty:N0}", "Active records", "\uE77B", "Normal", ViewNames.FacultyAndStaff),
                new("Visiting faculty", $"{stats.TotalVisitingFaculty:N0}", "Active records", "\uE77B", "Normal", ViewNames.FacultyAndStaff),
                new("Staff", $"{stats.TotalStaff:N0}", "Active records", "\uE77B", "Normal", ViewNames.FacultyAndStaff)
            ];
            OfficeCards =
            [
                new("Fines this month", $"Rs. {stats.FineCollectedThisMonth:N0}", "Collected so far", "\uE8C7", "Normal", ViewNames.Fines),
                stats.UpcomingVisits > 0
                    ? new("Visits due soon", $"{stats.UpcomingVisits:N0}", $"{stats.NextVisit}. Read the last observations", "\uE8D4", "Warning", ViewNames.Visits)
                    : new("Visitor records", $"{stats.VisitRecords:N0}", "Visits on file", "\uE8D4", "Normal", ViewNames.Visits),
                new("Audit records", $"{stats.AuditRecords:N0}", "Audits on file", "\uE9D9", "Normal", ViewNames.AuditRecords),
                new("Furniture and equipment", $"{stats.FurnitureEquipmentTotal:N0}", "Items in inventory", "\uE7B8", "Normal", ViewNames.Inventory),
                new("New arrivals", $"{stats.NewArrivals:N0}", $"Copies bought in the last {stats.NewArrivalMonths} months", "\uE710", "Normal", ViewNames.BookCatalog),
                new("Activity today", $"{stats.TodayActivityCount:N0}", "Recorded actions", "\uE81C", "Normal", ViewNames.ActivityLogs)
            ];
        }

        [RelayCommand]
        private void OpenCard(DashboardCard? card)
        {
            if (card != null)
            {
                _navigationService.NavigateTo(card.ViewName);
            }
        }

        [RelayCommand]
        private void QuickIssue() => _navigationService.NavigateTo(ViewNames.IssueMaterial);

        [RelayCommand]
        private void QuickReceive() => _navigationService.NavigateTo(ViewNames.ReceiveMaterial);

        [RelayCommand]
        private void QuickReservation() => _navigationService.NavigateTo(ViewNames.Reservations);

        [RelayCommand]
        private void QuickReports() => _navigationService.NavigateTo(ViewNames.Reports);
    }
}
