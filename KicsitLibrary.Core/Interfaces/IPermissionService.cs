using System.Threading.Tasks;

namespace KicsitLibrary.Core.Interfaces
{
    public static class Permissions
    {
        public const string ManageUsers = "MANAGE_USERS";
        public const string ManageBooks = "MANAGE_BOOKS";
        public const string ManageMembers = "MANAGE_MEMBERS";
        public const string ViewMembers = "VIEW_MEMBERS";
        public const string IssueBook = "ISSUE_BOOK";
        public const string ReceiveBook = "RECEIVE_BOOK";
        public const string ManageFines = "MANAGE_FINES";
        public const string ManageReservations = "MANAGE_RESERVATIONS";
        public const string ViewReports = "VIEW_REPORTS";
        public const string ManageVisits = "MANAGE_VISITS";
        public const string ViewAudits = "VIEW_AUDITS";
        public const string ViewInventory = "VIEW_INVENTORY";
        public const string ManageSystem = "MANAGE_SYSTEM";
        public const string ViewBackups = "VIEW_BACKUPS";
        public const string ViewRestores = "VIEW_RESTORES";
        public const string ViewDocuments = "VIEW_DOCUMENTS";
    }

    /// <summary>Checks the signed in user. Super Admin passes every check.</summary>
    public interface IPermissionService
    {
        Task<bool> HasAnyAsync(params string[] permissionCodes);

        /// <summary>Throws UnauthorizedAccessException when none of the permissions is granted.</summary>
        Task RequireAnyAsync(params string[] permissionCodes);
    }
}
