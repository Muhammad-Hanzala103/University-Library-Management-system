using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Reports.Models;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed record ImportChoice(ImportKind Kind, string Name, string Records);

    /// <summary>Adds many books or members from an Excel or CSV file: choose, check, import.</summary>
    public partial class ImportViewModel : PageViewModel, INavigationTarget
    {
        private const string ShowAll = "All rows";
        private const string ShowProblems = "Problems";
        private const string ShowExisting = "Already there";
        private readonly IImportService _importService;
        private readonly IAuthenticationService _authService;
        private readonly IPermissionService _permissionService;
        private readonly IPageExportService _exportService;
        private readonly IUserPromptService _promptService;
        private ImportRequest? _checkedRequest;

        public PagedList<ImportRow> Rows { get; } = new();
        public IReadOnlyList<string> RowFilters { get; } = [ShowAll, ShowProblems, ShowExisting];

        [ObservableProperty] private IReadOnlyList<ImportChoice> _choices = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsBooks))]
        [NotifyPropertyChangedFor(nameof(ColumnHelp))]
        [NotifyCanExecuteChangedFor(nameof(SaveTemplateCommand))]
        private ImportChoice? _selectedChoice;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CheckFileCommand))]
        private string _filePath = string.Empty;

        [ObservableProperty] private bool _createMissingCategories;
        [ObservableProperty] private string _selectedRowFilter = ShowAll;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasResult))]
        [NotifyPropertyChangedFor(nameof(TotalCount))]
        [NotifyPropertyChangedFor(nameof(UnknownColumnMessage))]
        [NotifyCanExecuteChangedFor(nameof(SaveProblemsCommand))]
        private ImportResult? _result;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
        private bool _canImport;

        public bool IsBooks => SelectedChoice?.Kind == ImportKind.Books;
        public bool HasResult => Result != null;
        public int TotalCount => Result?.Rows.Count ?? 0;

        public string ColumnHelp => SelectedChoice == null
            ? string.Empty
            : $"Required columns: {string.Join(", ", _importService.GetColumns(SelectedChoice.Kind).Where(column => column.IsRequired).Select(column => column.Name))}. " +
              "The template has all columns and a guide.";

        public string UnknownColumnMessage => Result is { UnknownColumns.Count: > 0 } result
            ? $"These columns are not known and are ignored: {string.Join(", ", result.UnknownColumns)}."
            : string.Empty;

        public ImportViewModel(
            IImportService importService,
            IAuthenticationService authService,
            IPermissionService permissionService,
            IPageExportService exportService,
            IUserPromptService promptService)
        {
            _importService = importService ?? throw new ArgumentNullException(nameof(importService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public Task OnNavigatedToAsync(object? parameter) => RunAsync(async () =>
        {
            var choices = new List<ImportChoice>();
            if (await _permissionService.HasAnyAsync(Permissions.ManageBooks))
            {
                choices.Add(new ImportChoice(ImportKind.Books, "Books and other material", "copies"));
            }

            if (await _permissionService.HasAnyAsync(Permissions.ManageMembers))
            {
                choices.Add(new ImportChoice(ImportKind.Students, "Students", "students"));
                choices.Add(new ImportChoice(ImportKind.FacultyAndStaff, "Faculty and staff", "members"));
            }

            Choices = choices;
            SelectedChoice = choices.FirstOrDefault();
        }, "Your permissions could not be read.");

        // A result belongs to exactly one file and one set of options.
        partial void OnSelectedChoiceChanged(ImportChoice? value) => ForgetResult();
        partial void OnFilePathChanged(string value) => ForgetResult();
        partial void OnCreateMissingCategoriesChanged(bool value) => ForgetResult();
        partial void OnSelectedRowFilterChanged(string value) => ShowRows();

        private void ForgetResult()
        {
            _checkedRequest = null;
            CanImport = false;
            Result = null;
            ShowRows();
        }

        private void ShowRows() => Rows.Load((Result?.Rows ?? []).Where(row => SelectedRowFilter switch
        {
            ShowProblems => row.State == ImportRowState.Problem,
            ShowExisting => row.State == ImportRowState.AlreadyExists,
            _ => true
        }));

        // ==========================================
        // FILES
        // ==========================================
        private bool HasChoice() => SelectedChoice != null;

        [RelayCommand(CanExecute = nameof(HasChoice))]
        private Task SaveTemplateAsync()
        {
            var choice = SelectedChoice!;
            var dialog = new SaveFileDialog
            {
                Title = "Save the import template",
                Filter = "Excel workbook (*.xlsx)|*.xlsx",
                FileName = $"Import {choice.Name}.xlsx"
            };
            return dialog.ShowDialog() != true
                ? Task.CompletedTask
                : RunAsync(async () =>
                {
                    await _importService.CreateTemplateAsync(choice.Kind, dialog.FileName);
                    StatusMessage = $"The template was saved as {dialog.FileName}. Fill the first sheet and choose the file here.";
                }, "The template was not saved.");
        }

        [RelayCommand]
        private void Browse()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose the file to import",
                Filter = "Excel or CSV (*.xlsx;*.csv)|*.xlsx;*.csv",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() == true)
            {
                FilePath = dialog.FileName;
            }
        }

        // ==========================================
        // CHECK AND IMPORT
        // ==========================================
        private bool HasFile() => !string.IsNullOrWhiteSpace(FilePath);

        [RelayCommand(CanExecute = nameof(HasFile))]
        private Task CheckFileAsync() => SelectedChoice == null
            ? Task.CompletedTask
            : RunAsync(async () =>
            {
                ForgetResult();
                var request = new ImportRequest
                {
                    Kind = SelectedChoice.Kind,
                    FilePath = FilePath.Trim().Trim('"'),
                    CreateMissingCategories = IsBooks && CreateMissingCategories
                };
                var result = await Task.Run(() => _importService.CheckAsync(request));
                if (result.Succeeded)
                {
                    _checkedRequest = request;
                    Show(result, result.ProblemCount > 0 ? ShowProblems : ShowAll);
                    CanImport = result.ReadyCount > 0;
                }

                Report(result.Succeeded, result.Message);
            }, "The file was not checked.");

        [RelayCommand(CanExecute = nameof(CanImport))]
        private async Task ImportAsync()
        {
            if (_checkedRequest is not { } request || Result is not { } check || SelectedChoice is not { } choice ||
                !_promptService.Confirm(
                    $"Import {choice.Name.ToLowerInvariant()}",
                    $"{check.ReadyCount:N0} row(s) will be saved. {check.ExistingCount:N0} are already there and {check.ProblemCount:N0} have a problem, and these are left out.",
                    "Import"))
            {
                return;
            }

            await RunAsync(async () =>
            {
                var userId = _authService.RequireUserId();
                var result = await Task.Run(() => _importService.ImportAsync(request, userId));
                if (result.Succeeded)
                {
                    // The same file must be checked again before it can be imported once more.
                    CanImport = false;
                    _checkedRequest = null;
                    Show(result, SelectedRowFilter);
                }

                Report(result.Succeeded, result.Message);
            }, "Nothing was imported.");
        }

        private void Show(ImportResult result, string filter)
        {
            Result = result;
            SelectedRowFilter = filter;
            ShowRows();
        }

        private bool HasProblems() => Result is { ProblemCount: > 0 };

        [RelayCommand(CanExecute = nameof(HasProblems))]
        private Task SaveProblemsAsync() => RunAsync(async () =>
        {
            var rows = Result!.Rows.Where(row => row.State == ImportRowState.Problem)
                .Select(row => new ReportRow
                {
                    Values = new Dictionary<string, object?>
                    {
                        ["Row"] = row.RowNumber,
                        ["Number"] = row.Number,
                        ["Name"] = row.Name,
                        ["Problem"] = row.Message
                    }
                })
                .ToList();
            var export = await _exportService.ExportRowsAsync(
                "Import Problems",
                [
                    new ReportColumn { Key = "Row", Header = "Row" },
                    new ReportColumn { Key = "Number", Header = "Number" },
                    new ReportColumn { Key = "Name", Header = "Name or title" },
                    new ReportColumn { Key = "Problem", Header = "Problem" }
                ],
                rows,
                [$"File: {Path.GetFileName(FilePath)}"],
                ReportFormat.Excel);
            Report(export.Succeeded, $"The list was saved as {export.FilePath}", export.ErrorMessage ?? export.Message);
        }, "The list was not saved.");
    }
}
