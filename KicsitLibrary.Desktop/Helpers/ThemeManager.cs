using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Switches the whole application between the light and the dark theme. The choice belongs to the Windows user
    /// and is needed before the database opens, so it is kept in a small file. Without a choice Windows decides.
    /// </summary>
    public sealed partial class ThemeManager : ObservableObject
    {
        private const int DarkTitleBar = 20;
        private static readonly string ChoiceFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ProductBrand.Name,
            "theme.txt");

        public static ThemeManager Current { get; } = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Hint))]
        private bool _isDark;

        public string Hint => IsDark ? "Switch to light mode" : "Switch to dark mode";

        /// <summary>Applies the saved theme and keeps the title bar of every window in the same colour.</summary>
        public void Start()
        {
            EventManager.RegisterClassHandler(
                typeof(Window),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => ColourTitleBar((Window)sender)));
            Apply(ReadChoice() ?? IsWindowsDark());
        }

        [RelayCommand]
        private void Toggle()
        {
            Apply(!IsDark);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ChoiceFile)!);
                File.WriteAllText(ChoiceFile, IsDark ? "Dark" : "Light");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The theme still changes now. Only the next start will not remember it.
            }
        }

        public void Apply(bool isDark)
        {
            // The palette is the first dictionary of App.xaml. Every brush is a DynamicResource and follows it.
            Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = new Uri($"/KicsitLibrary.Desktop;component/Themes/{(isDark ? "Dark" : "Light")}.xaml", UriKind.Relative)
            };
            IsDark = isDark;
            foreach (Window window in Application.Current.Windows)
            {
                ColourTitleBar(window);
            }
        }

        private void ColourTitleBar(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            // Windows versions that do not know this attribute return an error code and keep the light title bar.
            var value = IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, DarkTitleBar, ref value, sizeof(int));
        }

        private static bool? ReadChoice()
        {
            try
            {
                return File.Exists(ChoiceFile) ? File.ReadAllText(ChoiceFile).Trim() == "Dark" : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static bool IsWindowsDark() =>
            Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1) is 0;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
