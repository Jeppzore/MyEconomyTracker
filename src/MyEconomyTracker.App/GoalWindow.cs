using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MyEconomyTracker.Core;

namespace MyEconomyTracker.App;

public sealed class GoalWindow : Window
{
    private readonly TextBox _title = new() { MaxLength = 100 }, _target = new(), _reward = new() { MaxLength = 500, AcceptsReturn = true, Height = 68, TextWrapping = TextWrapping.Wrap }, _year = new();
    private readonly ComboBox _kind = new(), _month = new(), _category = new();
    private readonly StackPanel _period = new(), _categoryArea = new();
    private readonly TextBlock _imageLabel = Ui.Text("No image selected", 12, Ui.Muted);
    private readonly TextBlock _error = Ui.Text("", 12, Ui.Red);
    private readonly Guid _id;
    private readonly string? _existingImage;
    public Goal? Result { get; private set; }
    public string? SelectedImagePath { get; private set; }
    public bool RemoveImage { get; private set; }

    public GoalWindow(Goal? goal, int year, int month)
    {
        Title = goal == null ? "A new goal. A new reason." : "Fine-tune your goal";
        SetResourceReference(BackgroundProperty, "CanvasBrush"); SetResourceReference(ForegroundProperty, "TextBrush");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI"); FontSize = 14;
        Width = 530; Height = 770; MinHeight = 650; ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _id = goal?.Id ?? Guid.NewGuid(); _existingImage = goal?.ImageFile;
        var root = new DockPanel { Margin = new Thickness(26) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        footer.Children.Add(Ui.Button("Cancel", (_, _) => { DialogResult = false; }));
        footer.Children.Add(Ui.Button("Save goal  →", Save_Click, true)); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var body = new StackPanel();
        body.Children.Add(Ui.Text(goal == null ? "Make future you smile." : "Keep your eyes on the prize.", 24, bold: true));
        body.Children.Add(Ui.Text("A goal, a little progress, and a reward worth earning.", 12, Ui.Muted));
        Field(body, "GOAL NAME", _title); _title.Text = goal?.Title ?? "";
        _kind.ItemsSource = new[] { "Ongoing saving", "Monthly saving", "Monthly spending limit" };
        _kind.SelectedIndex = goal?.Kind switch { GoalKind.MonthlySaving => 1, GoalKind.MonthlySpending => 2, _ => 0 };
        Field(body, "GOAL TYPE", _kind);
        _year.Text = (goal?.Year ?? year).ToString();
        _month.ItemsSource = System.Globalization.CultureInfo.GetCultureInfo("en-GB").DateTimeFormat.MonthNames.Take(12).ToList(); _month.SelectedIndex = (goal?.Month ?? month) - 1;
        var date = new Grid(); date.ColumnDefinitions.Add(new ColumnDefinition()); date.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        _month.Margin = new Thickness(0, 0, 10, 0); date.Children.Add(_month); Grid.SetColumn(_year, 1); date.Children.Add(_year);
        Field(_period, "MONTH", date); body.Children.Add(_period);
        _category.ItemsSource = new[] { "All spending" }.Concat(Categories.All.Where(c => c != Category.Savings).Select(Categories.Name)).ToList();
        _category.SelectedIndex = goal?.Category is { } c ? (int)c + 1 : 0;
        Field(_categoryArea, "SPENDING TO TRACK", _category); body.Children.Add(_categoryArea);
        Field(body, "TARGET OR SPENDING LIMIT · SEK", _target); _target.Text = goal == null ? "" : Money.Edit(goal.Target);
        Field(body, "YOUR REWARD", _reward); _reward.Text = goal?.Reward ?? "";
        body.Children.Add(Ui.Text("The reward is yours to enjoy outside the app.", 11, Ui.Muted));
        var images = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 9) };
        images.Children.Add(Ui.Button("Choose image", ChooseImage));
        images.Children.Add(Ui.Button("Remove image", (_, _) => { SelectedImagePath = null; RemoveImage = true; _imageLabel.Text = "No image selected"; }));
        body.Children.Add(images); body.Children.Add(_imageLabel);
        if (_existingImage != null) _imageLabel.Text = "Your current goal image will be kept.";
        _error.Margin = new Thickness(0, 14, 0, 0); body.Children.Add(_error);
        _kind.SelectionChanged += (_, _) => UpdateKind(); UpdateKind();
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = root;
    }
    private static void Field(Panel parent, string label, FrameworkElement control)
    { var caption = Ui.Text(label, 10, Ui.Muted, true); caption.Margin = new Thickness(0, 17, 0, 7); parent.Children.Add(caption); parent.Children.Add(control); }
    private void UpdateKind()
    { _period.Visibility = _kind.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible; _categoryArea.Visibility = _kind.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed; }
    private void ChooseImage(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog { Filter = "Goal images|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 10 * 1024 * 1024) throw new InvalidDataException("Choose an image smaller than 10 MB.");
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 420; image.UriSource = new Uri(dialog.FileName); image.EndInit();
            SelectedImagePath = dialog.FileName; RemoveImage = false; _imageLabel.Text = Path.GetFileName(dialog.FileName); _error.Text = "";
        }
        catch (Exception ex) { _error.Text = "That image couldn't be opened. " + ex.Message; }
    }
    private void Save_Click(object sender, RoutedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(_title.Text)) { _error.Text = "Give your goal a name."; return; }
        if (!Money.TryParse(_target.Text, out var target) || target <= 0) { _error.Text = "Enter a target greater than zero, with up to two decimals."; return; }
        if (!int.TryParse(_year.Text, out var year) || year is < 1900 or > 9999) { _error.Text = "Enter a year between 1900 and 9999."; return; }
        Result = new Goal { Id = _id, Title = _title.Text.Trim(), Target = target, Reward = _reward.Text.Trim(),
            Kind = _kind.SelectedIndex switch { 1 => GoalKind.MonthlySaving, 2 => GoalKind.MonthlySpending, _ => GoalKind.OngoingSaving },
            Year = year, Month = _month.SelectedIndex + 1, Category = _kind.SelectedIndex == 2 && _category.SelectedIndex > 0 ? (Category)(_category.SelectedIndex - 1) : null,
            ImageFile = RemoveImage ? null : _existingImage };
        DialogResult = true;
    }
}
