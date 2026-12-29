using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Gives a text the colour of a state. The text always says the state as well, so colour is never the only signal.
    /// The brush is a resource reference, so it follows a change of the theme.
    /// </summary>
    public static class Tone
    {
        private static readonly string[] Danger =
            ["overdue", "late", "unpaid", "failed", "lost", "missing", "rejected", "deactivated", "criticalfailure", "danger", "mismatch", "problem"];

        private static readonly string[] Success =
            ["available", "paid", "sent", "completed", "cleared", "approved", "active", "closed", "passed", "returned", "readyforpickup", "ready", "success"];

        private static readonly string[] Warning =
            ["pending", "partial", "queued", "damaged", "reserved", "expired", "retrypending", "smtpnotconfigured", "underreview",
             "underrepair", "waived", "new", "inprogress", "pendingapproval", "pendingrestart", "notcleared", "rolledback",
             "completedwithwarnings", "warning", "notsent"];

        public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
            "State",
            typeof(object),
            typeof(Tone),
            new PropertyMetadata(null, (element, args) =>
                (element as TextBlock)?.SetResourceReference(TextBlock.ForegroundProperty, GetBrushKey(args.NewValue))));

        public static object? GetState(DependencyObject element) => element.GetValue(StateProperty);
        public static void SetState(DependencyObject element, object? value) => element.SetValue(StateProperty, value);

        private static string GetBrushKey(object? state)
        {
            var text = (state?.ToString() ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
            return text.Contains("overdue") || text.Contains("late") || Danger.Contains(text)
                ? "DangerBrush"
                : Success.Contains(text)
                    ? "SuccessBrush"
                    : Warning.Contains(text) ? "WarningBrush" : "TextDarkBrush";
        }
    }
}
