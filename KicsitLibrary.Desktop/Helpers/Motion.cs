using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Short native WPF transitions. Every animation is removed when it ends, because a leftover opacity or
    /// transform would keep text in bitmap rendering and make it blurry. Nothing depends on an animation running.
    /// </summary>
    public static class Motion
    {
        private static readonly Duration Short = TimeSpan.FromMilliseconds(160);

        private static bool IsEnabled =>
            UiPreferences.Current.AnimationsEnabled && SystemParameters.ClientAreaAnimation;

        // ---- Window content fade ----
        public static readonly DependencyProperty FadeInWindowProperty =
            DependencyProperty.RegisterAttached(
                "FadeInWindow", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnFadeInWindowChanged));

        public static bool GetFadeInWindow(DependencyObject element) => (bool)element.GetValue(FadeInWindowProperty);
        public static void SetFadeInWindow(DependencyObject element, bool value) => element.SetValue(FadeInWindowProperty, value);

        private static void OnFadeInWindowChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is Window window && e.NewValue is true)
            {
                window.Loaded += (_, _) =>
                {
                    if (window.Content is FrameworkElement content)
                    {
                        FadeIn(content, 0);
                    }
                };
            }
        }

        // ---- Page and panel transitions ----
        public static readonly DependencyProperty AnimateContentProperty =
            DependencyProperty.RegisterAttached(
                "AnimateContent", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAnimateContentChanged));

        public static bool GetAnimateContent(DependencyObject element) => (bool)element.GetValue(AnimateContentProperty);
        public static void SetAnimateContent(DependencyObject element, bool value) => element.SetValue(AnimateContentProperty, value);

        private static void OnAnimateContentChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is ContentControl host && e.NewValue is true)
            {
                DependencyPropertyDescriptor
                    .FromProperty(ContentControl.ContentProperty, typeof(ContentControl))
                    .AddValueChanged(host, (_, _) => FadeIn(host, 10));
            }
        }

        /// <summary>Fades an element in again whenever the bound value changes, for example a selection.</summary>
        public static readonly DependencyProperty FadeOnChangeProperty =
            DependencyProperty.RegisterAttached(
                "FadeOnChange", typeof(object), typeof(Motion), new PropertyMetadata(null, OnFadeOnChangeChanged));

        public static object? GetFadeOnChange(DependencyObject element) => element.GetValue(FadeOnChangeProperty);
        public static void SetFadeOnChange(DependencyObject element, object? value) => element.SetValue(FadeOnChangeProperty, value);

        private static void OnFadeOnChangeChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is FrameworkElement target && e.NewValue != null)
            {
                FadeIn(target, 6);
            }
        }

        // ---- Sidebar width ----
        public static readonly DependencyProperty AnimatedWidthProperty =
            DependencyProperty.RegisterAttached(
                "AnimatedWidth", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnAnimatedWidthChanged));

        public static double GetAnimatedWidth(DependencyObject element) => (double)element.GetValue(AnimatedWidthProperty);
        public static void SetAnimatedWidth(DependencyObject element, double value) => element.SetValue(AnimatedWidthProperty, value);

        private static void OnAnimatedWidthChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            if (element is not FrameworkElement target)
            {
                return;
            }

            var width = (double)e.NewValue;
            var from = target.ActualWidth;
            target.Width = width;
            if (!IsEnabled || !target.IsLoaded || from <= 0)
            {
                return;
            }

            target.BeginAnimation(
                FrameworkElement.WidthProperty,
                new DoubleAnimation(from, width, Short) { EasingFunction = CreateEase(), FillBehavior = FillBehavior.Stop });
        }

        private static void FadeIn(FrameworkElement element, double offset)
        {
            if (!IsEnabled || !element.IsLoaded)
            {
                return;
            }

            element.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, Short) { FillBehavior = FillBehavior.Stop });
            if (offset <= 0)
            {
                return;
            }

            var transform = new TranslateTransform();
            var slide = new DoubleAnimation(offset, 0, Short)
            {
                EasingFunction = CreateEase(),
                FillBehavior = FillBehavior.Stop
            };
            slide.Completed += (_, _) =>
            {
                if (ReferenceEquals(element.RenderTransform, transform))
                {
                    element.RenderTransform = Transform.Identity;
                }
            };
            element.RenderTransform = transform;
            transform.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private static IEasingFunction CreateEase() => new CubicEase { EasingMode = EasingMode.EaseOut };
    }
}
