using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Reports.Contracts;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.ViewModels;

public partial class ReportsDashboardViewModel : PageViewModel, INavigationTarget, IFinancialYearAware
{
    private static readonly string[] CategoryOrder =
    [
        "Catalog Reports",
        "Circulation Reports",
        "Financial Reports",
        "Consumer Reports",
        "Compliance Reports",
        "Inventory Reports",
        "Notification Reports"
    ];

    private readonly IReportService _reportService;
    private readonly IReportExportService _reportExportService;
    private readonly IAuthenticationService _authenticationService;
    private ReportFilterInputViewModel? _yearDates;
    private bool _isReady;

    /// <summary>Every report, grouped by category and narrowed by the search text.</summary>
    public ICollectionView Reports { get; }
    public ObservableCollection<ReportFilterInputViewModel> FilterInputs { get; } = [];
    public FinancialYearSelector FinancialYear => FinancialYearSelector.Current;

    [ObservableProperty] private string _reportSearchText = string.Empty;
    [ObservableProperty] private ReportDefinition? _selectedReport;
    [ObservableProperty] private bool _hasFinancialYear;
    [ObservableProperty] private bool _useFinancialYear = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(Metrics))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private ReportResult? _result;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenExportCommand))]
    private string _exportedFile = string.Empty;

    public bool HasRows => Result?.Rows.Count > 0;
    public bool IsEmpty => Result?.Rows.Count == 0;
    public IEnumerable<KeyValuePair<string, string>> Metrics => Result?.SummaryItems ?? Enumerable.Empty<KeyValuePair<string, string>>();

    public ReportsDashboardViewModel(
        IReportService reportService,
        IReportExportService reportExportService,
        IAuthenticationService authenticationService)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _reportExportService = reportExportService ?? throw new ArgumentNullException(nameof(reportExportService));
        _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
        var reports = _reportService.GetDefinitions()
            .OrderBy(report => Array.IndexOf(CategoryOrder, report.Category) is >= 0 and var index ? index : int.MaxValue)
            .ThenBy(report => report.Title)
            .ToList();
        Reports = new ListCollectionView(reports)
        {
            Filter = item => MatchesSearch((ReportDefinition)item)
        };
        Reports.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ReportDefinition.Category)));
        SelectedReport = reports.FirstOrDefault();
    }

    public Task OnNavigatedToAsync(object? parameter)
    {
        _isReady = true;
        return RefreshAsync();
    }

    public Task ApplyFinancialYearAsync(string financialYear)
    {
        ApplyYear();
        return HasFinancialYear && UseFinancialYear ? RefreshAsync() : Task.CompletedTask;
    }

    private bool MatchesSearch(ReportDefinition report)
    {
        var term = ReportSearchText.Trim();
        return term.Length == 0 ||
               report.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               report.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               report.Category.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnReportSearchTextChanged(string value) => Reports.Refresh();

    partial void OnSelectedReportChanged(ReportDefinition? value)
    {
        if (value == null)
        {
            // The search hid the selected report. The preview stays until another one is chosen.
            return;
        }

        BuildFilterInputs(value);
        Result = null;
        ExportedFile = string.Empty;
        if (_isReady)
        {
            _ = RefreshAsync();
        }
    }

    partial void OnUseFinancialYearChanged(bool value)
    {
        ApplyYear();
        if (_isReady)
        {
            _ = RefreshAsync();
        }
    }

    private void BuildFilterInputs(ReportDefinition report)
    {
        FilterInputs.Clear();
        foreach (var filter in report.Filters)
        {
            FilterInputs.Add(new ReportFilterInputViewModel(filter));
        }

        _yearDates = FilterInputs.FirstOrDefault(input => input.IsDateRange);
        HasFinancialYear = _yearDates != null || FilterInputs.Any(input => input.IsFinancialYear);
        ApplyYear();
    }

    /// <summary>Puts the selected financial year into the filters, so the dates that apply stay visible.</summary>
    private void ApplyYear()
    {
        if (!HasFinancialYear)
        {
            return;
        }

        var year = FinancialYear.Year;
        if (FilterInputs.FirstOrDefault(input => input.IsFinancialYear) is { } yearInput)
        {
            yearInput.TextValue = UseFinancialYear ? year : string.Empty;
        }
        else if (_yearDates != null)
        {
            FinancialYearState.TryGetRange(year, out var start, out var end);
            _yearDates.FromDate = UseFinancialYear ? start : null;
            _yearDates.ToDate = UseFinancialYear ? end : null;
        }
    }

    [RelayCommand]
    public Task RefreshAsync() => RunAsync(async () =>
    {
        if (SelectedReport is not { } report)
        {
            ErrorMessage = "Select a report first.";
            return;
        }

        var filters = new List<ReportFilter>();
        foreach (var input in FilterInputs)
        {
            if (!input.TryCreateFilter(out var filter, out var problem))
            {
                ErrorMessage = problem;
                return;
            }

            filters.Add(filter);
        }

        Result = null;
        ExportedFile = string.Empty;

        // A long report must not freeze the window.
        var userName = _authenticationService.CurrentUser?.FullName ?? string.Empty;
        Result = await Task.Run(() => _reportService.GenerateAsync(report.Key, filters, userName));
    }, "The report could not be created.");

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        foreach (var input in FilterInputs)
        {
            input.Clear();
        }

        if (UseFinancialYear && HasFinancialYear)
        {
            UseFinancialYear = false;
            return Task.CompletedTask;
        }

        return RefreshAsync();
    }

    private bool HasResult() => Result != null;

    [RelayCommand(CanExecute = nameof(HasResult))]
    private Task ExportAsync(string format) => RunAsync(async () =>
    {
        var result = await _reportExportService.ExportAsync(
            Result!,
            new ReportExportRequest { Format = Enum.Parse<ReportFormat>(format) },
            _authenticationService.CurrentUser?.Id);
        ExportedFile = result.Succeeded ? result.FilePath ?? string.Empty : string.Empty;
        Report(result.Succeeded, $"Saved as {result.FilePath}", result.ErrorMessage ?? result.Message);
    }, "The report was not exported.");

    private bool HasExport() => ExportedFile.Length > 0;

    [RelayCommand(CanExecute = nameof(HasExport))]
    private void OpenExport()
    {
        try
        {
            if (!File.Exists(ExportedFile))
            {
                throw new FileNotFoundException("The exported file was moved or deleted.");
            }

            Process.Start(new ProcessStartInfo(ExportedFile) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Report(false, $"The file could not be opened. {ex.Message}");
        }
    }
}

