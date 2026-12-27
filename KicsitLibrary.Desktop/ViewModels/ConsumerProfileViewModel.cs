using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class ConsumerProfileViewModel : ObservableObject, IDialogViewModel
    {
        private readonly IConsumerService _consumerService;
        private readonly int _memberId;
        private readonly MemberType _memberType;

        public event Action<bool>? CloseRequested;

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(false);

        [ObservableProperty] private int _overdueCount;
        [ObservableProperty] private decimal _outstandingFines;

        // Details Display
        [ObservableProperty] private string _memberName = string.Empty;
        [ObservableProperty] private string _identifierLabel = string.Empty;
        [ObservableProperty] private string _identifierValue = string.Empty;
        [ObservableProperty] private string _department = string.Empty;
        [ObservableProperty] private string _memberTypeDisplay = string.Empty;
        [ObservableProperty] private string _programOrDesignationLabel = string.Empty;
        [ObservableProperty] private string _programOrDesignationValue = string.Empty;
        [ObservableProperty] private string _clearanceDisplay = string.Empty;
        [ObservableProperty] private string _email = string.Empty;
        [ObservableProperty] private string _phone = string.Empty;
        [ObservableProperty] private string _cnic = string.Empty;
        [ObservableProperty] private string _address = string.Empty;
        [ObservableProperty] private string _photoPath = string.Empty;
        [ObservableProperty] private string _statusDisplay = "Active";

        // Lists
        [ObservableProperty] private ObservableCollection<MemberLoanRow> _activeIssues = new();
        [ObservableProperty] private ObservableCollection<MemberLoanRow> _returnHistory = new();
        [ObservableProperty] private ObservableCollection<Fine> _fines = new();
        [ObservableProperty] private ObservableCollection<Reservation> _reservations = new();

        // Vector Images
        [ObservableProperty] private DrawingImage? _barcodeImage;
        [ObservableProperty] private DrawingImage? _qrCodeImage;

        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;

        public ConsumerProfileViewModel(IConsumerService consumerService, int memberId, MemberType memberType)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _memberId = memberId;
            _memberType = memberType;

            _ = LoadProfileAsync();
        }

        private async Task LoadProfileAsync()
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            try
            {
                string identifier = string.Empty;

                if (_memberType == MemberType.Student)
                {
                    var student = await _consumerService.GetStudentByIdAsync(_memberId);
                    if (student != null)
                    {
                        MemberName = student.Name;
                        IdentifierLabel = "Registration No";
                        IdentifierValue = student.RegistrationNumber;
                        identifier = student.RegistrationNumber;
                        Department = student.Department;
                        MemberTypeDisplay = "Student";
                        ProgramOrDesignationLabel = "Program / Batch";
                        ProgramOrDesignationValue = $"{student.Program} ({student.Batch})";
                        ClearanceDisplay = DescribeClearance(student.ClearanceStatus);
                        Email = student.Email;
                        Phone = student.Phone;
                        Cnic = string.IsNullOrWhiteSpace(student.CNIC) ? "N/A" : KicsitLibrary.Core.Helpers.LibraryValidator.FormatCnic(student.CNIC);
                        Address = student.Address;
                        PhotoPath = student.PhotoPath ?? string.Empty;
                        StatusDisplay = student.ActiveStatus ? "Active" : "Inactive";
                    }
                }
                else
                {
                    var fs = await _consumerService.GetFacultyStaffByIdAsync(_memberId);
                    if (fs != null)
                    {
                        MemberName = fs.Name;
                        IdentifierLabel = "Personnel No";
                        IdentifierValue = fs.PersonnelNumber;
                        identifier = fs.PersonnelNumber;
                        Department = fs.Department;
                        MemberTypeDisplay = fs.FacultyType.ToString();
                        ProgramOrDesignationLabel = "Designation";
                        ProgramOrDesignationValue = fs.Designation;
                        ClearanceDisplay = DescribeClearance(fs.ClearanceStatus);
                        Email = fs.Email;
                        Phone = fs.Phone;
                        Cnic = string.IsNullOrWhiteSpace(fs.CNIC) ? "N/A" : KicsitLibrary.Core.Helpers.LibraryValidator.FormatCnic(fs.CNIC);
                        Address = fs.Address;
                        StatusDisplay = fs.ActiveStatus ? "Active" : "Inactive";

                        // Load photo from local path
                        var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KicsitLibrary", "Photos");
                        var expectedPhoto = Path.Combine(appDataDir, $"Faculty-{fs.PersonnelNumber}.jpg");
                        if (File.Exists(expectedPhoto))
                        {
                            PhotoPath = expectedPhoto;
                        }
                    }
                }

                // Generate vector codes
                if (!string.IsNullOrEmpty(identifier))
                {
                    BarcodeImage = BarcodeGenerator.GenerateCode39(identifier);
                    QrCodeImage = QrCodeGenerator.GenerateQRCode(identifier);
                }

                // Load History
                var issues = await _consumerService.GetBorrowingHistoryAsync(_memberId, _memberType);
                ActiveIssues.Clear();
                ReturnHistory.Clear();
                foreach (var issue in issues.Select(record => new MemberLoanRow(record)))
                {
                    if (issue.ReturnedOn == null)
                    {
                        ActiveIssues.Add(issue);
                    }
                    else
                    {
                        ReturnHistory.Add(issue);
                    }
                }

                var fineRecords = await _consumerService.GetFineHistoryAsync(_memberId, _memberType);
                Fines.Clear();
                foreach (var fine in fineRecords)
                {
                    Fines.Add(fine);
                }

                OverdueCount = ActiveIssues.Count(issue => issue.DaysOverdue > 0);
                OutstandingFines = Fines.Sum(fine => fine.RemainingAmount);

                var reservationRecords = await _consumerService.GetReservationHistoryAsync(_memberId, _memberType);
                Reservations.Clear();
                foreach (var res in reservationRecords)
                {
                    Reservations.Add(res);
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The profile could not be loaded. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static string DescribeClearance(ClearanceStatus status) =>
            status == ClearanceStatus.Cleared ? "Cleared" : "Not cleared";
    }

    /// <summary>One loan in a member profile, with local dates and the current state.</summary>
    public sealed class MemberLoanRow(IssueRecord issue)
    {
        public int IssueId { get; } = issue.Id;
        public string IssueNumber { get; } = issue.IssueNumber;
        public string AccessionNumber { get; } = issue.AccessionNumber;
        public string Title { get; } = issue.BookCopy?.BookMaster?.Title ?? string.Empty;
        public DateTime IssuedOn { get; } = issue.IssueDate.ToLocalTime();
        public DateTime DueOn { get; } = issue.ExpectedReturnDate.ToLocalTime();
        public DateTime? ReturnedOn { get; } = issue.ReceiveRecord?.ReceiveDate.ToLocalTime();
        public int DaysOverdue { get; } = KicsitLibrary.Core.Helpers.OverdueCalculator.CalculateOverdueDaysFromUtc(
            issue.ExpectedReturnDate,
            issue.ReceiveRecord?.ReceiveDate ?? DateTime.UtcNow);
        public string State => ReturnedOn != null
            ? DaysOverdue > 0 ? $"Returned {DaysOverdue} day(s) late" : "Returned"
            : DaysOverdue > 0 ? $"{DaysOverdue} day(s) overdue" : RenewalCount > 0 ? $"Renewed {RenewalCount} time(s)" : "On loan";
        public int RenewalCount { get; } = issue.RenewalCount;
    }
}
