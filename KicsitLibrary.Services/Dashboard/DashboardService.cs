using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Data;
using KicsitLibrary.Services.Circulation;

namespace KicsitLibrary.Services.Dashboard
{
    public class DashboardService : IDashboardService
    {
        private readonly KicsitLibraryDbContext _context;

        public DashboardService(KicsitLibraryDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<DashboardStats> GetDashboardStatsAsync()
        {
            var localToday = DateTime.Today;
            var todayUtc = DateTime.SpecifyKind(localToday, DateTimeKind.Local).ToUniversalTime();

            var stats = new DashboardStats();

            // Book Copy Statuses
            var copyGroups = await _context.BookCopies
                .Where(bc => !bc.IsDeleted)
                .GroupBy(bc => bc.AvailabilityStatus)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();

            stats.TotalBooks = copyGroups.Sum(cg => cg.Count);
            stats.TotalAccessionCopies = stats.TotalBooks;

            stats.AvailableBooks = copyGroups.FirstOrDefault(g => g.Status == BookStatus.Available)?.Count ?? 0;
            stats.IssuedBooks = copyGroups.FirstOrDefault(g => g.Status == BookStatus.Issued)?.Count ?? 0;
            stats.ReservedBooks = copyGroups.FirstOrDefault(g => g.Status == BookStatus.Reserved)?.Count ?? 0;
            stats.TotalReservations = await _context.Reservations.CountAsync(r => !r.IsDeleted);
            stats.ActiveReservations = await _context.Reservations.CountAsync(r => !r.IsDeleted && (r.Status == ReservationStatus.Pending || r.Status == ReservationStatus.Available));
            stats.ReadyForPickupReservations = await _context.Reservations.CountAsync(r => !r.IsDeleted && r.Status == ReservationStatus.Available);
            stats.ExpiredReservations = await _context.Reservations.CountAsync(r => !r.IsDeleted && r.Status == ReservationStatus.Expired);
            stats.OverdueBooks = await _context.IssueRecords
                .CountAsync(ir =>
                    !ir.IsDeleted &&
                    ir.ReceiveRecord == null &&
                    ir.ExpectedReturnDate < todayUtc);
            stats.LostBooks = copyGroups.FirstOrDefault(g => g.Status == BookStatus.Lost)?.Count ?? 0;
            stats.DamagedBooks = copyGroups.FirstOrDefault(g => g.Status == BookStatus.Damaged)?.Count ?? 0;

            // Unique Titles
            stats.TotalUniqueTitles = await _context.BookMasters.CountAsync(bm => !bm.IsDeleted);

            // Students
            stats.TotalStudents = await _context.Students.CountAsync(s => !s.IsDeleted);
            stats.ClearedStudents = await _context.Students.CountAsync(s => !s.IsDeleted && s.ClearanceStatus == ClearanceStatus.Cleared);
            stats.NotClearedStudents = stats.TotalStudents - stats.ClearedStudents;

            // Faculty & Staff
            var facultyStaffGroups = await _context.FacultyStaff
                .Where(fs => !fs.IsDeleted)
                .GroupBy(fs => fs.FacultyType)
                .Select(g => new { Type = g.Key, Count = g.Count() })
                .ToListAsync();

            stats.TotalFaculty = facultyStaffGroups.FirstOrDefault(g => g.Type == FacultyType.PermanentFaculty)?.Count ?? 0;
            stats.TotalVisitingFaculty = facultyStaffGroups.FirstOrDefault(g => g.Type == FacultyType.VisitingFaculty)?.Count ?? 0;
            stats.TotalStaff = facultyStaffGroups.FirstOrDefault(g => g.Type == FacultyType.Staff)?.Count ?? 0;

            // Fines
            // SQLite cannot sum decimals, so the amounts are added in memory.
            stats.PendingFines = (await _context.Fines
                .Where(f => f.PaymentStatus == FineStatus.Unpaid || f.PaymentStatus == FineStatus.Partial)
                .Select(f => f.RemainingAmount)
                .ToListAsync()).Sum();
            stats.FineCollectedToday = await FineTotals.GetCollectedSinceAsync(_context, localToday);
            stats.FineCollectedThisMonth = await FineTotals.GetCollectedSinceAsync(
                _context,
                new DateTime(localToday.Year, localToday.Month, 1));

            // Other counts
            stats.NewArrivalMonths = int.TryParse(
                await _context.SystemSettings.Where(s => s.Key == "NewArrivalMonths").Select(s => s.Value).FirstOrDefaultAsync(),
                out var months) && months > 0 ? months : 5;
            var arrivedSince = localToday.AddMonths(-stats.NewArrivalMonths);
            stats.NewArrivals = await _context.BookCopies.CountAsync(bc => bc.BookMaster.PurchaseDate >= arrivedSince);

            stats.TitlesByDepartment = (await _context.BookMasters
                    .GroupBy(bm => bm.DepartmentCategory.Name)
                    .Select(group => new { group.Key, Count = group.Count() })
                    .ToListAsync())
                .OrderByDescending(item => item.Count)
                .Select(item => $"{item.Key} {item.Count:N0}")
                .ToList();

            // The next inspection is announced ten days ahead, with time left to act on the last observations.
            var followUpLimit = localToday.AddDays(11);
            var followUps = await _context.VisitRecords
                .Where(vr => vr.NextFollowUpDate >= localToday && vr.NextFollowUpDate < followUpLimit)
                .OrderBy(vr => vr.NextFollowUpDate)
                .Select(vr => new { vr.OrganizationName, vr.NextFollowUpDate })
                .ToListAsync();
            stats.UpcomingVisits = followUps.Count;
            stats.NextVisit = followUps.Count == 0
                ? string.Empty
                : $"{followUps[0].OrganizationName} on {followUps[0].NextFollowUpDate:dd-MMM-yyyy}";

            stats.AuditRecords = await _context.AuditRecords.CountAsync(ar => !ar.IsDeleted);
            stats.VisitRecords = await _context.VisitRecords.CountAsync(vr => !vr.IsDeleted);
            
            stats.FurnitureEquipmentTotal = await _context.InventoryItems
                .Where(ii => !ii.IsDeleted)
                .SumAsync(ii => ii.Quantity);

            stats.PendingNotifications = await _context.NotificationRecords
                .CountAsync(nr => !nr.IsDeleted && nr.Status == NotificationStatus.Pending);

            stats.TodayActivityCount = await _context.ActivityLogs
                .CountAsync(l => !l.IsDeleted && l.CreatedAt >= todayUtc);
            return stats;
        }
    }
}
