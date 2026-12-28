using System;
using System.Linq;
using System.Windows;

namespace KicsitLibrary.Desktop.Services
{
    /// <summary>Shows a dialog above the window that is currently in use, so it can never open behind it.</summary>
    public static class DialogHost
    {
        public static bool ShowDialog(Window window)
        {
            ArgumentNullException.ThrowIfNull(window);
            var windows = Application.Current.Windows.OfType<Window>().Where(item => item != window && item.IsVisible).ToList();
            window.Owner = windows.FirstOrDefault(item => item.IsActive) ??
                           windows.FirstOrDefault(item => item == Application.Current.MainWindow) ??
                           windows.LastOrDefault();
            window.WindowStartupLocation = window.Owner == null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = window.Owner == null;

            // A small or scaled screen must still show the buttons at the edge of a wide dialog.
            var screen = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(window.MinWidth, screen.Width);
            window.MinHeight = Math.Min(window.MinHeight, screen.Height);
            window.MaxWidth = screen.Width;
            window.MaxHeight = screen.Height;
            return window.ShowDialog() == true;
        }
    }
}
