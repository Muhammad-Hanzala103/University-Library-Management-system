using System;
using System.Collections.Generic;
using KicsitLibrary.Core.Entities;

namespace KicsitLibrary.Core.Models
{
    public static class AccountStatuses
    {
        public const string PendingApproval = "PendingApproval";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Deactivated = "Deactivated";
    }

    public static class RoleNames
    {
        public const string SuperAdmin = "Super Admin";
        public const string Admin = "Admin";
        public const string Librarian = "Librarian";
        public const string AssistantLibrarian = "Assistant Librarian";
        public const string Student = "Student";
        public const string Faculty = "Faculty";
        public const string VisitingFaculty = "Visiting Faculty";
        public const string Staff = "Staff";
        public const string Auditor = "Auditor";
        public const string Visitor = "Visitor";
        public const string Viewer = "Read Only Viewer";

        /// <summary>Roles a person may ask for when creating an account. None is granted automatically.</summary>
        public static readonly IReadOnlyList<string> Requestable =
            [Student, Faculty, Staff, Visitor, Auditor, Librarian, Admin];

        public static bool IsStudent(string? role) => role == Student;
        public static bool IsEmployee(string? role) => role is Faculty or VisitingFaculty or Staff;

        /// <summary>Roles that only see their own library record and the catalog.</summary>
        public static bool IsMember(string? role) =>
            role is Student or Faculty or VisitingFaculty or Staff or Visitor;
    }

    public enum SignInStatus
    {
        Succeeded,
        InvalidCredentials,
        LockedOut,
        PendingApproval,
        Rejected,
        Inactive,
        TwoFactorRequired,
        TwoFactorDeliveryFailed,
        ExternalAccountRejected,
        NotConfigured,
        Cancelled,
        Failed
    }

    public sealed class SignInResult
    {
        public SignInStatus Status { get; init; }
        public string Message { get; init; } = string.Empty;
        public User? User { get; init; }
        public string? MaskedEmail { get; init; }
        public bool Succeeded => Status == SignInStatus.Succeeded;
    }

    public sealed class AccountOperationResult
    {
        public bool Succeeded { get; init; }
        public string Message { get; init; } = string.Empty;

        /// <summary>Shown once to the administrator. Never stored or logged.</summary>
        public string? TemporaryPassword { get; init; }

        public IReadOnlyList<string> RecoveryCodes { get; init; } = [];

        public static AccountOperationResult Success(string message) => new() { Succeeded = true, Message = message };
        public static AccountOperationResult Failure(string message) => new() { Message = message };
    }

    public sealed class PasswordResetRequestResult
    {
        /// <summary>True when the delivery channel works, whether or not the account exists.</summary>
        public bool CanEnterCode { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class AccountRegistrationRequest
    {
        public string FullName { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string ConfirmPassword { get; set; } = string.Empty;
        public string RequestedRole { get; set; } = RoleNames.Student;
        public string MemberNumber { get; set; } = string.Empty;
        public string Program { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Cnic { get; set; } = string.Empty;
        public string Remarks { get; set; } = string.Empty;
    }

    public sealed class AccountListItem
    {
        public int UserId { get; init; }
        public string FullName { get; init; } = string.Empty;
        public string Username { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public string? PhoneNumber { get; init; }
        public string RequestedRole { get; init; } = string.Empty;
        public string AssignedRole { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string? MemberNumber { get; init; }
        public string? Cnic { get; init; }
        public string? Program { get; init; }
        public string? Department { get; init; }
        public string? RequestRemarks { get; init; }
        public string LinkedRecord { get; init; } = string.Empty;
        public bool HasLinkedRecord { get; init; }
        public DateTime CreatedAt { get; init; }
        public string? ApprovedBy { get; init; }
        public DateTime? ApprovedAt { get; init; }
        public string? ApprovalRemarks { get; init; }
        public DateTime? LastLoginAt { get; init; }
        public bool IsTwoFactorEnabled { get; init; }
        public bool IsPending => Status == AccountStatuses.PendingApproval;
        public bool IsActive => Status == AccountStatuses.Approved;
    }

    public sealed class ExternalLoginStatus
    {
        public string Provider { get; init; } = string.Empty;
        public bool IsConfigured { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>Identity returned by an external provider after it verified the person.</summary>
    public sealed class ExternalIdentity
    {
        public string Provider { get; init; } = string.Empty;
        public string Subject { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public bool IsEmailVerified { get; init; }
    }
}
