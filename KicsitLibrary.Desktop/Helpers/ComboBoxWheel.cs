using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// A closed combo box normally changes its value when the wheel turns while it has the focus. Someone who only
    /// scrolls a form would change a saved value without noticing, so the page scrolls instead.
    /// </summary>
    public static class ComboBoxWheel
    {
        public static void Register() => EventManager.RegisterClassHandler(
            typeof(ComboBox),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnWheel));

        private static void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is not ComboBox { IsDropDownOpen: false } box || e.Handled)
            {
                return;
            }

            e.Handled = true;
            if (VisualTreeHelper.GetParent(box) is UIElement parent)
            {
                parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = box
                });
            }
        }
    }
}
