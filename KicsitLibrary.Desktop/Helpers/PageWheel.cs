using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Lets the page scroll when the control under the mouse has no use for the wheel. A closed combo box would change
    /// its saved value without a notice, and a list that shows all its rows or stands at its end would stop the page.
    /// </summary>
    public static class PageWheel
    {
        public static void Register()
        {
            var handler = new MouseWheelEventHandler(OnWheel);
            EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, handler);
            EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseWheelEvent, handler);
            EventManager.RegisterClassHandler(typeof(ListBox), UIElement.PreviewMouseWheelEvent, handler);
        }

        private static void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled || sender is ComboBox { IsDropDownOpen: true } || sender is Selector and not ComboBox && CanScroll((Selector)sender, e.Delta))
            {
                return;
            }

            e.Handled = true;
            if (VisualTreeHelper.GetParent((DependencyObject)sender) is UIElement parent)
            {
                parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = sender
                });
            }
        }

        private static bool CanScroll(DependencyObject list, int delta) =>
            FindScrollViewer(list) is { } viewer &&
            (delta > 0 ? viewer.VerticalOffset > 0 : viewer.VerticalOffset < viewer.ScrollableHeight);

        private static ScrollViewer? FindScrollViewer(DependencyObject parent)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if ((child as ScrollViewer ?? FindScrollViewer(child)) is { } viewer)
                {
                    return viewer;
                }
            }

            return null;
        }
    }
}
