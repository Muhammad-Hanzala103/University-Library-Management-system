using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class AuditRecordFormViewModel(IAuditRecordService service) : PageViewModel, IDialogViewModel
    {
        private int? _auditRecordId;

        public event Action<bool>? CloseRequested;

        public IReadOnlyList<string> AuditTypes => AuditRecordsViewModel.AuditTypes;
        public IReadOnlyList<AuditStatus> StatusValues { get; } = Enum.GetValues<AuditStatus>();
        public IReadOnlyList<string> FinancialYears { get; private set; } = FinancialYearState.GetSelectableYears();

        [ObservableProperty] private string _windowTitle = "Add Audit Record";
        [ObservableProperty] private AuditRecordDetails _record = new()
        {
            AuditType = AuditRecordsViewModel.AuditTypes[0],
            FinancialYear = FinancialYearState.SelectedYear
        };

        /// <summary>Returns an error message when the record cannot be opened.</summary>
        public async Task<string?> LoadAsync(int? auditRecordId)
        {
            _auditRecordId = auditRecordId;
            await RunAsync(async () =>
            {
                if (auditRecordId.HasValue)
                {
                    Record = await service.GetAuditRecordDetailsAsync(auditRecordId.Value);
                    WindowTitle = $"Edit Audit Record {Record.AuditNumber}";
                    if (Record.FinancialYear.Length > 0 && !FinancialYears.Contains(Record.FinancialYear))
                    {
                        FinancialYears = [Record.FinancialYear, .. FinancialYears];
                    }
                }
                else
                {
                    Record.AuditNumber = await service.GetNextAuditNumberAsync();
                }
            }, "The audit record could not be opened.");
            return ErrorMessage.Length == 0 ? null : ErrorMessage;
        }

        [RelayCommand]
        private Task SaveAsync() => RunAsync(async () =>
        {
            var result = _auditRecordId.HasValue
                ? await service.UpdateAuditRecordAsync(_auditRecordId.Value, Record)
                : await service.CreateAuditRecordAsync(Record);
            Report(result.Succeeded, result.Message, result.ErrorMessage);
            if (result.Succeeded)
            {
                CloseRequested?.Invoke(true);
            }
        }, "The audit record was not saved.");

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
