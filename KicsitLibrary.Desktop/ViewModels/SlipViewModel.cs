using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Desktop.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One row of a slip. An empty label prints the value across the full width.</summary>
    public sealed record SlipLine(string Label, string Value, bool IsHeading = false)
    {
        public static SlipLine Heading(string text) => new(string.Empty, text, true);
    }

    public partial class SlipViewModel(string title, IReadOnlyList<SlipLine> lines) : ObservableObject, IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        public string Title { get; } = title;
        public IReadOnlyList<SlipLine> Lines { get; } = lines;
        public string LibraryName => UiPreferences.Current.LibraryName;
        public string OrganizationName => UiPreferences.Current.OrganizationName;
        public string PrintedAt { get; } = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt");

        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;

        [RelayCommand]
        private void Print()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            try
            {
                StatusMessage = SlipPrinter.Print(this) ? "The slip was sent to the printer." : string.Empty;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The slip could not be printed. {ex.Message}";
            }
        }

        [RelayCommand]
        private void Copy()
        {
            try
            {
                Clipboard.SetText(string.Join(
                    Environment.NewLine,
                    new[] { LibraryName, Title, PrintedAt }
                        .Concat(Lines.Select(line => line.Label.Length == 0 ? line.Value : $"{line.Label}: {line.Value}"))));
                ErrorMessage = string.Empty;
                StatusMessage = "The slip text was copied.";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                ErrorMessage = "The clipboard is busy. Try again.";
            }
        }

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(true);
    }
}
