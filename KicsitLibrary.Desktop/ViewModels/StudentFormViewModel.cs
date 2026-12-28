using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class StudentFormViewModel : ObservableObject, IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        private readonly IConsumerService _consumerService;
        private readonly Student? _editingStudent;
        private readonly LiveCheck _duplicateCheck;

        [ObservableProperty]
        private string _windowTitle = "Register New Student";

        // Lists for combo boxes
        public ObservableCollection<string> Programs { get; } = new(KicsitLibrary.Core.Helpers.LibraryValidator.Programs);
        public ObservableCollection<string> Departments { get; } = new();
        public ObservableCollection<string> Batches { get; } = new(MemberOptions.Batches);

        // Form Fields
        [ObservableProperty]
        private string _registrationNumber = string.Empty;

        [ObservableProperty]
        private string _admissionNumber = string.Empty;

        [ObservableProperty]
        private string _rollNumber = string.Empty;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private string _fatherName = string.Empty;

        [ObservableProperty]
        private string _selectedProgram = "BSCS";

        [ObservableProperty]
        private string _selectedDepartment = "Computer Science";

        [ObservableProperty]
        private string _selectedBatch = DateTime.Today.Year.ToString();

        [ObservableProperty]
        private string _semester = "1st";

        public IReadOnlyList<string> Semesters => MemberOptions.Semesters;
        public IReadOnlyList<string> Sessions => MemberOptions.Sessions;

        [ObservableProperty]
        private string _session = "Morning";

        [ObservableProperty]
        private string _email = string.Empty;

        [ObservableProperty]
        private string _phone = string.Empty;

        [ObservableProperty]
        private string _cnic = string.Empty;

        [ObservableProperty]
        private string _address = string.Empty;

        [ObservableProperty]
        private string _photoPath = string.Empty;

        [ObservableProperty]
        private int _pageNumber;

        [ObservableProperty]
        private int _registerNumber;

        public IReadOnlyList<string> AccountStates => StudentStates.All;

        [ObservableProperty]
        private string _accountState = StudentStates.Active;

        [ObservableProperty]
        private string _accountStateNote = string.Empty;

        [ObservableProperty]
        private string _duplicateNotice = string.Empty;

        partial void OnAccountStateChanged(string value) => AccountStateNote = value switch
        {
            StudentStates.Frozen => "A frozen student cannot borrow and keeps the current semester.",
            StudentStates.Left => "The student left the institute and cannot borrow.",
            StudentStates.Inactive => "The account is blocked.",
            _ => string.Empty
        };

        partial void OnEmailChanged(string value) => RequestDuplicateCheck();

        private void RequestDuplicateCheck()
        {
            if (!IsBusy)
            {
                _duplicateCheck.Request();
            }
        }

        private async Task FindDuplicatesAsync()
        {
            var taken = new List<string>();
            var number = RegistrationNumber.Trim();
            if (number.Length > 0 && await _consumerService.IsStudentRegistrationNumberDuplicateAsync(number, _editingStudent?.Id))
            {
                taken.Add($"registration number {number}");
            }

            if (LibraryValidator.DigitsOnly(Cnic).Length == 13 && await _consumerService.IsStudentCNICDuplicateAsync(Cnic.Trim(), _editingStudent?.Id))
            {
                taken.Add($"CNIC {Cnic}");
            }

            if (LibraryValidator.IsEmailValid(Email) && await _consumerService.IsStudentEmailDuplicateAsync(Email.Trim(), _editingStudent?.Id))
            {
                taken.Add($"email {Email.Trim()}");
            }

            DuplicateNotice = taken.Count == 0 ? string.Empty : $"Already registered: {string.Join(", ", taken)}.";
        }

        [ObservableProperty]
        private ClearanceStatus _clearanceStatus = ClearanceStatus.NotCleared;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        private bool _isFormattingCnic;

        partial void OnRegistrationNumberChanged(string value)
        {
            var digits = KicsitLibrary.Core.Helpers.LibraryValidator.DigitsOnly(value);
            if (digits != value)
            {
                RegistrationNumber = digits;
                return;
            }

            RequestDuplicateCheck();
        }

        partial void OnCnicChanged(string value)
        {
            if (_isFormattingCnic) return;
            _isFormattingCnic = true;
            try
            {
                var formatted = KicsitLibrary.Core.Helpers.LibraryValidator.FormatCnic(value);
                if (Cnic != formatted)
                {
                    Cnic = formatted;
                }

                RequestDuplicateCheck();
            }
            finally
            {
                _isFormattingCnic = false;
            }
        }

        public StudentFormViewModel(IConsumerService consumerService, Student? editingStudent)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _editingStudent = editingStudent;

            _duplicateCheck = new LiveCheck(FindDuplicatesAsync);
            IsBusy = true;
            LoadDepartments();

            if (_editingStudent != null)
            {
                WindowTitle = $"Edit Student: {_editingStudent.Name}";
                RegistrationNumber = _editingStudent.RegistrationNumber;
                AdmissionNumber = _editingStudent.AdmissionNumber;
                RollNumber = _editingStudent.RollNumber;
                Name = _editingStudent.Name;
                FatherName = _editingStudent.FatherName;
                SelectedProgram = _editingStudent.Program;
                SelectedDepartment = _editingStudent.Department;
                SelectedBatch = _editingStudent.Batch;
                Semester = _editingStudent.Semester;
                Session = _editingStudent.Session;
                Email = _editingStudent.Email;
                Phone = _editingStudent.Phone;
                Cnic = KicsitLibrary.Core.Helpers.LibraryValidator.FormatCnic(_editingStudent.CNIC);
                Address = _editingStudent.Address;
                PhotoPath = _editingStudent.PhotoPath ?? string.Empty;
                PageNumber = _editingStudent.PageNumber;
                RegisterNumber = _editingStudent.RegisterNumber;
                AccountState = _editingStudent.AccountState;
                if (AccountState != StudentStates.Active)
                {
                    AccountStateNote = $"{_editingStudent.AccountStateText}. {AccountStateNote}";
                }

                ClearanceStatus = _editingStudent.ClearanceStatus;
            }

            IsBusy = false;
        }

        private void LoadDepartments()
        {
            Departments.Clear();
            foreach (var d in KicsitLibrary.Core.Helpers.LibraryValidator.Departments)
            {
                Departments.Add(d);
            }

            if (_editingStudent != null)
            {
                SelectedDepartment = _editingStudent.Department;
            }
            else if (Departments.Count > 0)
            {
                SelectedDepartment = Departments[0];
            }
        }

        [RelayCommand]
        private void SelectPhoto()
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "Image Files (*.jpg; *.jpeg; *.png; *.webp)|*.jpg;*.jpeg;*.png;*.webp",
                Title = "Select Student Profile Photo"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    // Copy to app profile directory or set absolute path
                    var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KicsitLibrary", "Photos");
                    if (!Directory.Exists(appDataDir))
                    {
                        Directory.CreateDirectory(appDataDir);
                    }

                    var fileExtension = Path.GetExtension(openFileDialog.FileName);
                    var newFileName = $"{Guid.NewGuid()}{fileExtension}";
                    var destinationPath = Path.Combine(appDataDir, newFileName);

                    File.Copy(openFileDialog.FileName, destinationPath, true);
                    PhotoPath = destinationPath;
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"Failed to copy photo: {ex.Message}";
                }
            }
        }

        [RelayCommand]
        private async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(RegistrationNumber))
            {
                ErrorMessage = "Registration Number is required.";
                return;
            }
            if (!KicsitLibrary.Core.Helpers.LibraryValidator.IsRegistrationNumberValid(RegistrationNumber))
            {
                ErrorMessage = "Registration Number must contain numbers only.";
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedProgram) || !KicsitLibrary.Core.Helpers.LibraryValidator.Programs.Contains(SelectedProgram))
            {
                ErrorMessage = "Invalid Program selection.";
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedDepartment) || !KicsitLibrary.Core.Helpers.LibraryValidator.Departments.Contains(SelectedDepartment))
            {
                ErrorMessage = "Invalid Department selection.";
                return;
            }
            if (string.IsNullOrWhiteSpace(Name))
            {
                ErrorMessage = "Student Name is required.";
                return;
            }
            if (string.IsNullOrWhiteSpace(RollNumber))
            {
                ErrorMessage = "Roll Number is required.";
                return;
            }

            await _duplicateCheck.StopAsync();
            IsBusy = true;
            ErrorMessage = string.Empty;

            try
            {
                // Validate duplicate Reg No
                var isRegDuplicate = await _consumerService.IsStudentRegistrationNumberDuplicateAsync(
                    RegistrationNumber.Trim(), _editingStudent?.Id);
                if (isRegDuplicate)
                {
                    ErrorMessage = $"Registration Number '{RegistrationNumber}' already exists.";
                    IsBusy = false;
                    return;
                }

                // Validate duplicate CNIC if filled
                if (!string.IsNullOrWhiteSpace(Cnic))
                {
                    if (!KicsitLibrary.Core.Helpers.LibraryValidator.IsCnicValid(Cnic))
                    {
                        ErrorMessage = "CNIC must look like 12345-1234567-1.";
                        IsBusy = false;
                        return;
                    }

                    var isCnicDuplicate = await _consumerService.IsStudentCNICDuplicateAsync(
                        Cnic.Trim(), _editingStudent?.Id);
                    if (isCnicDuplicate)
                    {
                        ErrorMessage = $"CNIC '{Cnic}' is already registered to another member.";
                        IsBusy = false;
                        return;
                    }
                }

                // Validate email format and duplicates if filled
                if (!string.IsNullOrWhiteSpace(Email))
                {
                    if (!KicsitLibrary.Core.Helpers.LibraryValidator.IsEmailValid(Email))
                    {
                        ErrorMessage = "Enter a valid email address, for example name@example.com.";
                        IsBusy = false;
                        return;
                    }

                    var isEmailDuplicate = await _consumerService.IsStudentEmailDuplicateAsync(
                        Email.Trim(), _editingStudent?.Id);
                    if (isEmailDuplicate)
                    {
                        ErrorMessage = $"Email '{Email}' is already registered to another student.";
                        IsBusy = false;
                        return;
                    }
                }

                // Validate phone format if filled
                if (!string.IsNullOrWhiteSpace(Phone))
                {
                    if (!KicsitLibrary.Core.Helpers.LibraryValidator.IsPhoneValid(Phone))
                    {
                        ErrorMessage = "Enter a valid phone number.";
                        IsBusy = false;
                        return;
                    }
                }

                var student = _editingStudent ?? new Student();
                student.RegistrationNumber = RegistrationNumber.Trim().ToUpperInvariant();
                student.AdmissionNumber = AdmissionNumber.Trim();
                student.RollNumber = RollNumber.Trim().ToUpperInvariant();
                student.Name = Name.Trim();
                student.FatherName = FatherName.Trim();
                student.Program = SelectedProgram;
                student.Department = SelectedDepartment;
                student.Batch = SelectedBatch;
                student.Semester = Semester.Trim();
                student.Session = Session.Trim();
                student.Email = Email.Trim();
                student.Phone = Phone.Trim();
                student.CNIC = string.IsNullOrWhiteSpace(Cnic) ? null : Cnic.Trim();
                student.Address = Address.Trim();
                student.PhotoPath = string.IsNullOrWhiteSpace(PhotoPath) ? null : PhotoPath;
                student.PageNumber = PageNumber;
                student.RegisterNumber = RegisterNumber;
                student.SetAccountState(AccountState);
                student.ClearanceStatus = ClearanceStatus;

                if (_editingStudent == null)
                {
                    await _consumerService.AddStudentAsync(student);
                }
                else
                {
                    await _consumerService.UpdateStudentAsync(student);
                }

                CloseRequested?.Invoke(true);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The student was not saved. {ex.Message}";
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
