using System.Windows;
using System.Windows.Controls;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Lets a ViewModel property follow a PasswordBox. The value is only kept in memory.
    /// </summary>
    public static class PasswordHelper
    {
        public static readonly DependencyProperty BoundPasswordProperty =
            DependencyProperty.RegisterAttached(
                "BoundPassword",
                typeof(string),
                typeof(PasswordHelper),
                new FrameworkPropertyMetadata(
                    string.Empty,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnBoundPasswordChanged));

        public static readonly DependencyProperty BindPasswordProperty =
            DependencyProperty.RegisterAttached(
                "BindPassword",
                typeof(bool),
                typeof(PasswordHelper),
                new PropertyMetadata(false, OnBindPasswordChanged));

        private static readonly DependencyPropertyKey IsEmptyPropertyKey =
            DependencyProperty.RegisterAttachedReadOnly(
                "IsEmpty",
                typeof(bool),
                typeof(PasswordHelper),
                new PropertyMetadata(true));

        public static readonly DependencyProperty IsEmptyProperty = IsEmptyPropertyKey.DependencyProperty;

        public static string GetBoundPassword(DependencyObject d) => (string)d.GetValue(BoundPasswordProperty);
        public static void SetBoundPassword(DependencyObject d, string value) => d.SetValue(BoundPasswordProperty, value);

        public static bool GetBindPassword(DependencyObject d) => (bool)d.GetValue(BindPasswordProperty);
        public static void SetBindPassword(DependencyObject d, bool value) => d.SetValue(BindPasswordProperty, value);

        public static bool GetIsEmpty(DependencyObject d) => (bool)d.GetValue(IsEmptyProperty);

        private static void OnBoundPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            // Only write back when the ViewModel changed the value. Writing during typing would move the caret.
            var value = e.NewValue as string ?? string.Empty;
            if (d is PasswordBox passwordBox && passwordBox.Password != value)
            {
                passwordBox.Password = value;
            }
        }

        private static void OnBindPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not PasswordBox passwordBox)
            {
                return;
            }

            passwordBox.PasswordChanged -= OnPasswordChanged;
            if (e.NewValue is true)
            {
                passwordBox.PasswordChanged += OnPasswordChanged;
            }
        }

        private static void OnPasswordChanged(object sender, RoutedEventArgs e)
        {
            var passwordBox = (PasswordBox)sender;
            passwordBox.SetValue(IsEmptyPropertyKey, passwordBox.SecurePassword.Length == 0);
            passwordBox.SetCurrentValue(BoundPasswordProperty, passwordBox.Password);
        }
    }
}
