using System;
using System.Windows;
using System.Windows.Interop;
using KicsitLibrary.Desktop.ViewModels;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Closes a dialog when its ViewModel asks for it, which keeps window code out of code behind files.
    /// </summary>
    public static class DialogBehavior
    {
        public static readonly DependencyProperty CloseWithViewModelProperty =
            DependencyProperty.RegisterAttached(
                "CloseWithViewModel",
                typeof(bool),
                typeof(DialogBehavior),
                new PropertyMetadata(false, OnCloseWithViewModelChanged));

        public static bool GetCloseWithViewModel(DependencyObject element) => (bool)element.GetValue(CloseWithViewModelProperty);
        public static void SetCloseWithViewModel(DependencyObject element, bool value) => element.SetValue(CloseWithViewModelProperty, value);

        private static void OnCloseWithViewModelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is not Window window || e.NewValue is not true)
            {
                return;
            }

            void Close(bool result)
            {
                if (ComponentDispatcher.IsThreadModal && window.IsVisible)
                {
                    try
                    {
                        window.DialogResult = result;
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        // The window was opened with Show instead of ShowDialog.
                    }
                }

                window.Close();
            }

            window.DataContextChanged += (_, change) =>
            {
                if (change.OldValue is IDialogViewModel previous)
                {
                    previous.CloseRequested -= Close;
                }

                if (change.NewValue is IDialogViewModel current)
                {
                    current.CloseRequested += Close;
                }
            };
            window.Closed += (_, _) =>
            {
                if (window.DataContext is IDialogViewModel current)
                {
                    current.CloseRequested -= Close;
                }
            };
            if (window.DataContext is IDialogViewModel viewModel)
            {
                viewModel.CloseRequested += Close;
            }
        }
    }
}
