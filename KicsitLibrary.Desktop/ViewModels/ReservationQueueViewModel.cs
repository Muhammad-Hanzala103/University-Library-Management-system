using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>The members waiting for one title, in the order they are served.</summary>
    public partial class ReservationQueueViewModel(string bookTitle, IReadOnlyList<ReservationQueueItem> queue) : IDialogViewModel
    {
        public event Action<bool>? CloseRequested;

        public string BookTitle { get; } = bookTitle;
        public IReadOnlyList<ReservationQueueItem> Queue { get; } = queue;
        public string Summary => Queue.Count == 0 ? "Nobody is waiting for this title." : $"{Queue.Count} member(s) in the queue";

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(true);
    }
}
