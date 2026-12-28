using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Desktop.Services
{
    public interface IRecordDetailsService
    {
        void OpenMemberProfile(int memberId, MemberType memberType);
        Task OpenBookDetailsAsync(int bookMasterId);
        Task<bool> ShowStudentFormAsync(int? studentId);
        Task<bool> ShowFacultyFormAsync(int? facultyId);
        Task<bool> ShowVisitFormAsync(int? visitId);
        bool ShowFeedbackForm(VisitorFeedback? feedback);
    }
}
