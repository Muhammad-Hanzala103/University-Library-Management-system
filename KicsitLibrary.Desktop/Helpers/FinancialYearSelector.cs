using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using KicsitLibrary.Core.Helpers;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>The financial year chosen in the header or in Settings. It lasts until the application closes.</summary>
    public sealed class FinancialYearSelector : ObservableObject
    {
        public const string AllYears = "All years";

        public static FinancialYearSelector Current { get; } = new();

        public event Action<string>? YearChanged;

        public IReadOnlyList<string> Years { get; } = FinancialYearState.GetSelectableYears();
        public IReadOnlyList<string> FilterYears { get; } = [AllYears, .. FinancialYearState.GetSelectableYears()];

        public bool IsCurrent
        {
            get => FinancialYearState.IsCurrentYear;
            set => SetMode(value);
        }

        public bool IsCustom
        {
            get => !FinancialYearState.IsCurrentYear;
            set => SetMode(!value);
        }

        public string Year
        {
            get => FinancialYearState.SelectedYear;
            set
            {
                if (value != null && FinancialYearState.SelectedYear != value)
                {
                    FinancialYearState.SelectedYear = value;
                    Publish();
                }
            }
        }

        private void SetMode(bool isCurrent)
        {
            if (FinancialYearState.IsCurrentYear != isCurrent)
            {
                FinancialYearState.IsCurrentYear = isCurrent;
                Publish();
            }
        }

        private void Publish()
        {
            OnPropertyChanged(string.Empty);
            YearChanged?.Invoke(Year);
        }
    }
}
