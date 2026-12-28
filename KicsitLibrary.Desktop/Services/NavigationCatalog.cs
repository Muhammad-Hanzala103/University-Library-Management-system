using System;
using System.Collections.Generic;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.ViewModels;

namespace KicsitLibrary.Desktop.Services
{
    /// <summary>
    /// One sidebar entry. An entry either opens a page (ViewModelType) or a dialog (DialogKey).
    /// No permissions means that every signed in person may use it.
    /// </summary>
    public sealed record NavigationEntry(
        string Name,
        string Group,
        string Glyph,
        Type? ViewModelType,
        string[] Permissions,
        string? DialogKey = null,
        bool IsForMembersOnly = false,
        bool IsForStaffOnly = false);

    public static class NavigationCatalog
    {
        public const string AddMaterialDialog = "AddMaterial";
        public const string AuthorsDialog = "Authors";
        public const string PublishersDialog = "Publishers";
        public const string CategoriesDialog = "Categories";
        public const string RacksDialog = "Racks";
        public const string LabelsDialog = "Labels";

        private const string Core = "CORE";
        private const string Books = "BOOK MANAGEMENT";
        private const string Circulation = "CIRCULATION";
        private const string People = "PEOPLE";
        private const string Management = "MANAGEMENT";
        private const string SystemGroup = "SYSTEM";

        public static IReadOnlyList<NavigationEntry> Entries { get; } =
        [
            new(ViewNames.Dashboard, Core, "\uE80F", typeof(DashboardViewModel), [], IsForStaffOnly: true),
            new(ViewNames.MyAccount, Core, "\uE77B", typeof(MyAccountViewModel), [], IsForMembersOnly: true),

            new(ViewNames.BookCatalog, Books, "\uE82D", typeof(BookCatalogViewModel), []),
            new("Add Material", Books, "\uE710", null, [Permissions.ManageBooks], AddMaterialDialog),
            new("Authors", Books, "\uE70F", null, [Permissions.ManageBooks], AuthorsDialog),
            new("Publishers", Books, "\uE731", null, [Permissions.ManageBooks], PublishersDialog),
            new("Categories", Books, "\uE8FD", null, [Permissions.ManageBooks], CategoriesDialog),
            new("Racks and Shelves", Books, "\uE8F1", null, [Permissions.ManageBooks], RacksDialog),
            new("Barcode Labels", Books, "\uE749", null, [Permissions.ManageBooks], LabelsDialog),

            new(ViewNames.IssueMaterial, Circulation, "\uE898", typeof(IssueMaterialViewModel), [Permissions.IssueBook]),
            new(ViewNames.ReceiveMaterial, Circulation, "\uE896", typeof(ReceiveMaterialViewModel), [Permissions.ReceiveBook]),
            new(ViewNames.Reservations, Circulation, "\uE823", typeof(ReservationManagementViewModel), [Permissions.ManageReservations]),
            new(ViewNames.OverdueReminders, Circulation, "\uE814", typeof(OverdueRemindersViewModel), [Permissions.ManageFines, Permissions.ManageReservations]),
            new(ViewNames.Fines, Circulation, "\uE8C7", typeof(FinesManagementViewModel), [Permissions.ManageFines]),

            new(ViewNames.Students, People, "\uE716", typeof(StudentsManagementViewModel), [Permissions.ViewMembers, Permissions.ManageMembers]),
            new(ViewNames.FacultyAndStaff, People, "\uE77B", typeof(FacultyStaffManagementViewModel), [Permissions.ViewMembers, Permissions.ManageMembers]),
            new(ViewNames.Visits, People, "\uE8D4", typeof(VisitRecordsViewModel), [Permissions.ManageVisits]),
            new(ViewNames.VisitorFeedback, People, "\uE8BD", typeof(VisitRecordsViewModel), [Permissions.ManageVisits]),
            new(ViewNames.LibraryClearance, People, "\uE8FB", typeof(ClearanceDashboardViewModel), [Permissions.ManageMembers]),

            new(ViewNames.Inventory, Management, "\uE7B8", typeof(InventoryManagementViewModel), [Permissions.ViewInventory]),
            new(ViewNames.StockVerification, Management, "\uE73E", typeof(StockVerificationViewModel), [Permissions.ViewInventory]),
            new(ViewNames.ImportData, Management, "\uE8B5", typeof(ImportViewModel), [Permissions.ManageBooks, Permissions.ManageMembers]),
            new(ViewNames.Reports, Management, "\uE9D2", typeof(ReportsDashboardViewModel), [Permissions.ViewReports]),
            new(ViewNames.AuditRecords, Management, "\uE9D9", typeof(AuditRecordsViewModel), [Permissions.ViewAudits]),
            new(ViewNames.Notifications, Management, "\uEA8F", typeof(NotificationCenterViewModel), [Permissions.ManageFines, Permissions.ManageReservations, Permissions.ManageSystem]),
            new(ViewNames.Documents, Management, "\uE8A5", typeof(DocumentManagementViewModel), [Permissions.ViewDocuments]),
            new(ViewNames.ActivityLogs, Management, "\uE81C", typeof(ActivityLogsViewModel), [Permissions.ManageUsers, Permissions.ViewAudits]),

            new(ViewNames.Settings, SystemGroup, "\uE713", typeof(SettingsManagementViewModel), [Permissions.ManageSystem]),
            new(ViewNames.Backup, SystemGroup, "\uE74E", typeof(BackupManagementViewModel), [Permissions.ViewBackups]),
            new(ViewNames.Restore, SystemGroup, "\uE777", typeof(RestoreManagementViewModel), [Permissions.ViewRestores]),
            new(ViewNames.UserManagement, SystemGroup, "\uE7EE", typeof(UserManagementViewModel), [Permissions.ManageUsers])
        ];
    }

    /// <summary>Implemented by pages that load data or accept a parameter when they are opened.</summary>
    public interface INavigationTarget
    {
        System.Threading.Tasks.Task OnNavigatedToAsync(object? parameter);
    }
}
