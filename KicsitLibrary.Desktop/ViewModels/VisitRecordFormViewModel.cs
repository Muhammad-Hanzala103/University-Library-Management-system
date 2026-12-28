using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class VisitRecordFormViewModel : ObservableObject, IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        private readonly IConsumerService _consumerService;
        private readonly IAuthenticationService _authService;
        private readonly VisitRecord? _editingRecord;

        [ObservableProperty]
        private string _windowTitle = "Add Visit Record";

        // Form Fields
        [ObservableProperty]
        private string _visitNumber = string.Empty;

        [ObservableProperty]
        private string _organizationName = string.Empty;

        [ObservableProperty]
        private string _visitType = "General Visitor";

        public System.Collections.Generic.IReadOnlyList<string> VisitTypes { get; } = CreateVisitTypes();

        [ObservableProperty]
        private string _entryTime = DateTime.Now.ToString("hh:mm tt", CultureInfo.InvariantCulture);

        [ObservableProperty]
        private string _exitTime = string.Empty;

        [ObservableProperty]
        private DateTime _visitDate = DateTime.Now;

        [ObservableProperty]
        private string _visitTeamMembers = string.Empty;

        [ObservableProperty]
        private string _department = "General";

        [ObservableProperty]
        private string _purpose = string.Empty;

        [ObservableProperty]
        private string _observations = string.Empty;

        [ObservableProperty]
        private string _findings = string.Empty;

        [ObservableProperty]
        private string _suggestions = string.Empty;

        [ObservableProperty]
        private string _requirements = string.Empty;

        [ObservableProperty]
        private string _actionTaken = string.Empty;

        [ObservableProperty]
        private DateTime? _nextFollowUpDate;

        [ObservableProperty]
        private string _contact = string.Empty;

        [ObservableProperty]
        private string _remarks = string.Empty;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        public VisitRecordFormViewModel(IConsumerService consumerService, IAuthenticationService authService, VisitRecord? editingRecord)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _editingRecord = editingRecord;

            if (_editingRecord != null)
            {
                WindowTitle = $"Edit Visit Record: {_editingRecord.VisitNumber}";
                VisitNumber = _editingRecord.VisitNumber;
                OrganizationName = _editingRecord.OrganizationName;
                VisitType = _editingRecord.VisitType;
                VisitDate = _editingRecord.VisitDate;
                EntryTime = _editingRecord.EntryTime?.ToString("hh:mm tt", CultureInfo.InvariantCulture) ?? string.Empty;
                ExitTime = _editingRecord.ExitTime?.ToString("hh:mm tt", CultureInfo.InvariantCulture) ?? string.Empty;
                VisitTeamMembers = _editingRecord.VisitTeamMembers;
                Department = _editingRecord.Department;
                Purpose = _editingRecord.Purpose;
                Observations = _editingRecord.Observations;
                Findings = _editingRecord.Findings;
                Suggestions = _editingRecord.Suggestions;
                Requirements = _editingRecord.Requirements;
                ActionTaken = _editingRecord.ActionTaken;
                NextFollowUpDate = _editingRecord.NextFollowUpDate;
                Contact = _editingRecord.Contact ?? string.Empty;
                Remarks = _editingRecord.Remarks ?? string.Empty;
            }
        }

        /// <summary>Inspections return about a year later, so the dashboard can announce the next one in time.</summary>
        partial void OnVisitTypeChanged(string value)
        {
            if (_editingRecord == null && NextFollowUpDate == null && value is "Inspector" or "Auditor" or "ExternalVisit")
            {
                NextFollowUpDate = VisitDate.Date.AddYears(1);
            }
        }

        [RelayCommand]
        private async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(VisitTeamMembers) && string.IsNullOrWhiteSpace(OrganizationName))
            {
                ErrorMessage = "Enter the visitor name or the organization.";
                return;
            }

            if (!TryReadTime(EntryTime, out var entry) || !TryReadTime(ExitTime, out var exit))
            {
                ErrorMessage = "Times must look like 09:30 or 14:05.";
                return;
            }

            if (entry.HasValue && exit < entry)
            {
                ErrorMessage = "The exit time cannot be before the entry time.";
                return;
            }
            if (string.IsNullOrWhiteSpace(Purpose))
            {
                ErrorMessage = "Purpose of visit is required.";
                return;
            }

            IsBusy = true;
            ErrorMessage = string.Empty;

            try
            {
                var record = _editingRecord ?? new VisitRecord();
                record.OrganizationName = OrganizationName.Trim();
                record.VisitType = VisitType.Trim();
                record.VisitDate = VisitDate.Date;
                record.EntryTime = entry;
                record.ExitTime = exit;
                record.VisitTeamMembers = VisitTeamMembers.Trim();
                record.Department = Department.Trim();
                record.Purpose = Purpose.Trim();
                record.Observations = Observations.Trim();
                record.Findings = Findings.Trim();
                record.Suggestions = Suggestions.Trim();
                record.Requirements = Requirements.Trim();
                record.ActionTaken = ActionTaken.Trim();
                record.NextFollowUpDate = NextFollowUpDate;
                record.Contact = string.IsNullOrWhiteSpace(Contact) ? null : Contact.Trim();
                record.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

                if (_editingRecord == null)
                {
                    record.CreatedByUserId = _authService.RequireUserId();
                    await _consumerService.AddVisitRecordAsync(record);
                }
                else
                {
                    record.UpdatedByUserId = _authService.RequireUserId();
                    await _consumerService.UpdateVisitRecordAsync(record);
                }

                CloseRequested?.Invoke(true);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The visit was not saved. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Empty text means that the time is not known yet.</summary>
        private bool TryReadTime(string text, out DateTime? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (!TimeOnly.TryParse(text.Trim(), CultureInfo.InvariantCulture, out var time) &&
                !TimeOnly.TryParse(text.Trim(), out time))
            {
                return false;
            }

            value = VisitDate.Date.Add(time.ToTimeSpan());
            return true;
        }

        private static System.Collections.Generic.IReadOnlyList<string> CreateVisitTypes() =>
            ["General Visitor", "Auditor", "Inspector", "Guest", "Vendor", "ExternalVisit", "Other"];

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
