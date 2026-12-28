using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;

namespace KicsitLibrary.Services.Consumer
{
    public class ConsumerService : IConsumerService
    {
        private const string LastPromotionKey = "LastSemesterPromotionAt";
        private readonly KicsitLibraryDbContext _context;
        private readonly IPermissionService? _permissionService;

        public ConsumerService(KicsitLibraryDbContext context, IPermissionService? permissionService = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _permissionService = permissionService;
        }

        private Task RequireAsync(string permission) =>
            _permissionService?.RequireAnyAsync(permission) ?? Task.CompletedTask;

        /// <summary>A member with open loans or unpaid fines must settle them before the record is archived.</summary>
        private async Task EnsureMemberHasNoOpenItemsAsync(int memberId, MemberType type)
        {
            if (await _context.IssueRecords.AnyAsync(ir =>
                    (type == MemberType.Student ? ir.StudentId : ir.FacultyStaffId) == memberId && ir.ReceiveRecord == null))
            {
                throw new InvalidOperationException("This member still has library material on loan.");
            }

            if (await _context.Fines.AnyAsync(fine =>
                    (type == MemberType.Student ? fine.StudentId : fine.FacultyStaffId) == memberId &&
                    (fine.PaymentStatus == FineStatus.Unpaid || fine.PaymentStatus == FineStatus.Partial)))
            {
                throw new InvalidOperationException("This member still has unpaid fines.");
            }
        }

        // ==========================================
        // STUDENTS MANAGEMENT
        // ==========================================
        public async Task<IEnumerable<Student>> GetAllStudentsAsync()
        {
            return await _context.Students
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.RegistrationNumber)
                .ToListAsync();
        }

        public async Task<IEnumerable<Student>> SearchStudentsAsync(
            string? query,
            string? program,
            string? department,
            string? batch,
            ClearanceStatus? clearanceStatus,
            bool? activeStatus)
        {
            var studentQuery = _context.Students.AsNoTracking().Where(s => !s.IsDeleted);

            if (!string.IsNullOrWhiteSpace(query))
            {
                var q = query.Trim().ToLowerInvariant();
                studentQuery = studentQuery.Where(s => 
                    s.Name.ToLower().Contains(q) || 
                    s.RegistrationNumber.ToLower().Contains(q) || 
                    s.RollNumber.ToLower().Contains(q) || 
                    s.FatherName.ToLower().Contains(q) ||
                    s.Email.ToLower().Contains(q) ||
                    (s.CNIC != null && s.CNIC.ToLower().Contains(q)));
            }

            if (!string.IsNullOrWhiteSpace(program))
            {
                studentQuery = studentQuery.Where(s => s.Program == program);
            }

            if (!string.IsNullOrWhiteSpace(department))
            {
                studentQuery = studentQuery.Where(s => s.Department == department);
            }

            if (!string.IsNullOrWhiteSpace(batch))
            {
                studentQuery = studentQuery.Where(s => s.Batch == batch);
            }

            if (clearanceStatus.HasValue)
            {
                studentQuery = studentQuery.Where(s => s.ClearanceStatus == clearanceStatus.Value);
            }

            if (activeStatus.HasValue)
            {
                studentQuery = studentQuery.Where(s => s.ActiveStatus == activeStatus.Value);
            }

            return await studentQuery.OrderBy(s => s.RegistrationNumber).ToListAsync();
        }

