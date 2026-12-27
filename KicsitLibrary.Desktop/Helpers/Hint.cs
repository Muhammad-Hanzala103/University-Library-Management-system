using System.Windows;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Placeholder text shown inside an empty input.</summary>
    public static class Hint
    {
        public static readonly DependencyProperty TextProperty =
            DependencyProperty.RegisterAttached(
                "Text",
                typeof(string),
                typeof(Hint),
                new FrameworkPropertyMetadata(string.Empty));

        public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);
        public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);
    }
}
