using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyEconomyTracker.Core;

namespace MyEconomyTracker.App;

internal static class Ui
{
    public static Brush Brush(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public static readonly Brush Green = Brush("#84D4AF"), Orange = Brush("#F1B878"), Red = Brush("#F28F98"), Muted = Brush("#9CAAC0");
    public static TextBlock Text(string text, double size = 14, Brush? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Brush("#F0F2F6"),
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap
    };
    public static Border Card(UIElement content, Thickness? padding = null) => new()
    {
        Background = Brush("#1B2330"), BorderBrush = Brush("#2B3749"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = padding ?? new Thickness(16), Child = content
    };
    public static Button Button(string text, RoutedEventHandler action, bool primary = false)
    {
        var button = new Button { Content = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) };
        if (primary) { button.Background = Green; button.Foreground = Brush("#11261F"); }
        button.Click += action;
        return button;
    }
    public static Brush StatusColor(BalanceStatus status) => status switch
    { BalanceStatus.Healthy => Green, BalanceStatus.Caution => Orange, BalanceStatus.Over => Red, _ => Muted };
    public static string StatusLabel(BalanceStatus status) => status switch
    { BalanceStatus.Healthy => "Looking good", BalanceStatus.Caution => "Getting close", BalanceStatus.Over => "Over budget", _ => "Set a budget" };
    public static FrameworkElement GoalImage(string? file, string imagesDirectory, double width = 90, double height = 90)
    {
        if (file != null)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(Path.Combine(imagesDirectory, file)); bitmap.DecodePixelWidth = 420; bitmap.EndInit(); bitmap.Freeze();
                return new Border { Width = width, Height = height, CornerRadius = new CornerRadius(8), ClipToBounds = true,
                    Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill } };
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or FormatException) { }
        }
        return new Border { Width = width, Height = height, Background = Brush("#2B3C3A"), CornerRadius = new CornerRadius(8),
            Child = new TextBlock { Text = "✦", FontSize = 34, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    }
    public static string GoalPeriod(Goal g) => g.Kind == GoalKind.OngoingSaving ? "ONGOING SAVINGS" :
        new DateTime(g.Year, g.Month, 1).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB")).ToUpperInvariant() +
        (g.Kind == GoalKind.MonthlyTracker ? " · TRACKER" : g.Kind == GoalKind.MonthlySaving ? " · SAVING" : " · " + (g.Category is { } c ? Categories.Name(c).ToUpperInvariant() : "ALL SPENDING"));
}
