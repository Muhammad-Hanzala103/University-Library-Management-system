using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed partial class NavigationItemViewModel(NavigationEntry entry) : ObservableObject
    {
        public NavigationEntry Entry { get; } = entry;
        public string Name => Entry.Name;
        public string Glyph => Entry.Glyph;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SelectionState))]
        private bool _isSelected;

        /// <summary>Read by the sidebar button style.</summary>
        public string SelectionState => IsSelected ? "Selected" : string.Empty;
    }

    public sealed partial class NavigationGroupViewModel(string title, IEnumerable<NavigationItemViewModel> items) : ObservableObject
    {
        public string Title { get; } = title;
        public IReadOnlyList<NavigationItemViewModel> Items { get; } = items.ToList();

        [ObservableProperty] private bool _isExpanded = true;

        [RelayCommand]
        private void Toggle() => IsExpanded = !IsExpanded;
    }

    public partial class MainViewModel : ObservableObject
    {
        private readonly INavigationService _navigationService;
        private readonly IAuthenticationService _authService;
        private readonly IHintService _hintService;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ICatalogDialogService _catalogDialogService;
        private readonly ISessionService _sessionService;
        private readonly IPasswordHasher _passwordHasher;
        private IServiceScope? _currentScope;

        /// <summary>Raised after sign out. The application then closes this session's window.</summary>
        public event Action? SignedOut;

        public ObservableCollection<NavigationGroupViewModel> NavigationGroups { get; } = [];
        public UiPreferences Preferences => UiPreferences.Current;
        public FinancialYearSelector FinancialYear => FinancialYearSelector.Current;

        [ObservableProperty] private object? _currentView;
        [ObservableProperty] private string _title = string.Empty;
        [ObservableProperty] private bool _isSidebarExpanded = true;
        [ObservableProperty] private string _currentUserName = string.Empty;
        [ObservableProperty] private string _currentUserRole = string.Empty;
        [ObservableProperty] private string _currentUserInitial = string.Empty;
        [ObservableProperty] private string _noticeMessage = string.Empty;

        public MainViewModel(
            INavigationService navigationService,
            IAuthenticationService authService,
            IHintService hintService,
            IServiceScopeFactory scopeFactory,
            ICatalogDialogService catalogDialogService,
            ISessionService sessionService,
            IPasswordHasher passwordHasher)
        {
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _hintService = hintService ?? throw new ArgumentNullException(nameof(hintService));
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _catalogDialogService = catalogDialogService ?? throw new ArgumentNullException(nameof(catalogDialogService));
            _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));

            _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));

            _navigationService.NavigationChanged += OnNavigationChanged;
            _navigationService.NavigationDenied += OnNavigationDenied;
            FinancialYear.YearChanged += OnFinancialYearChanged;
        }

        public bool ShowHelpfulHints
        {
            get => _hintService.ShowHelpfulHints;
            set
            {
                if (_hintService.ShowHelpfulHints != value)
                {
                    _hintService.ShowHelpfulHints = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>Builds the sidebar for the signed in user and opens the first page.</summary>
        public async Task StartSessionAsync()
        {
            var user = _authService.CurrentUser ?? throw new InvalidOperationException("Sign in is required.");
            CurrentUserName = user.FullName;
            CurrentUserRole = user.UserRoles.Select(item => item.Role?.Name).FirstOrDefault(name => name != null) ?? "No role assigned";
            CurrentUserInitial = string.IsNullOrWhiteSpace(user.FullName) ? "?" : user.FullName.Trim()[..1].ToUpperInvariant();
            NoticeMessage = string.Empty;
            IsSidebarExpanded = !UiPreferences.Current.IsSidebarCompact;
            OnPropertyChanged(nameof(ShowHelpfulHints));

            var isMember = user.UserRoles.All(item => RoleNames.IsMember(item.Role?.Name));
            var allowed = new List<NavigationEntry>();
            using (var scope = _scopeFactory.CreateScope())
            {
                var permissions = scope.ServiceProvider.GetRequiredService<IPermissionService>();
                foreach (var entry in NavigationCatalog.Entries)
                {
                    if ((entry.IsForMembersOnly && !isMember) || (entry.IsForStaffOnly && isMember))
                    {
                        continue;
                    }

                    if (entry.Permissions.Length == 0 || await permissions.HasAnyAsync(entry.Permissions))
                    {
                        allowed.Add(entry);
                    }
                }
            }

            NavigationGroups.Clear();
            foreach (var group in allowed.GroupBy(entry => entry.Group))
            {
                NavigationGroups.Add(new NavigationGroupViewModel(
                    group.Key,
                    group.Select(entry => new NavigationItemViewModel(entry))));
            }

            _navigationService.SetAllowedViews(
                allowed.Where(entry => entry.ViewModelType != null).Select(entry => entry.Name));
            _navigationService.NavigateTo(isMember ? ViewNames.MyAccount : ViewNames.Dashboard);
            if (DbSeeder.HasInitialPassword(user, _passwordHasher))
            {
                NoticeMessage = "This account still has its initial password. Select your name at the bottom left to change it.";
            }
        }

        private void EndSession()
        {
            CurrentView = null;
            _currentScope?.Dispose();
            _currentScope = null;
            NavigationGroups.Clear();
            _navigationService.SetAllowedViews([]);
        }

        private void OnNavigationDenied(string viewName) =>
            NoticeMessage = $"Your account does not have access to {viewName}.";

        private void OnNavigationChanged(string viewName, object? parameter)
        {
            var entry = NavigationCatalog.Entries.First(item => item.Name == viewName && item.ViewModelType != null);
            Title = viewName;
            NoticeMessage = string.Empty;
            foreach (var item in NavigationGroups.SelectMany(group => group.Items))
            {
                item.IsSelected = item.Entry == entry;
            }

            // Every page owns one scope, so its database context lives exactly as long as the page.
            var previousScope = _currentScope;
            _currentScope = _scopeFactory.CreateScope();
            var viewModel = _currentScope.ServiceProvider.GetRequiredService(entry.ViewModelType!);
            CurrentView = viewModel;
            previousScope?.Dispose();
            if (viewModel is INavigationTarget target)
            {
                _ = OpenAsync(target, viewName, parameter);
            }
        }

        private async Task OpenAsync(INavigationTarget target, string viewName, object? parameter)
        {
            try
            {
                await target.OnNavigatedToAsync(parameter ?? viewName);
            }
            catch (Exception ex)
            {
                // A page that was already left has nothing to report.
                if (ReferenceEquals(CurrentView, target))
                {
                    NoticeMessage = $"{viewName} could not be loaded completely. {ex.Message}";
                }
            }
        }

        [RelayCommand]
        private void ToggleSidebar() => IsSidebarExpanded = !IsSidebarExpanded;

        [RelayCommand]
        private void DismissNotice() => NoticeMessage = string.Empty;

        [RelayCommand]
        private async Task OpenAsync(NavigationItemViewModel item)
        {
            if (item.Entry.DialogKey == null)
            {
                _navigationService.NavigateTo(item.Name);
                return;
            }

            if (!await _catalogDialogService.ShowAsync(item.Entry.DialogKey))
            {
                return;
            }

            if (CurrentView is BookCatalogViewModel catalog)
            {
                await catalog.RefreshAsync();
            }
            else if (item.Entry.DialogKey == NavigationCatalog.AddMaterialDialog)
            {
                // Show the new title where its copies are added.
                _navigationService.NavigateTo(ViewNames.BookCatalog);
            }
        }

        [RelayCommand]
        private void OpenAccountSecurity() => _sessionService.ShowAccountSecurity();

        [RelayCommand]
        private async Task LogoutAsync()
        {
            await _authService.LogoutAsync();
            EndSession();
            SignedOut?.Invoke();
        }

        private void OnFinancialYearChanged(string financialYear)
        {
            if (CurrentView is IFinancialYearAware page)
            {
                _ = page.ApplyFinancialYearAsync(financialYear);
            }
        }
    }

    /// <summary>Implemented by pages whose data follows the selected financial year.</summary>
    public interface IFinancialYearAware
    {
        Task ApplyFinancialYearAsync(string financialYear);
    }
}