public partial class ReportFilterInputViewModel : ObservableObject
{
    public ReportFilterInputViewModel(ReportFilter definition)
    {
        Definition = definition;
        Options = [MemberOptions.Any, .. definition.Options];
    }

    public ReportFilter Definition { get; }
    public string Label => Definition.Label;
    public IReadOnlyList<string> Options { get; }
    public bool IsFinancialYear => Definition.Key == "FinancialYear";
    public bool IsText => !IsFinancialYear && Definition.Type == ReportFilterType.Text;
    public bool IsDateRange => Definition.Type == ReportFilterType.DateRange;
    public bool IsEnum => Definition.Type == ReportFilterType.Enum;
    public bool IsNumberRange => Definition.Type == ReportFilterType.NumberRange;
    public bool IsBoolean => Definition.Type == ReportFilterType.Boolean;

    [ObservableProperty] private string _textValue = string.Empty;
    [ObservableProperty] private string _secondaryTextValue = string.Empty;
    [ObservableProperty] private string _selectedOption = MemberOptions.Any;
    [ObservableProperty] private DateTime? _fromDate;
    [ObservableProperty] private DateTime? _toDate;
    [ObservableProperty] private bool _booleanValue;

    public bool TryCreateFilter(out ReportFilter filter, out string error)
    {
        object? value = null;
        object? secondaryValue = null;

        switch (Definition.Type)
        {
            case ReportFilterType.Text:
                value = TextValue;
                break;
            case ReportFilterType.Enum:
                value = MemberOptions.Selected(SelectedOption);
                break;
            case ReportFilterType.Boolean:
                value = BooleanValue;
                break;
            case ReportFilterType.DateRange:
                if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
                {
                    filter = new ReportFilter();
                    error = $"{Label}: the start date cannot be after the end date.";
                    return false;
                }
                value = FromDate;
                secondaryValue = ToDate;
                break;
            case ReportFilterType.NumberRange:
                if (!TryParseOptionalDecimal(TextValue, out var minimum) ||
                    !TryParseOptionalDecimal(SecondaryTextValue, out var maximum))
                {
                    filter = new ReportFilter();
                    error = $"{Label}: enter valid numeric values.";
                    return false;
                }
                if (minimum.HasValue && maximum.HasValue && minimum > maximum)
                {
                    filter = new ReportFilter();
                    error = $"{Label}: the minimum cannot exceed the maximum.";
                    return false;
                }
                value = minimum;
                secondaryValue = maximum;
                break;
        }

        filter = new ReportFilter
        {
            Key = Definition.Key,
            Label = Definition.Label,
            Type = Definition.Type,
            Value = value,
            SecondaryValue = secondaryValue,
            Options = Definition.Options
        };
        error = string.Empty;
        return true;
    }

    public void Clear()
    {
        TextValue = string.Empty;
        SecondaryTextValue = string.Empty;
        SelectedOption = MemberOptions.Any;
        FromDate = null;
        ToDate = null;
        BooleanValue = false;
    }

    private static bool TryParseOptionalDecimal(string text, out decimal? value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = null;
            return true;
        }

        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }
}
