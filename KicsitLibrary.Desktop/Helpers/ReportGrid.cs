using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Builds the columns of a DataGrid from a report, because every report has different columns.</summary>
    public static class ReportGrid
    {
        public static readonly DependencyProperty ResultProperty =
            DependencyProperty.RegisterAttached(
                "Result", typeof(ReportResult), typeof(ReportGrid), new PropertyMetadata(null, OnResultChanged));

        public static ReportResult? GetResult(DependencyObject element) => (ReportResult?)element.GetValue(ResultProperty);
        public static void SetResult(DependencyObject element, ReportResult? value) => element.SetValue(ResultProperty, value);

        private static void OnResultChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is not DataGrid grid)
            {
                return;
            }

            grid.ItemsSource = null;
            grid.Columns.Clear();
            if (e.NewValue is not ReportResult report)
            {
                return;
            }

            foreach (var column in report.Columns)
            {
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = column.Header,
                    Binding = new Binding($"[{column.Key}]")
                    {
                        Mode = BindingMode.OneWay,
                        Converter = ReportValueConverter.Instance,
                        ConverterParameter = column.Format
                    },
                    MaxWidth = 320
                });
            }

            grid.ItemsSource = report.Rows;
        }
    }

    internal sealed class ReportValueConverter : IValueConverter
    {
        public static ReportValueConverter Instance { get; } = new();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var format = parameter as string;
            return value switch
            {
                null => string.Empty,
                DateTime date => date.ToString(
                    format ?? (date.TimeOfDay == TimeSpan.Zero ? "dd-MMM-yyyy" : "dd-MMM-yyyy hh:mm tt")),
                decimal amount => amount.ToString(format ?? "N2"),
                bool flag => flag ? "Yes" : "No",
                string text => text,
                IFormattable number => number.ToString(format, culture),
                _ => value.ToString() ?? string.Empty
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
