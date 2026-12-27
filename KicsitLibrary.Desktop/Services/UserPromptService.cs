using System.Collections.Generic;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;

namespace KicsitLibrary.Desktop.Services
{
    public interface IUserPromptService
    {
        bool Confirm(string title, string message, string confirmText, bool isDangerous = false);

        /// <summary>Asks for required text. Returns null when the person cancels.</summary>
        string? AskForText(string title, string message, string label, string confirmText, bool isDangerous = false);

        void Inform(string title, string message);

        /// <summary>Shows text that must be written down, with a copy button.</summary>
        void ShowSecret(string title, string message, string secret);

        /// <summary>Shows a slip with print and copy actions.</summary>
        void ShowSlip(string title, IReadOnlyList<SlipLine> lines);
    }

    public sealed class UserPromptService : IUserPromptService
    {
        public bool Confirm(string title, string message, string confirmText, bool isDangerous = false) =>
            Show(new PromptViewModel(title, message, confirmText) { IsDangerous = isDangerous });

        public string? AskForText(string title, string message, string label, string confirmText, bool isDangerous = false)
        {
            var viewModel = new PromptViewModel(title, message, confirmText)
            {
                IsDangerous = isDangerous,
                InputLabel = label
            };
            return Show(viewModel) ? viewModel.InputText.Trim() : null;
        }

        public void Inform(string title, string message) =>
            Show(new PromptViewModel(title, message, "Close") { CanCancel = false });

        public void ShowSecret(string title, string message, string secret) =>
            Show(new PromptViewModel(title, message, "I have saved it") { CanCancel = false, CopyText = secret });

        public void ShowSlip(string title, IReadOnlyList<SlipLine> lines) =>
            DialogHost.ShowDialog(new SlipWindow { DataContext = new SlipViewModel(title, lines) });

        private static bool Show(PromptViewModel viewModel) =>
            DialogHost.ShowDialog(new PromptWindow { DataContext = viewModel });
    }
}
