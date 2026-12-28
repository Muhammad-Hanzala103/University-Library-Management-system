using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace KicsitLibrary.Desktop
{
    public class NullToVisibilityConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool isInverse = parameter?.ToString() == "Inverse";
            bool isNull = value == null;
            bool check = isInverse ? !isNull : isNull;
            return check ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }

    public class BooleanToVisibilityConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool flag)
            {
                bool isInverse = parameter?.ToString() == "Inverse";
                bool check = isInverse ? !flag : flag;
                return check ? Visibility.Visible : Visibility.Collapsed;
            }
            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }

    public class StringVisibilityConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool hasText = !string.IsNullOrWhiteSpace(value?.ToString());
            bool isInverse = parameter?.ToString() == "Inverse";
            bool check = isInverse ? !hasText : hasText;
            return check ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }

    public class InvertedBooleanConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool flag)
            {
                return !flag;
            }
            return true;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool flag)
            {
                return !flag;
            }
            return false;
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }

    public class CountToVisibilityConverter : System.Windows.Markup.MarkupExtension, IValueConverter
    {
        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isInverse = parameter as string == "Inverse";
            int count = 0;
            
            if (value is int c)
            {
                count = c;
            }
            
            bool isVisible = count > 0;
            if (isInverse) isVisible = !isVisible;
            
            return isVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BarcodeConverter : MarkupExtension, IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value == null) return null;
            string text = value.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                return KicsitLibrary.Desktop.Helpers.BarcodeGenerator.GenerateCode39(text);
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }

    /// <summary>Shows a stored UTC time in the time zone of this computer. The parameter is the format.</summary>
    public class LocalTimeConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is DateTime time
                ? time.ToLocalTime().ToString(parameter as string ?? "dd-MMM-yyyy", CultureInfo.InvariantCulture)
                : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }

    /// <summary>Splits stored names such as UnderReview into words.</summary>
    public class WordsConverter : MarkupExtension, IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Helpers.Labels.Split(value?.ToString() ?? string.Empty);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }

    /// <summary>
    /// Finds the colour of a state. The text always says the state as well, so colour is never the only signal.
    /// Use the parameter "Soft" for the background.
    /// </summary>
    public class ToneConverter : MarkupExtension, IValueConverter
    {
        private static readonly string[] Danger =
            ["overdue", "late", "unpaid", "failed", "lost", "missing", "rejected", "deactivated", "criticalfailure", "danger", "mismatch", "problem"];

        private static readonly string[] Success =
            ["available", "paid", "sent", "completed", "cleared", "approved", "active", "closed", "passed", "returned", "readyforpickup", "ready", "success"];

        private static readonly string[] Warning =
            ["pending", "partial", "queued", "damaged", "reserved", "expired", "retrypending", "smtpnotconfigured", "underreview",
             "underrepair", "waived", "new", "inprogress", "pendingapproval", "pendingrestart", "notcleared", "rolledback",
             "completedwithwarnings", "warning", "notsent"];

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var text = (value?.ToString() ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            var tone = text.Contains("overdue") || text.Contains("late") || Danger.Contains(text)
                ? "Danger"
                : Success.Contains(text)
                    ? "Success"
                    : Warning.Contains(text) ? "Warning" : null;
            var key = parameter as string == "Soft"
                ? tone == null ? "SubtleBgBrush" : $"{tone}SoftBrush"
                : tone == null ? "TextDarkBrush" : $"{tone}Brush";
            return Application.Current.FindResource(key);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }

    /// <summary>Loads a picture without locking the file. A missing or damaged picture shows nothing.</summary>
    public class ImagePathConverter : MarkupExtension, IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not string path || string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            {
                return null;
            }

            try
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 264;
                image.UriSource = new Uri(System.IO.Path.GetFullPath(path));
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is NotSupportedException or System.IO.IOException or UriFormatException or ArgumentException)
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }
}
