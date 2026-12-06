using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyEconomyTracker.App;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

internal static class Program
{
    private static int _checks;
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--portable-smoke") { PortableSmoke(args[1]); return; }
        var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".artifacts/desktop-checks");
        Directory.CreateDirectory(root);
        var data = Path.Combine(root, "run-" + Guid.NewGuid().ToString("N"), "Data");
        var app = new MyEconomyTracker.App.App(); app.InitializeComponent();
        var store = new TrackerStore(data);
        var window = new MainWindow(store) { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = 0 };
        try
        {
            window.Show(); Pump();
            Check(window.Background is SolidColorBrush canvas && canvas.Color == (Color)ColorConverter.ConvertFromString("#10151D"), "Main window keeps the dark canvas background");
            var content = (ContentControl)window.FindName("PageContent");
            var grids = Descendants<DataGrid>(content).ToList();
            Check(grids.Count == 7 && grids.All(g => g.Items.Count == 20), "Budget renders seven 20-row grids");
            var inputs = Descendants<TextBox>(content).Where(t => t.Tag is long).ToList();
            Check(inputs.Count == 10, "Three income and seven budget inputs rendered");
            var income = inputs[0]; income.Text = "20000";
            income.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, income, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); Pump();
            Check(store.State.Months.Single().Income == 2_000_000, "Income field commits on leaving the field");
            var food = (EntryEditor)grids[1].Items[0]; food.Description = "Groceries"; food.Amount = "500";
            var savings = (EntryEditor)grids[6].Items[0]; savings.Description = "Holiday fund"; savings.Amount = "1500"; Pump();
            Check(store.State.Months.Single().Available == 1_800_000 && Descendants<TextBlock>(content).Any(t => t.Text == Money.Format(1_800_000)), "Grid edits update persisted and displayed spendable money");
            food.Amount = "oops";
            Check(food.HasError && store.State.Months.Single().Spent == 50000, "Invalid grid amount is visible as an error without corrupting data");
            food.Amount = "500"; Check(!food.HasError, "Correcting an invalid grid value clears its error");
            grids[1].CurrentCell = new DataGridCellInfo(grids[1].Items[1], grids[1].Columns[1]);
            Check(grids[1].BeginEdit(), "Spreadsheet amount cell enters edit mode"); Pump();
            var cellInput = Descendants<TextBox>(grids[1]).Single(); cellInput.Text = "12,34";
            cellInput.GetBindingExpression(TextBox.TextProperty)!.UpdateSource(); grids[1].CommitEdit(); Pump();
            Check(store.State.Months.Single().Spent == 51234, "Actual spreadsheet binding commits a decimal edit");
            ((EntryEditor)grids[1].Items[1]).Amount = "";
            var year = DateTime.Today.Year; var month = DateTime.Today.Month;
            store.Commit(s => s.Goals.Add(new Goal { Title = "Weekend away", Kind = GoalKind.OngoingSaving, Target = 200000, Reward = "A tiny adventure", Year = year, Month = month }));
            ((Button)window.FindName("GoalsNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Descendants<TextBlock>(content).Any(t => t.Text == "Weekend away"), "Goals page renders a created goal and reward");
            Render(window, Path.Combine(root, "goals.png"));
            ((Button)window.FindName("AchievementsNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Descendants<TextBlock>(content).Any(t => t.Text.Contains("trophy shelf")), "Achievements empty state renders");
            Render(window, Path.Combine(root, "achievements-empty.png"));
            var goal = store.State.Goals.Single();
            store.Commit(s => { var entry = s.GetMonth(year, month).Categories.Single(c => c.Category == Category.Savings).Entries[1]; entry.Amount = 200000; entry.GoalId = goal.Id; });
            ((Button)window.FindName("AchievementsNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Descendants<TextBlock>(content).Any(t => t.Text.StartsWith("Achieved ")), "Earned achievement renders its date");
            Render(window, Path.Combine(root, "achievement.png"));
            ((Button)window.FindName("BudgetNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Render(window, Path.Combine(root, "budget.png"));
            var horizontal = Descendants<ScrollViewer>(content).Single(s => s.Content is StackPanel p && p.Orientation == Orientation.Horizontal);
            horizontal.ScrollToRightEnd(); Pump(); Render(window, Path.Combine(root, "budget-savings.png"));
            var savingsGrid = Descendants<DataGrid>(content).Last();
            var savingsEditor = (EntryEditor)savingsGrid.Items[0]; savingsEditor.GoalId = goal.Id;
            Check(store.State.GetMonth(year, month).Categories.Single(c => c.Category == Category.Savings).Entries[0].GoalId == goal.Id, "Savings grid assignment persists the selected goal");
            horizontal.ScrollToLeftEnd(); Pump();
            window.Width = 1000; window.Height = 720; Pump(); Render(window, Path.Combine(root, "budget-small.png"));
            Check(window.ActualWidth >= 1000 && ((ContentControl)window.FindName("PageContent")).ActualHeight > 200, "Budget keeps a usable scroll area at minimum window size");
            var editor = new GoalWindow(null, year, month) { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = 0 };
            editor.Show(); Pump(); Render(editor, Path.Combine(root, "new-goal.png"));
            Check(editor.Background is SolidColorBrush editorCanvas && editorCanvas.Color == (Color)ColorConverter.ConvertFromString("#10151D"), "Goal editor keeps the dark canvas background");
            var kind = (ComboBox)typeof(GoalWindow).GetField("_kind", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            kind.SelectedIndex = 2; Pump(); Render(editor, Path.Combine(root, "spending-goal.png"));
            Check(Descendants<ComboBox>(editor).Count(c => c.IsVisible) >= 3, "Spending goal exposes month and category controls");
            editor.Close(); window.Close();
            var modal = new GoalWindow(null, year, month) { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = 0 };
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                ((TextBox)typeof(GoalWindow).GetField("_title", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modal)!).Text = "A tested goal";
                ((TextBox)typeof(GoalWindow).GetField("_target", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modal)!).Text = "2500,50";
                Descendants<Button>(modal).Single(b => b.Content is string text && text.StartsWith("Save goal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, DispatcherPriority.ApplicationIdle);
            Check(modal.ShowDialog() == true && modal.Result?.Target == 250050 && modal.Result.Title == "A tested goal", "Goal dialog produces a valid goal from its Save action");
            Check(new TrackerStore(data).State.Months.Single().Spent == 50000, "Desktop editing persists after window closes");
            Console.WriteLine($"All {_checks} desktop component checks passed. Rendered previews: {root}");
        }
        finally { if (window.IsVisible) window.Close(); app.Shutdown(); Directory.Delete(Path.GetDirectoryName(data)!, true); }
    }
    private static void Check(bool success, string name) { if (!success) throw new Exception("FAILED: " + name); _checks++; Console.WriteLine("PASS " + name); }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
    private static void Render(Window window, string path)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
    private static void PortableSmoke(string archive)
    {
        var root = Path.GetFullPath(Path.Combine(".artifacts", "portable-smoke-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try
        {
            ZipFile.ExtractToDirectory(archive, root);
            var exe = Path.Combine(root, "MyEconomyTracker-win-x64", "MyEconomyTracker.exe");
            var folder = Path.GetDirectoryName(exe)!;
            Check(File.Exists(exe) && !Directory.Exists(Path.Combine(folder, "Data")), "Portable ZIP is clean and contains the executable");
            void LaunchAndClose()
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
                start.Environment["DOTNET_ROOT"] = Path.Combine(root, "no-shared-runtime");
                using var process = Process.Start(start) ?? throw new Exception("The portable executable did not start.");
                try
                {
                    Check(process.WaitForInputIdle(15000), "Portable executable reaches an idle desktop message loop");
                    process.Refresh();
                    Check(process.MainWindowTitle == "My Economy Tracker", "Portable executable opens the tracker window");
                    Check(process.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(m.FileName)!.Equals(folder, StringComparison.OrdinalIgnoreCase)), "Portable executable loads its bundled runtime");
                    if (!process.CloseMainWindow() || !process.WaitForExit(10000)) throw new Exception("The portable app did not close normally.");
                    Check(process.ExitCode == 0, "Portable executable closes without an error");
                }
                finally { if (!process.HasExited) { process.Kill(); process.WaitForExit(); } }
            }
            LaunchAndClose();
            var data = Path.Combine(folder, "Data");
            var store = new TrackerStore(data);
            Check(store.State.Months.Count == 1, "First portable launch creates its local database");
            store.Commit(s => s.Months[0].Incomes[0] = 123456);
            LaunchAndClose();
            Check(new TrackerStore(data).State.Months[0].Incomes[0] == 123456, "Repeat portable launch preserves saved data");
            Console.WriteLine($"All {_checks} portable smoke checks passed.");
        }
        finally { Directory.Delete(root, true); }
    }
}
