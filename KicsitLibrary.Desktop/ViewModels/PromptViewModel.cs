using System;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>A confirmation with an optional required reason or a value to copy.</summary>
    public partial class PromptViewModel(string title, string message, string confirmText) : ObservableObject, IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        public string Title { get; } = title;
        public string Message { get; } = message;
        public string ConfirmText { get; } = confirmText;
        public bool IsDangerous { get; init; }
        public bool CanCancel { get; init; } = true;
        public string? InputLabel { get; init; }
        public string? CopyText { get; init; }
        public bool HasInput => InputLabel != null;
        public bool HasCopyText => CopyText != null;

        [ObservableProperty] private string _inputText = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;

        [RelayCommand]
        private void Confirm()
        {
            if (HasInput && string.IsNullOrWhiteSpace(InputText))
            {
                ErrorMessage = $"{InputLabel} is required.";
                return;
            }

            CloseRequested?.Invoke(true);
        }

        [RelayCommand]
        private void Cancel() => CloseRequested?.Invoke(false);

        [RelayCommand]
        private void Copy()
        {
            try
            {
                Clipboard.SetText(CopyText ?? string.Empty);
                ErrorMessage = string.Empty;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                ErrorMessage = "The clipboard is busy. Try again.";
            }
        }
    }

    /// <summary>A ViewModel that can close the window it is shown in.</summary>
    public interface IDialogViewModel
    {
        event Action<bool>? CloseRequested;
    }
}
