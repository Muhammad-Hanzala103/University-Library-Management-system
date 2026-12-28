using System;
using System.Collections.Generic;
using System.Linq;
using KicsitLibrary.Core.Interfaces;

namespace KicsitLibrary.Desktop.Services
{
    public class NavigationService : INavigationService
    {
        private HashSet<string> _allowedViews = [];

        public string CurrentViewName { get; private set; } = string.Empty;

        public event Action<string, object?>? NavigationChanged;
        public event Action<string>? NavigationDenied;

        public void SetAllowedViews(IEnumerable<string> viewNames)
        {
            _allowedViews = viewNames.ToHashSet(StringComparer.Ordinal);
            CurrentViewName = string.Empty;
        }

        public bool CanNavigateTo(string viewName) => _allowedViews.Contains(viewName);

        public bool NavigateTo(string viewName, object? parameter = null)
        {
            if (!CanNavigateTo(viewName))
            {
                NavigationDenied?.Invoke(viewName);
                return false;
            }

            if (CurrentViewName != viewName || parameter != null)
            {
                CurrentViewName = viewName;
                NavigationChanged?.Invoke(viewName, parameter);
            }

            return true;
        }
    }
}
