using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Reservations;

/// <summary>
/// Moves the reservation queue forward. A ready reservation always holds one physical copy
/// (copy status Reserved, accession number stored on the reservation), so one copy can never be
/// promised to two members.
/// </summary>
internal sealed class ReservationQueueProcessor(
    KicsitLibraryDbContext context,
    INotificationService? notificationService)
{
    private static readonly ReservationStatus[] ActiveStatuses =
        [ReservationStatus.Pending, ReservationStatus.Available];

    /// <summary>
    /// Sets an available copy aside for the next eligible member. Returns null when nobody is waiting.
    /// </summary>
    public async Task<(Reservation Reservation, int NotificationsCreated)?> HoldForNextMemberAsync(
        BookCopy copy,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        if (copy.AvailabilityStatus != BookStatus.Available)
        {
            return null;
        }

        var waiting = await context.Reservations
            .Include(item => item.BookMaster)
            .Include(item => item.Student)
            .Include(item => item.FacultyStaff)
            .Where(item => item.BookMasterId == copy.BookMasterId && item.Status == ReservationStatus.Pending)
            .OrderBy(item => item.ReservationDate)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var reservation = waiting.FirstOrDefault(IsMemberEligible);
        if (reservation == null)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        reservation.Status = ReservationStatus.Available;
        reservation.AccessionNumber = copy.AccessionNumber;
        reservation.AvailableAt = now;
        reservation.ExpiryDate = now.AddDays(await GetPickupDaysAsync(cancellationToken));
        reservation.Remarks = Append(reservation.Remarks, "A copy is available for collection.");
        copy.AvailabilityStatus = BookStatus.Reserved;
        context.ActivityLogs.Add(new ActivityLog
        {
            Action = "Reservation Available",
            Detail = $"Reservation {reservation.ReservationNumber} is ready for pickup with copy {copy.AccessionNumber}.",
            UserId = userId,
            IpAddress = "127.0.0.1"
        });
        await context.SaveChangesAsync(cancellationToken);

        var notifications = notificationService == null
            ? 0
            : await notificationService.CreateReservationAvailableNotificationsAsync(
                reservation,
                userId,
                cancellationToken);
        return (reservation, notifications);
    }

    /// <summary>Puts the held copy back on the shelf. The caller saves the change.</summary>
    public async Task<BookCopy?> ReleaseHeldCopyAsync(
        Reservation reservation,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reservation.AccessionNumber))
        {
            return null;
        }

        var copy = await context.BookCopies.FirstOrDefaultAsync(
            item => item.BookMasterId == reservation.BookMasterId &&
                    item.AccessionNumber == reservation.AccessionNumber &&
                    item.AvailabilityStatus == BookStatus.Reserved,
            cancellationToken);
        if (copy != null)
        {
            copy.AvailabilityStatus = BookStatus.Available;
        }

        return copy;
    }

    /// <summary>
    /// Matches every free copy with the queue. Used after a cancellation or expiry and by the background worker.
    /// </summary>
    public async Task<int> ProcessAsync(
        int? bookMasterId,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        var copies = await context.BookCopies
            .Where(copy => copy.AvailabilityStatus == BookStatus.Available &&
                           (bookMasterId == null || copy.BookMasterId == bookMasterId) &&
                           context.Reservations.Any(reservation =>
                               reservation.BookMasterId == copy.BookMasterId &&
                               reservation.Status == ReservationStatus.Pending))
            .OrderBy(copy => copy.CopyNumber)
            .ThenBy(copy => copy.Id)
            .ToListAsync(cancellationToken);
        var held = 0;
        foreach (var copy in copies)
        {
            if (await HoldForNextMemberAsync(copy, userId, cancellationToken) != null)
            {
                held++;
            }
        }

        return held;
    }

    /// <summary>
    /// Expires reservations whose date has passed, frees their copies and serves the next member in each queue.
    /// </summary>
    public async Task<int> ExpireAsync(
        DateTime cutoffUtc,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        var expired = await context.Reservations
            .Where(reservation =>
                ActiveStatuses.Contains(reservation.Status) &&
                reservation.ExpiryDate < cutoffUtc)
            .ToListAsync(cancellationToken);
        if (expired.Count == 0)
        {
            return 0;
        }

        var titlesWithFreedCopies = new HashSet<int>();
        foreach (var reservation in expired)
        {
            if (await ReleaseHeldCopyAsync(reservation, cancellationToken) != null)
            {
                titlesWithFreedCopies.Add(reservation.BookMasterId);
            }

            reservation.Status = ReservationStatus.Expired;
            reservation.Remarks = Append(
                reservation.Remarks,
                "Expired automatically after the configured hold period.");
            context.ActivityLogs.Add(new ActivityLog
            {
                Action = "Reservation Expired",
                Detail = $"Reservation {reservation.ReservationNumber} expired automatically.",
                UserId = userId,
                IpAddress = "127.0.0.1"
            });
        }

        await context.SaveChangesAsync(cancellationToken);
        foreach (var title in titlesWithFreedCopies)
        {
            await ProcessAsync(title, userId, cancellationToken);
        }

        return expired.Count;
    }

    public async Task<int> GetPickupDaysAsync(CancellationToken cancellationToken = default) =>
        await ReadDaysAsync("ReservationExpiryDays", cancellationToken) ?? 3;

    /// <summary>How long a request may wait in the queue before a copy becomes available.</summary>
    public async Task<int> GetWaitingDaysAsync(CancellationToken cancellationToken = default) =>
        await ReadDaysAsync("PendingReservationDays", cancellationToken) ??
        await GetPickupDaysAsync(cancellationToken);

    private async Task<int?> ReadDaysAsync(string key, CancellationToken cancellationToken)
    {
        var value = await context.SystemSettings.AsNoTracking()
            .Where(setting => setting.Key == key)
            .Select(setting => setting.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return int.TryParse(value, out var days) && days > 0 ? days : null;
    }

    private static bool IsMemberEligible(Reservation reservation) =>
        reservation.MemberType == MemberType.Student
            ? reservation.Student is { ActiveStatus: true, ClearanceStatus: ClearanceStatus.NotCleared }
            : reservation.FacultyStaff is { ActiveStatus: true, ClearanceStatus: ClearanceStatus.NotCleared };

    private static string Append(string? existing, string text) =>
        string.IsNullOrWhiteSpace(existing) ? text : $"{existing} | {text}";
}
