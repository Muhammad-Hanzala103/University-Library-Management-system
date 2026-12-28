using System;
using System.Collections.Generic;

namespace KicsitLibrary.Core.Interfaces
{
    public interface INavigationService
    {
        string CurrentViewName { get; }

        /// <summary>Raised with the view name and an optional parameter for that view.</summary>
        event Action<string, object?>? NavigationChanged;

        /// <summary>Raised with the view name when the signed in user may not open it.</summary>
        event Action<string>? NavigationDenied;

        bool CanNavigateTo(string viewName);

        /// <summary>Opens a view. Returns false when the signed in user may not open it.</summary>
        bool NavigateTo(string viewName, object? parameter = null);

        /// <summary>Starts a session with the views the user may open.</summary>
        void SetAllowedViews(IEnumerable<string> viewNames);
    }
}
