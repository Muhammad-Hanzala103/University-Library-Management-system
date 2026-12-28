using System;
using System.Collections.Generic;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Core.Entities
{
    /// <summary>What a student account may do. Only an active student can borrow and moves to the next semester.</summary>
    public static class StudentStates
    {
        public const string Active = "Active";
        public const string Frozen = "Frozen";
        public const string Left = "Left";
        public const string Inactive = "Inactive";

        public static IReadOnlyList<string> All { get; } = [Active, Frozen, Left, Inactive];
    }

    public class Student : EntityBase
    {
        public string RegistrationNumber { get; set; } = string.Empty;
        public string AdmissionNumber { get; set; } = string.Empty;
        public string RollNumber { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string FatherName { get; set; } = string.Empty;
        public string Program { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Batch { get; set; } = string.Empty;
        public string Semester { get; set; } = string.Empty;
        public string Session { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string? CNIC { get; set; }
        public string Address { get; set; } = string.Empty;
        public string? PhotoPath { get; set; }
        
        public int PageNumber { get; set; }
        public int RegisterNumber { get; set; }
        
        public string LibraryStatus { get; set; } = StudentStates.Active;

        /// <summary>When the student was frozen, left or became active again.</summary>
        public DateTime? StatusChangedAt { get; set; }

        /// <summary>The stored status and the account switch as one state.</summary>
        public string AccountState => LibraryStatus is StudentStates.Frozen or StudentStates.Left
            ? LibraryStatus
            : ActiveStatus ? StudentStates.Active : StudentStates.Inactive;

        public string AccountStateText => LibraryStatus is StudentStates.Frozen or StudentStates.Left && StatusChangedAt.HasValue
            ? $"{LibraryStatus} since {StatusChangedAt.Value.ToLocalTime():dd-MMM-yyyy}"
            : AccountState;

        public void SetAccountState(string state)
        {
            var status = state is StudentStates.Frozen or StudentStates.Left ? state : StudentStates.Active;
            var previous = LibraryStatus is StudentStates.Frozen or StudentStates.Left ? LibraryStatus : StudentStates.Active;
            if (status != previous)
            {
                StatusChangedAt = DateTime.UtcNow;
            }

            LibraryStatus = status;
            ActiveStatus = state == StudentStates.Active;
        }

        public ClearanceStatus ClearanceStatus { get; set; } = ClearanceStatus.NotCleared;
        public DateTime? ClearanceDate { get; set; }
        public string? ClearanceRemarks { get; set; }
        public int? ClearedByUserId { get; set; }
        public bool ActiveStatus { get; set; } = true;

        public virtual ICollection<IssueRecord> IssueRecords { get; set; } = new List<IssueRecord>();
        public virtual ICollection<Reservation> Reservations { get; set; } = new List<Reservation>();
        public virtual ICollection<Fine> Fines { get; set; } = new List<Fine>();
        public virtual ICollection<NotificationRecord> NotificationRecords { get; set; } = new List<NotificationRecord>();
    }
}
