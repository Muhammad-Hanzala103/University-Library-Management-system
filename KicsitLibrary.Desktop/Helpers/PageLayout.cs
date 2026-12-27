using System;
using System.Windows;
using System.Windows.Controls;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Lets a page fill the window, and scroll once the window is smaller than the page needs. Without it a
    /// grid inside a ScrollViewer would grow with its rows and lose its own scrolling.
    /// </summary>
    public static class PageLayout
    {
        public static readonly DependencyProperty MinContentHeightProperty =
            DependencyProperty.RegisterAttached(
                "MinContentHeight", typeof(double), typeof(PageLayout), new PropertyMetadata(0d, OnMinContentHeightChanged));

        public static double GetMinContentHeight(DependencyObject element) => (double)element.GetValue(MinContentHeightProperty);
        public static void SetMinContentHeight(DependencyObject element, double value) => element.SetValue(MinContentHeightProperty, value);

        private static void OnMinContentHeightChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is ScrollViewer viewer)
            {
                viewer.SizeChanged -= OnSizeChanged;
                viewer.SizeChanged += OnSizeChanged;
            }
        }

        private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var viewer = (ScrollViewer)sender;
            if (viewer.Content is FrameworkElement content)
            {
                content.Height = Math.Max(
                    0,
                    Math.Max(viewer.ActualHeight, GetMinContentHeight(viewer)) - content.Margin.Top - content.Margin.Bottom);
            }
        }
    }
}
