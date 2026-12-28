using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class CreateAccountViewModel : ObservableObject, IDialogViewModel
    {
        private readonly IAccountService _accountService;

        public event Action<bool>? CloseRequested;

        public IReadOnlyList<string> Roles => RoleNames.Requestable;
        public IReadOnlyList<string> Programs => LibraryValidator.Programs;
        public IReadOnlyList<string> Departments => LibraryValidator.Departments;

        [ObservableProperty] private string _fullName = string.Empty;
        [ObservableProperty] private string _username = string.Empty;
        [ObservableProperty] private string _email = string.Empty;
        [ObservableProperty] private string _phoneNumber = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsStudent))]
        [NotifyPropertyChangedFor(nameof(NeedsMemberNumber))]
        [NotifyPropertyChangedFor(nameof(NeedsDepartment))]
        [NotifyPropertyChangedFor(nameof(MemberNumberLabel))]
        [NotifyPropertyChangedFor(nameof(MemberNumberHint))]
        [NotifyPropertyChangedFor(nameof(CnicLabel))]
        private string _selectedRole = RoleNames.Student;

        [ObservableProperty] private string _memberNumber = string.Empty;
        [ObservableProperty] private string? _selectedProgram;
        [ObservableProperty] private string? _selectedDepartment;
        [ObservableProperty] private string _cnic = string.Empty;
        [ObservableProperty] private string _remarks = string.Empty;
        [ObservableProperty] private string _password = string.Empty;
        [ObservableProperty] private string _confirmPassword = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private string _successMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;

        public bool IsStudent => RoleNames.IsStudent(SelectedRole);
        public bool NeedsMemberNumber => IsStudent || RoleNames.IsEmployee(SelectedRole);
        public bool NeedsDepartment => NeedsMemberNumber;
        public string MemberNumberLabel => IsStudent ? "Registration number" : "Personnel number";
        public string MemberNumberHint => IsStudent ? "Digits only" : "As printed on your staff card";
        public string CnicLabel => SelectedRole is RoleNames.Visitor or RoleNames.Auditor ? "CNIC (required)" : "CNIC (optional)";

        public CreateAccountViewModel(IAccountService accountService)
        {
            _accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
        }

        partial void OnCnicChanged(string value)
        {
            var formatted = LibraryValidator.FormatCnic(value);
            if (formatted != value)
            {
                Cnic = formatted;
            }
        }

        partial void OnMemberNumberChanged(string value)
        {
            if (IsStudent && LibraryValidator.DigitsOnly(value) is var digits && digits != value)
            {
                MemberNumber = digits;
            }
        }

        [RelayCommand]
        private async Task SubmitAsync()
        {
            ErrorMessage = string.Empty;
            IsBusy = true;
            try
            {
                var result = await _accountService.RegisterAsync(new AccountRegistrationRequest
                {
                    FullName = FullName,
                    Username = Username,
                    Email = Email,
                    PhoneNumber = PhoneNumber,
                    RequestedRole = SelectedRole,
                    MemberNumber = NeedsMemberNumber ? MemberNumber : string.Empty,
                    Program = IsStudent ? SelectedProgram ?? string.Empty : string.Empty,
                    Department = NeedsDepartment ? SelectedDepartment ?? string.Empty : string.Empty,
                    Cnic = Cnic,
                    Remarks = Remarks,
                    Password = Password,
                    ConfirmPassword = ConfirmPassword
                });
                if (result.Succeeded)
                {
                    Password = ConfirmPassword = string.Empty;
                    SuccessMessage = result.Message;
                    CloseRequested?.Invoke(true);
                }
                else
                {
                    ErrorMessage = result.Message;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The request could not be saved. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
