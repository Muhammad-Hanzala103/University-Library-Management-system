using System;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services
{
    /// <summary>Opens member, visitor and catalog records. Each dialog has its own scope.</summary>
    public sealed class RecordDetailsService(IServiceScopeFactory scopeFactory) : IRecordDetailsService
    {
        public void OpenMemberProfile(int memberId, MemberType memberType)
        {
            using var scope = scopeFactory.CreateScope();
            var viewModel = new ConsumerProfileViewModel(
                scope.ServiceProvider.GetRequiredService<IConsumerService>(),
                memberId,
                memberType);
            DialogHost.ShowDialog(new ConsumerProfileWindow { DataContext = viewModel });
        }

        public async Task OpenBookDetailsAsync(int bookMasterId)
        {
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ICatalogDialogService>().ShowCopiesAsync(bookMasterId);
        }

        public async Task<bool> ShowStudentFormAsync(int? studentId)
        {
            using var scope = scopeFactory.CreateScope();
            var consumers = scope.ServiceProvider.GetRequiredService<IConsumerService>();
            var student = studentId.HasValue ? await consumers.GetStudentByIdAsync(studentId.Value) : null;
            return DialogHost.ShowDialog(new StudentFormWindow { DataContext = new StudentFormViewModel(consumers, student) });
        }

        public async Task<bool> ShowFacultyFormAsync(int? facultyId)
        {
            using var scope = scopeFactory.CreateScope();
            var consumers = scope.ServiceProvider.GetRequiredService<IConsumerService>();
            var member = facultyId.HasValue ? await consumers.GetFacultyStaffByIdAsync(facultyId.Value) : null;
            return DialogHost.ShowDialog(new FacultyStaffFormWindow { DataContext = new FacultyStaffFormViewModel(consumers, member) });
        }

        public async Task<bool> ShowVisitFormAsync(int? visitId)
        {
            using var scope = scopeFactory.CreateScope();
            var consumers = scope.ServiceProvider.GetRequiredService<IConsumerService>();
            var record = visitId.HasValue ? await consumers.GetVisitRecordByIdAsync(visitId.Value) : null;
            return DialogHost.ShowDialog(new VisitRecordWindow
            {
                DataContext = new VisitRecordFormViewModel(
                    consumers,
                    scope.ServiceProvider.GetRequiredService<IAuthenticationService>(),
                    record)
            });
        }

        public bool ShowFeedbackForm(VisitorFeedback? feedback)
        {
            using var scope = scopeFactory.CreateScope();
            return DialogHost.ShowDialog(new VisitorFeedbackWindow
            {
                DataContext = new VisitorFeedbackFormViewModel(
                    scope.ServiceProvider.GetRequiredService<IConsumerService>(),
                    scope.ServiceProvider.GetRequiredService<IAuthenticationService>(),
                    feedback)
            });
        }
    }
}
