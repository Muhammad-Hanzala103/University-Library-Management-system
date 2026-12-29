using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace KicsitLibrary.Desktop.Helpers
{
    public static class ClipboardHelper
    {
        public static readonly DependencyProperty ClickToCopyProperty =
            DependencyProperty.RegisterAttached(
                "ClickToCopy",
                typeof(bool),
                typeof(ClipboardHelper),
                new PropertyMetadata(false, OnClickToCopyChanged));

        public static bool GetClickToCopy(DependencyObject obj) => (bool)obj.GetValue(ClickToCopyProperty);
        public static void SetClickToCopy(DependencyObject obj, bool value) => obj.SetValue(ClickToCopyProperty, value);

        private static void OnClickToCopyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is UIElement element)
            {
                element.PreviewMouseLeftButtonUp -= OnClicked;
                if ((bool)e.NewValue)
                {
                    element.PreviewMouseLeftButtonUp += OnClicked;
                    if (d is FrameworkElement fe)
                    {
                        fe.Cursor = Cursors.Hand;
                        if (string.IsNullOrEmpty(fe.ToolTip as string))
                        {
                            fe.ToolTip = "Click to copy";
                        }
                    }
                }
            }
        }

        private static void OnClicked(object sender, MouseButtonEventArgs e)
        {
            string? textToCopy = null;
            if (sender is TextBlock tb)
            {
                textToCopy = tb.Text;
            }
            else if (sender is TextBox txt)
            {
                textToCopy = txt.Text;
            }
            else if (sender is Button btn && btn.Content is string btnStr)
            {
                textToCopy = btnStr;
            }
            else if (sender is ContentControl cc && cc.Content is string ccStr)
            {
                textToCopy = ccStr;
            }

            if (!string.IsNullOrWhiteSpace(textToCopy))
            {
                try
                {
                    Clipboard.SetText(textToCopy.Trim());
                    ShowConfirmation((UIElement)sender);
                }
                catch
                {
                    // Another program can hold the clipboard for a moment. The person can click again.
                }
            }
        }

        private static void ShowConfirmation(UIElement target)
        {
            var popup = new Popup
            {
                PlacementTarget = target,
                Placement = PlacementMode.Top,
                AllowsTransparency = true,
                StaysOpen = true,
                IsHitTestVisible = false,
                Child = new Border
                {
                    Background = (Brush)Application.Current.FindResource("TooltipBrush"),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock
                    {
                        Text = "Copied",
                        FontSize = 13,
                        Foreground = (Brush)Application.Current.FindResource("TextLightBrush")
                    }
                }
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                popup.IsOpen = false;
            };
            popup.IsOpen = true;
            timer.Start();
        }
    }
}
