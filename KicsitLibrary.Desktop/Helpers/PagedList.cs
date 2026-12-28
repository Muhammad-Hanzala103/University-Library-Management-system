using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Shows a long list one page at a time.</summary>
    public sealed partial class PagedList<T>(int pageSize = 50) : ObservableObject
    {
        private IReadOnlyList<T> _all = [];
        private int _page = 1;

        public ObservableCollection<T> Items { get; } = [];
        public int TotalCount => _all.Count;
        public bool IsEmpty => _all.Count == 0;
        public bool HasSeveralPages => PageCount > 1;
        private int PageCount => Math.Max(1, (_all.Count + pageSize - 1) / pageSize);

        public string Summary => _all.Count == 0
            ? "No records"
            : $"{(_page - 1) * pageSize + 1} to {Math.Min(_page * pageSize, _all.Count)} of {_all.Count}";

        public void Load(IEnumerable<T> items)
        {
            _all = items.ToList();
            _page = 1;
            Show();
        }

        private bool CanGoBack() => _page > 1;
        private bool CanGoForward() => _page < PageCount;

        [RelayCommand(CanExecute = nameof(CanGoBack))]
        private void Previous()
        {
            _page--;
            Show();
        }

        [RelayCommand(CanExecute = nameof(CanGoForward))]
        private void Next()
        {
            _page++;
            Show();
        }

        private void Show()
        {
            Items.Clear();
            foreach (var item in _all.Skip((_page - 1) * pageSize).Take(pageSize))
            {
                Items.Add(item);
            }

            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HasSeveralPages));
            OnPropertyChanged(nameof(Summary));
            PreviousCommand.NotifyCanExecuteChanged();
            NextCommand.NotifyCanExecuteChanged();
        }
    }
}
