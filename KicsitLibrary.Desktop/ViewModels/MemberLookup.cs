using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed record MemberCategory(string Name, MemberType Type)
    {
        public static IReadOnlyList<MemberCategory> All { get; } =
        [
            new("Student", MemberType.Student),
            new("Faculty and staff", MemberType.FacultyStaff)
        ];

        public static MemberCategory For(MemberType type) => All.First(item => item.Type == type);
    }

    /// <summary>A student or a faculty and staff member, described the same way for every page.</summary>
    public sealed class MemberCard
    {
        public MemberCard(Student student)
        {
            Id = student.Id;
            Type = MemberType.Student;
            Number = student.RegistrationNumber;
            Name = student.Name;
            Detail = $"{student.Program}, semester {student.Semester}, batch {student.Batch}";
            Department = student.Department;
            IsActive = student.AccountState == StudentStates.Active;
            StatusText = student.AccountStateText;
            PhotoPath = string.IsNullOrWhiteSpace(student.PhotoPath) ? null : student.PhotoPath;
        }

        public MemberCard(FacultyStaff member)
        {
            Id = member.Id;
            Type = MemberType.FacultyStaff;
            Number = member.PersonnelNumber;
            Name = member.Name;
            Detail = member.Designation;
            Department = member.Department;
            IsActive = member.ActiveStatus;
            StatusText = IsActive ? "Active" : "Inactive";
        }

        public int Id { get; }
        public MemberType Type { get; }
        public string Category => MemberCategory.For(Type).Name;
        public string Number { get; }
        public string Name { get; }
        public string Detail { get; }
        public string Department { get; }
        public bool IsActive { get; }
        public string StatusText { get; }
        public string? PhotoPath { get; }

        public static MemberCard? From(object? member) => member switch
        {
            Student student => new MemberCard(student),
            FacultyStaff staff => new MemberCard(staff),
            _ => null
        };

        public static async Task<IReadOnlyList<MemberCard>> SearchAsync(
            IConsumerService consumers,
            MemberType type,
            string text,
            int limit = 8) => type == MemberType.Student
            ? (await consumers.SearchStudentsAsync(text.Trim(), null, null, null, null, null))
                .Take(limit).Select(item => new MemberCard(item)).ToList()
            : (await consumers.SearchFacultyStaffAsync(text.Trim(), null, null, null))
                .Take(limit).Select(item => new MemberCard(item)).ToList();
    }

    /// <summary>Opens the reservation form with a title and a member already selected.</summary>
    public sealed record ReservationRequest(int BookMasterId, string AccessionNumber, MemberCard? Member);
}
