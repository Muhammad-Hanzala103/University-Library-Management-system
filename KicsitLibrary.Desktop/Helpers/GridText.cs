using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Gives every text column the same readable cell: centred, trimmed with an ellipsis and with the full
    /// value as a tooltip when it does not fit.
    /// </summary>
    public static class GridText
    {
        private static readonly Style CellTextStyle = CreateStyle();

        public static readonly DependencyProperty EnableProperty =
            DependencyProperty.RegisterAttached(
                "Enable", typeof(bool), typeof(GridText), new PropertyMetadata(false, OnEnableChanged));

        public static bool GetEnable(DependencyObject element) => (bool)element.GetValue(EnableProperty);
        public static void SetEnable(DependencyObject element, bool value) => element.SetValue(EnableProperty, value);

        private static void OnEnableChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is not DataGrid grid || e.NewValue is not true)
            {
                return;
            }

            foreach (var column in grid.Columns)
            {
                Apply(column);
            }

            grid.Columns.CollectionChanged += OnColumnsChanged;
        }

        private static void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems == null)
            {
                return;
            }

            foreach (DataGridColumn column in e.NewItems)
            {
                Apply(column);
            }
        }

        private static void Apply(DataGridColumn column)
        {
            if (column is DataGridTextColumn text &&
                text.ReadLocalValue(DataGridBoundColumn.ElementStyleProperty) == DependencyProperty.UnsetValue)
            {
                text.ElementStyle = CellTextStyle;
            }
        }

        private static Style CreateStyle()
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(
                FrameworkElement.ToolTipProperty,
                new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self }));
            var empty = new Trigger { Property = TextBlock.TextProperty, Value = string.Empty };
            empty.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, null));
            style.Triggers.Add(empty);
            style.Seal();
            return style;
        }
    }
}
