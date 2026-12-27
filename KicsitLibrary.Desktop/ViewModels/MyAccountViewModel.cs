using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>The start page of students, faculty, staff and visitors. It only shows their own record.</summary>
    public partial class MyAccountViewModel : ObservableObject, INavigationTarget
    {
        private readonly IAuthenticationService _authService;
        private readonly IConsumerService _consumerService;
        private readonly INavigationService _navigationService;
        private readonly ISessionService _sessionService;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasProfile))]
        private ConsumerProfileViewModel? _profile;

        [ObservableProperty] private string _greeting = string.Empty;
        [ObservableProperty] private string _message = string.Empty;

        public bool HasProfile => Profile != null;

        public MyAccountViewModel(
            IAuthenticationService authService,
            IConsumerService consumerService,
            INavigationService navigationService,
            ISessionService sessionService)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        }

        public Task OnNavigatedToAsync(object? parameter)
        {
            var user = _authService.CurrentUser ?? throw new InvalidOperationException("Sign in is required.");
            Greeting = $"Welcome, {user.FullName}";
            if (user.LinkedStudentId is { } studentId)
            {
                Profile = new ConsumerProfileViewModel(_consumerService, studentId, MemberType.Student);
            }
            else if (user.LinkedFacultyId is { } facultyId)
            {
                Profile = new ConsumerProfileViewModel(_consumerService, facultyId, MemberType.FacultyStaff);
            }
            else
            {
                Message = string.IsNullOrWhiteSpace(user.MemberNumber)
                    ? "You can search the library catalog. This account is not connected to a borrowing record."
                    : $"No member record matches {user.MemberNumber} yet. Ask the librarian to add your record, then sign in again.";
            }

            return Task.CompletedTask;
        }

        [RelayCommand]
        private void OpenCatalog() => _navigationService.NavigateTo(ViewNames.BookCatalog);

        [RelayCommand]
        private void OpenSecurity() => _sessionService.ShowAccountSecurity();
    }
}
