using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using KicsitLibrary.Services.Preferences;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Interface preferences loaded from Settings and applied immediately.</summary>
    public sealed partial class UiPreferences : ObservableObject
    {
        public static UiPreferences Current { get; } = new();

        [ObservableProperty] private bool _animationsEnabled = true;
        [ObservableProperty] private bool _isSidebarCompact;
        [ObservableProperty] private string _applicationName = KicsitLibrary.Core.ProductBrand.Name;
        [ObservableProperty] private string _organizationName = KicsitLibrary.Core.ProductBrand.InstitutionName;
        [ObservableProperty] private string _libraryName = "Central Library";

        public void Apply(IReadOnlyDictionary<string, string> settings)
        {
            AnimationsEnabled = ReadBool(settings, "UiAnimationsEnabled", true);
            IsSidebarCompact = ReadBool(settings, "UiSidebarCompact", false);
            HintService.Current.ShowHelpfulHints = ReadBool(settings, "ShowHelpfulHints", true);
            ApplicationName = ReadText(settings, "ApplicationDisplayName", ApplicationName);
            OrganizationName = ReadText(settings, "InstituteName", OrganizationName);
            LibraryName = ReadText(settings, "LibraryName", LibraryName);
        }

        private static bool ReadBool(IReadOnlyDictionary<string, string> settings, string key, bool fallback) =>
            settings.TryGetValue(key, out var text) && bool.TryParse(text, out var value) ? value : fallback;

        private static string ReadText(IReadOnlyDictionary<string, string> settings, string key, string fallback) =>
            settings.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text) ? text : fallback;
    }
}