        public async Task<Student?> GetStudentByIdAsync(int id)
        {
            return await _context.Students
                .FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted);
        }

        public async Task<Student?> GetStudentByRegistrationNumberAsync(string registrationNumber)
        {
            return await _context.Students
                .FirstOrDefaultAsync(s => s.RegistrationNumber == registrationNumber && !s.IsDeleted);
        }

        public async Task AddStudentAsync(Student student)
        {
            await RequireAsync(Permissions.ManageMembers);
            if (!LibraryValidator.IsRegistrationNumberValid(student.RegistrationNumber))
            {
                throw new ArgumentException("Registration Number must contain numbers only.");
            }

            if (string.IsNullOrWhiteSpace(student.Program) || !LibraryValidator.Programs.Contains(student.Program))
            {
                throw new ArgumentException("Invalid student Program.");
            }

            if (string.IsNullOrWhiteSpace(student.Department) || !LibraryValidator.Departments.Contains(student.Department))
            {
                throw new ArgumentException("Invalid student Department.");
            }

            if (!string.IsNullOrWhiteSpace(student.CNIC) && !LibraryValidator.IsCnicValid(student.CNIC))
            {
                throw new ArgumentException("Invalid CNIC format.");
            }

            ValidateContact(student.Name, student.Email, student.Phone);
            if (await IsStudentRegistrationNumberDuplicateAsync(student.RegistrationNumber))
            {
                throw new InvalidOperationException($"Duplicate Student Registration Number detected: {student.RegistrationNumber}");
            }

            if (!string.IsNullOrWhiteSpace(student.CNIC) && await IsStudentCNICDuplicateAsync(student.CNIC))
            {
                throw new InvalidOperationException($"Duplicate CNIC detected: {student.CNIC}");
            }

            if (!string.IsNullOrWhiteSpace(student.Email) && await IsStudentEmailDuplicateAsync(student.Email))
            {
                throw new InvalidOperationException($"Duplicate Email detected: {student.Email}");
            }

            await _context.Students.AddAsync(student);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateStudentAsync(Student student)
        {
            await RequireAsync(Permissions.ManageMembers);
            if (!LibraryValidator.IsRegistrationNumberValid(student.RegistrationNumber))
            {
                throw new ArgumentException("Registration Number must contain numbers only.");
            }

            if (string.IsNullOrWhiteSpace(student.Program) || !LibraryValidator.Programs.Contains(student.Program))
            {
                throw new ArgumentException("Invalid student Program.");
            }

            if (string.IsNullOrWhiteSpace(student.Department) || !LibraryValidator.Departments.Contains(student.Department))
            {
                throw new ArgumentException("Invalid student Department.");
            }

            if (!string.IsNullOrWhiteSpace(student.CNIC) && !LibraryValidator.IsCnicValid(student.CNIC))
            {
                throw new ArgumentException("Invalid CNIC format.");
            }

            ValidateContact(student.Name, student.Email, student.Phone);
            if (await IsStudentRegistrationNumberDuplicateAsync(student.RegistrationNumber, student.Id))
            {
                throw new InvalidOperationException($"Duplicate Student Registration Number detected: {student.RegistrationNumber}");
            }

            if (!string.IsNullOrWhiteSpace(student.CNIC) && await IsStudentCNICDuplicateAsync(student.CNIC, student.Id))
            {
                throw new InvalidOperationException($"Duplicate CNIC detected: {student.CNIC}");
            }

            if (!string.IsNullOrWhiteSpace(student.Email) && await IsStudentEmailDuplicateAsync(student.Email, student.Id))
            {
                throw new InvalidOperationException($"Duplicate Email detected: {student.Email}");
            }

            _context.UpdateRecord(student);
            await _context.SaveChangesAsync();
        }

        public async Task<SemesterPromotion> PromoteSemestersAsync(int userId, bool checkOnly)
        {
            await RequireAsync(Permissions.ManageMembers);
            var students = await _context.Students.ToListAsync();
            int promoted = 0, frozen = 0, last = 0, notActive = 0, unreadable = 0;
            foreach (var student in students)
            {
                if (student.AccountState == StudentStates.Frozen)
                {
                    frozen++;
                }
                else if (student.AccountState != StudentStates.Active || student.ClearanceStatus == ClearanceStatus.Cleared)
                {
                    notActive++;
                }
                else if (SemesterRules.Read(student.Semester) is not { } semester)
                {
                    unreadable++;
                }
                else if (semester >= SemesterRules.GetLast(student.Program))
                {
                    last++;
                }
                else
                {
                    promoted++;
                    if (!checkOnly)
                    {
                        student.Semester = SemesterRules.All[semester];
                        student.UpdatedAt = DateTime.UtcNow;
                    }
                }
            }

            var setting = await _context.SystemSettings.FirstOrDefaultAsync(item => item.Key == LastPromotionKey);
            DateTime? previous = DateTime.TryParse(
                setting?.Value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var saved)
                ? saved
                : null;
            if (!checkOnly && promoted > 0)
            {
                if (setting == null)
                {
                    setting = new SystemSettings { Key = LastPromotionKey, Group = "Members", Description = "UTC time of the last semester promotion" };
                    _context.SystemSettings.Add(setting);
                }

                setting.Value = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                _context.ActivityLogs.Add(new ActivityLog
                {
                    UserId = userId,
                    Action = "Semester Promotion",
                    Detail = $"{promoted} student(s) moved to the next semester. {frozen} frozen student(s) stayed where they are."
                });
                await _context.SaveChangesAsync();
            }

            return new SemesterPromotion(promoted, frozen, last, notActive, unreadable, previous);
        }

        public async Task DeleteStudentAsync(int id, string reason, int userId)
        {
            await RequireAsync(Permissions.ManageMembers);
            var student = await _context.Students.FindAsync(id);
            if (student != null)
            {
                await EnsureMemberHasNoOpenItemsAsync(id, MemberType.Student);
                student.IsDeleted = true;
                student.DeletedAt = DateTime.UtcNow;
                student.DeletedReason = reason;
                student.DeletedByUserId = userId;

                var serialized = JsonSerializer.Serialize(student, new JsonSerializerOptions 
                { 
                    ReferenceHandler = ReferenceHandler.IgnoreCycles 
                });

                await _context.DeletedRecordArchives.AddAsync(new DeletedRecordArchive
                {
                    TableName = "Students",
                    RecordId = student.Id,
                    SerializedData = serialized,
                    DeletedByUserId = userId,
                    DeletedAt = DateTime.UtcNow,
                    DeletedReason = reason
                });

                await _context.SaveChangesAsync();
            }
        }

        public async Task<bool> IsStudentRegistrationNumberDuplicateAsync(string regNum, int? excludeId = null)
        {
            // Archived records still own their number in the database.
            var query = _context.Students.IgnoreQueryFilters().Where(s => s.RegistrationNumber == regNum);
            if (excludeId.HasValue)
            {
                query = query.Where(s => s.Id != excludeId.Value);
            }
            return await query.AnyAsync();
        }

        public async Task<bool> IsStudentCNICDuplicateAsync(string cnic, int? excludeId = null)
        {
            var query = _context.Students.Where(s => s.CNIC == cnic && !s.IsDeleted);
            if (excludeId.HasValue)
            {
                query = query.Where(s => s.Id != excludeId.Value);
            }
            return await query.AnyAsync();
        }

        public async Task<bool> IsStudentEmailDuplicateAsync(string email, int? excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            var query = _context.Students.Where(s => s.Email.ToLower() == email.Trim().ToLower() && !s.IsDeleted);
            if (excludeId.HasValue)
            {
                query = query.Where(s => s.Id != excludeId.Value);
            }
            return await query.AnyAsync();
        }

        /// <summary>Visiting faculty and guests have no personnel number. Their CNIC identifies them instead.</summary>
        private static void UseCnicAsNumber(FacultyStaff member)
        {
            if (!string.IsNullOrWhiteSpace(member.PersonnelNumber))
            {
                return;
            }

            if (member.FacultyType is not (FacultyType.VisitingFaculty or FacultyType.Guest))
            {
                throw new ArgumentException("Personnel Number is required.");
            }

            if (string.IsNullOrWhiteSpace(member.CNIC))
            {
                throw new ArgumentException("Enter the CNIC of a visiting member without a personnel number.");
            }

            member.PersonnelNumber = member.CNIC;
        }

        private static void ValidateContact(string name, string email, string phone)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Name is required.");
            }

            if (!string.IsNullOrWhiteSpace(email) && !LibraryValidator.IsEmailValid(email))
            {
                throw new ArgumentException("Invalid Email format.");
            }

            if (!string.IsNullOrWhiteSpace(phone) && !LibraryValidator.IsPhoneValid(phone))
            {
                throw new ArgumentException("Invalid Phone number.");
            }
        }

        // ==========================================
        // FACULTY & STAFF MANAGEMENT
        // ==========================================
        public async Task<IEnumerable<FacultyStaff>> GetAllFacultyStaffAsync()
        {
            return await _context.FacultyStaff
                .Where(fs => !fs.IsDeleted)
                .OrderBy(fs => fs.Name)
                .ToListAsync();
        }

        public async Task<IEnumerable<FacultyStaff>> SearchFacultyStaffAsync(
            string? query,
            FacultyType? facultyType,
            string? department,
            bool? activeStatus)
        {
            var fsQuery = _context.FacultyStaff.AsNoTracking().Where(fs => !fs.IsDeleted);

            if (!string.IsNullOrWhiteSpace(query))
            {
                var q = query.Trim().ToLowerInvariant();
                fsQuery = fsQuery.Where(fs => 
                    fs.Name.ToLower().Contains(q) || 
                    fs.PersonnelNumber.ToLower().Contains(q) || 
                    fs.Designation.ToLower().Contains(q) ||
                    fs.Email.ToLower().Contains(q) ||
                    (fs.CNIC != null && fs.CNIC.ToLower().Contains(q)));
            }

            if (facultyType.HasValue)
            {
                fsQuery = fsQuery.Where(fs => fs.FacultyType == facultyType.Value);
            }

            if (!string.IsNullOrWhiteSpace(department))
            {
                fsQuery = fsQuery.Where(fs => fs.Department == department);
            }

            if (activeStatus.HasValue)
            {
                fsQuery = fsQuery.Where(fs => fs.ActiveStatus == activeStatus.Value);
            }

            return await fsQuery.OrderBy(fs => fs.Name).ToListAsync();
        }

        public async Task<FacultyStaff?> GetFacultyStaffByIdAsync(int id)
        {
            return await _context.FacultyStaff
                .FirstOrDefaultAsync(fs => fs.Id == id && !fs.IsDeleted);
        }

        public async Task<FacultyStaff?> GetFacultyStaffByPersonnelNumberAsync(string personnelNumber)
        {
            return await _context.FacultyStaff
                .FirstOrDefaultAsync(fs => fs.PersonnelNumber == personnelNumber && !fs.IsDeleted);
        }

        public async Task AddFacultyStaffAsync(FacultyStaff facultyStaff)
        {
            await RequireAsync(Permissions.ManageMembers);
            if (string.IsNullOrWhiteSpace(facultyStaff.Department) || !LibraryValidator.Departments.Contains(facultyStaff.Department))
            {
                throw new ArgumentException("Invalid Department.");
            }

            if (!string.IsNullOrWhiteSpace(facultyStaff.CNIC) && !LibraryValidator.IsCnicValid(facultyStaff.CNIC))
            {
                throw new ArgumentException("Invalid CNIC format.");
            }

            UseCnicAsNumber(facultyStaff);

            ValidateContact(facultyStaff.Name, facultyStaff.Email, facultyStaff.Phone);
            if (await IsFacultyPersonnelNumberDuplicateAsync(facultyStaff.PersonnelNumber))
            {
                throw new InvalidOperationException($"Duplicate Personnel Number detected: {facultyStaff.PersonnelNumber}");
            }

            if (!string.IsNullOrWhiteSpace(facultyStaff.CNIC) && await IsFacultyCNICDuplicateAsync(facultyStaff.CNIC))
            {
                throw new InvalidOperationException($"Duplicate CNIC detected: {facultyStaff.CNIC}");
            }

            await _context.FacultyStaff.AddAsync(facultyStaff);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateFacultyStaffAsync(FacultyStaff facultyStaff)
        {
            await RequireAsync(Permissions.ManageMembers);
            if (string.IsNullOrWhiteSpace(facultyStaff.Department) || !LibraryValidator.Departments.Contains(facultyStaff.Department))
            {
                throw new ArgumentException("Invalid Department.");
            }

            if (!string.IsNullOrWhiteSpace(facultyStaff.CNIC) && !LibraryValidator.IsCnicValid(facultyStaff.CNIC))
            {
                throw new ArgumentException("Invalid CNIC format.");
            }

            UseCnicAsNumber(facultyStaff);

            ValidateContact(facultyStaff.Name, facultyStaff.Email, facultyStaff.Phone);
            if (await IsFacultyPersonnelNumberDuplicateAsync(facultyStaff.PersonnelNumber, facultyStaff.Id))
            {
                throw new InvalidOperationException($"Duplicate Personnel Number detected: {facultyStaff.PersonnelNumber}");
            }

            if (!string.IsNullOrWhiteSpace(facultyStaff.CNIC) && await IsFacultyCNICDuplicateAsync(facultyStaff.CNIC, facultyStaff.Id))
            {
                throw new InvalidOperationException($"Duplicate CNIC detected: {facultyStaff.CNIC}");
            }

            _context.UpdateRecord(facultyStaff);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteFacultyStaffAsync(int id, string reason, int userId)
        {
            await RequireAsync(Permissions.ManageMembers);
            var fs = await _context.FacultyStaff.FindAsync(id);
            if (fs != null)
            {
                await EnsureMemberHasNoOpenItemsAsync(id, MemberType.FacultyStaff);
                fs.IsDeleted = true;
                fs.DeletedAt = DateTime.UtcNow;
                fs.DeletedReason = reason;
                fs.DeletedByUserId = userId;

                var serialized = JsonSerializer.Serialize(fs, new JsonSerializerOptions 
                { 
                    ReferenceHandler = ReferenceHandler.IgnoreCycles 
                });

                await _context.DeletedRecordArchives.AddAsync(new DeletedRecordArchive
                {
                    TableName = "FacultyStaff",
                    RecordId = fs.Id,
                    SerializedData = serialized,
                    DeletedByUserId = userId,
                    DeletedAt = DateTime.UtcNow,
                    DeletedReason = reason
                });

                await _context.SaveChangesAsync();
            }
        }

        public async Task<bool> IsFacultyPersonnelNumberDuplicateAsync(string personnelNum, int? excludeId = null)
        {
            // Archived records still own their number in the database.
            var query = _context.FacultyStaff.IgnoreQueryFilters().Where(fs => fs.PersonnelNumber == personnelNum);
            if (excludeId.HasValue)
            {
                query = query.Where(fs => fs.Id != excludeId.Value);
            }
            return await query.AnyAsync();
        }

        public async Task<bool> IsFacultyCNICDuplicateAsync(string cnic, int? excludeId = null)
        {
            var query = _context.FacultyStaff.Where(fs => fs.CNIC == cnic && !fs.IsDeleted);
            if (excludeId.HasValue)
            {
                query = query.Where(fs => fs.Id != excludeId.Value);
            }
            return await query.AnyAsync();
        }

        // ==========================================
        // VISITOR LOG RECORDS
        // ==========================================
        public async Task<IEnumerable<VisitRecord>> GetAllVisitRecordsAsync()
        {
            return await _context.VisitRecords
                .Include(vr => vr.CreatedByUser)
                .Where(vr => !vr.IsDeleted)
                .OrderByDescending(vr => vr.VisitDate)
                .ToListAsync();
        }

        public async Task<IEnumerable<VisitRecord>> SearchVisitRecordsAsync(
            string? organizationName,
            DateTime? date,
            string? purpose)
        {
            var query = _context.VisitRecords
                .Include(vr => vr.CreatedByUser)
                .Where(vr => !vr.IsDeleted);

            if (!string.IsNullOrWhiteSpace(organizationName))
            {
                query = query.Where(vr => vr.OrganizationName.ToLower().Contains(organizationName.Trim().ToLower()));
            }

            if (date.HasValue)
            {
                var targetDate = date.Value.Date;
                query = query.Where(vr => vr.VisitDate.Date == targetDate);
            }

            if (!string.IsNullOrWhiteSpace(purpose))
            {
                query = query.Where(vr => vr.Purpose.ToLower().Contains(purpose.Trim().ToLower()));
            }

            return await query.OrderByDescending(vr => vr.VisitDate).ToListAsync();
        }

        public async Task<VisitRecord?> GetVisitRecordByIdAsync(int id)
        {
            return await _context.VisitRecords
                .Include(vr => vr.CreatedByUser)
                .Include(vr => vr.VisitFiles)
                .FirstOrDefaultAsync(vr => vr.Id == id && !vr.IsDeleted);
        }

        public async Task AddVisitRecordAsync(VisitRecord record)
        {
            await RequireAsync(Permissions.ManageVisits);
            if (string.IsNullOrWhiteSpace(record.VisitNumber))
            {
                record.VisitNumber = await GenerateUniqueVisitNumberAsync();
            }

            await _context.VisitRecords.AddAsync(record);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateVisitRecordAsync(VisitRecord record)
        {
            await RequireAsync(Permissions.ManageVisits);
            _context.UpdateRecord(record);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteVisitRecordAsync(int id, string reason, int userId)
        {
            await RequireAsync(Permissions.ManageVisits);
            var record = await _context.VisitRecords.FindAsync(id);
            if (record != null)
            {
                record.IsDeleted = true;
                record.DeletedAt = DateTime.UtcNow;
                record.DeletedReason = reason;
                record.DeletedByUserId = userId;

                var serialized = JsonSerializer.Serialize(record, new JsonSerializerOptions 
                { 
                    ReferenceHandler = ReferenceHandler.IgnoreCycles 
                });

                await _context.DeletedRecordArchives.AddAsync(new DeletedRecordArchive
                {
                    TableName = "VisitRecords",
                    RecordId = record.Id,
                    SerializedData = serialized,
                    DeletedByUserId = userId,
                    DeletedAt = DateTime.UtcNow,
                    DeletedReason = reason
                });

                await _context.SaveChangesAsync();
            }
        }

        public async Task<string> GenerateUniqueVisitNumberAsync()
        {
            var prefix = "KICSIT-V-";
            var maxSequence = 0;

            var visitNumbers = await _context.VisitRecords
                .IgnoreQueryFilters()
                .Where(vr => vr.VisitNumber.StartsWith(prefix))
                .Select(vr => vr.VisitNumber)
                .ToListAsync();

            foreach (var vNum in visitNumbers)
            {
                var seqPart = vNum.Substring(prefix.Length);
                if (int.TryParse(seqPart, out var seqVal))
                {
                    if (seqVal > maxSequence)
                    {
                        maxSequence = seqVal;
                    }
                }
            }

            return $"{prefix}{(maxSequence + 1):D5}";
        }

        // ==========================================
        // HISTORY & PROFILE DETAILS
        // ==========================================
        public async Task<IEnumerable<IssueRecord>> GetBorrowingHistoryAsync(int memberId, MemberType type)
        {
            var query = _context.IssueRecords
                .Include(ir => ir.BookCopy).ThenInclude(bc => bc.BookMaster)
                .Include(ir => ir.ReceiveRecord)
                .Where(ir => !ir.IsDeleted);

            if (type == MemberType.Student)
            {
                query = query.Where(ir => ir.StudentId == memberId);
            }
            else
            {
                query = query.Where(ir => ir.FacultyStaffId == memberId);
            }

            return await query.OrderByDescending(ir => ir.IssueDate).ToListAsync();
        }

        public async Task<IEnumerable<Fine>> GetFineHistoryAsync(int memberId, MemberType type)
        {
            var query = _context.Fines
                .Include(f => f.IssueRecord).ThenInclude(ir => ir.BookCopy).ThenInclude(bc => bc.BookMaster)
                .Where(f => !f.IsDeleted);

            if (type == MemberType.Student)
            {
                query = query.Where(f => f.StudentId == memberId);
            }
            else
            {
                query = query.Where(f => f.FacultyStaffId == memberId);
            }

            return await query.OrderByDescending(f => f.CreatedAt).ToListAsync();
        }

        public async Task<IEnumerable<Reservation>> GetReservationHistoryAsync(int memberId, MemberType type)
        {
            var query = _context.Reservations
                .Include(r => r.BookMaster)
                .Where(r => !r.IsDeleted);

            if (type == MemberType.Student)
            {
                query = query.Where(r => r.StudentId == memberId);
            }
            else
            {
                query = query.Where(r => r.FacultyStaffId == memberId);
            }

            return await query.OrderByDescending(r => r.ReservationDate).ToListAsync();
        }

        // ==========================================
        // VISITOR FEEDBACK MANAGEMENT
        // ==========================================
        public async Task<IEnumerable<VisitorFeedback>> GetAllVisitorFeedbacksAsync()
        {
            return await _context.VisitorFeedbacks
                .AsNoTracking()
                .Where(vf => !vf.IsDeleted)
                .OrderByDescending(vf => vf.CreatedAt)
                .ToListAsync();
        }

        public async Task AddVisitorFeedbackAsync(VisitorFeedback feedback)
        {
            await RequireAsync(Permissions.ManageVisits);
            await _context.VisitorFeedbacks.AddAsync(feedback);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateVisitorFeedbackAsync(VisitorFeedback feedback)
        {
            await RequireAsync(Permissions.ManageVisits);
            _context.UpdateRecord(feedback);
            await _context.SaveChangesAsync();
        }
    }
}
