using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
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
            Button CopyButton() => Descendants<Button>(content).Single(b => b.Content as string == "Copy last month");
            Check(!CopyButton().IsEnabled, "Copy is disabled without a previous budget");
            var second = (EntryEditor)grids[1].Items[1];
            second.Description = "Lunch";
            DataGridCell SelectCell(DataGrid grid, int row, int column)
            {
                var cell = Descendants<DataGridCell>(grid).Single(c => c.DataContext == grid.Items[row] && c.Column == grid.Columns[column]);
                cell.Focus();
                cell.IsSelected = true;
                Pump();
                return cell;
            }
            void DeleteCell(DataGridCell cell) => cell.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(cell)!, 0, Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            SelectCell(grids[0], 0, 0);
            var amountCell = SelectCell(grids[1], 1, 1);
            Check(grids.Sum(g => g.SelectedCells.Count) == 1 && amountCell.IsSelected, "Changing categories clears the previous selection");
            DeleteCell(amountCell);
            Check(second.Description == "Lunch" && second.Amount == "" && store.State.Months.Single().Spent == 50000, "Delete clears only the selected amount");
            DeleteCell(SelectCell(grids[1], 1, 0));
            Check(store.State.Months.Single().Categories.Single(c => c.Category == Category.Food).Entries[1].Description == "", "Delete saves a blank description");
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
            editor.Close();
            TrackerChecks(window, store, content, root);
            ((Button)window.FindName("BudgetNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var yearPicker = Descendants<ComboBox>(content).Single(c => AutomationProperties.GetName(c) == "Year");
            yearPicker.SelectedItem = year + 2; Pump();
            var previous = new DateTime(year + 2, month, 1).AddMonths(-1);
            store.Commit(s => s.GetMonth(previous.Year, previous.Month).Incomes[1] = 4321);
            ((Button)window.FindName("BudgetNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(CopyButton().IsEnabled, "Previous income enables copy");
            CopyButton().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(store.State.GetMonth(year + 2, month).Income == 4321 && Descendants<TextBox>(content).Any(t => t.Text == Money.Edit(4321)), "Copy saves and displays previous income");
            MultipleActivityChecks(root);
            window.Close();
            var modal = new GoalWindow(null, year, month) { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = 0 };
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                ((TextBox)typeof(GoalWindow).GetField("_title", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modal)!).Text = "A tested goal";
                ((TextBox)typeof(GoalWindow).GetField("_target", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modal)!).Text = "2500,50";
                Descendants<Button>(modal).Single(b => b.Content is string text && text.StartsWith("Save goal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, DispatcherPriority.ApplicationIdle);
            Check(modal.ShowDialog() == true && modal.Result?.Target == 250050 && modal.Result.Title == "A tested goal", "Goal dialog produces a valid goal from its Save action");
            Check(new TrackerStore(data).State.GetMonth(year, month).Spent == 50000, "Desktop editing persists after window closes");
            Console.WriteLine($"All {_checks} desktop component checks passed. Rendered previews: {root}");
        }
        finally { if (window.IsVisible) window.Close(); app.Shutdown(); Directory.Delete(Path.GetDirectoryName(data)!, true); }
    }
    private static void Check(bool success, string name) { if (!success) throw new Exception("FAILED: " + name); _checks++; Console.WriteLine("PASS " + name); }
    private static void TrackerChecks(MainWindow window, TrackerStore store, ContentControl content, string root)
    {
        var today = DateTime.Today;
        TextBox Input(string label) => Descendants<TextBox>(content).Single(t => AutomationProperties.GetName(t) == label);
        void Set(string label, string value)
        {
            var input = Input(label); input.Text = value;
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, input, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); Pump();
        }
        void Navigate(string name) { ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        void Tick(string name, bool value)
        {
            var box = Descendants<CheckBox>(content).Single(b => AutomationProperties.GetName(b) == name);
            box.IsChecked = value; box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); Pump();
        }
        Navigate("TrackerNav");
        Check(store.State.GetMonth(today.Year, today.Month).TrackerInitialized && !Input("Person 1 activity 1 target").IsEnabled && Descendants<CheckBox>(content).All(b => !b.IsEnabled),
            "Blank Tracker prompts for setup before enabling targets and ticks");
        Set("Person 1 name", "Alex"); Set("Person 1 activity 1", "Exercise"); Set("Person 1 activity 1 target", "1");
        var person = store.State.GetMonth(today.Year, today.Month).TrackerPeople[0];
        var goal = DailyTrackerLogic.TargetGoal(store.State, store.State.GetMonth(today.Year, today.Month), person.Id, person.Activities[0].Id)!;
        Check(Descendants<CheckBox>(content).Count() == DateTime.DaysInMonth(today.Year, today.Month) &&
            Descendants<CheckBox>(content).Count(b => b.IsEnabled) == today.Day, "Tracker renders all calendar days and enables only today and the past");
        Tick($"Alex · Exercise · activity 1 · {today:yyyy-MM}-01", true);
        Check(store.State.Achievements.Any(a => a.GoalId == goal.Id) && Descendants<TextBlock>(content).Any(t => t.Text == "1 / 1 day · Achieved ✦"),
            "Ticking a daily checkbox saves and displays an immediate achievement");
        Set("Person 1 activity 1 target", "1.5");
        Check(store.State.Goals.Single(g => g.Id == goal.Id).Target == 1 &&
            !(bool)typeof(MainWindow).GetMethod("FlushTrackerInputs", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!,
            "Invalid day targets remain highlighted and cannot be flushed or persisted");
        Set("Person 1 activity 1 target", "2");
        Check(store.State.Achievements.All(a => a.GoalId != goal.Id), "Raising a target immediately removes an unqualified award");
        Set("Person 1 activity 1 target", "1");
        Tick($"Alex · Exercise · activity 1 · {today:yyyy-MM}-01", false);
        Check(store.State.Achievements.All(a => a.GoalId != goal.Id), "Unticking in the real Tracker removes the award");
        Tick($"Alex · Exercise · activity 1 · {today:yyyy-MM}-01", true);
        Descendants<Button>(content).Single(b => b.Content is string t && t.Contains("Add second person")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Set("Person 2 name", "Sam"); Set("Person 2 activity 1", "Reading");
        Tick($"Sam · Reading · activity 1 · {today:yyyy-MM}-01", true);
        Check(store.State.GetMonth(today.Year, today.Month).TrackerPeople.Count == 2 &&
            store.State.Goals.Count(g => g.Kind == GoalKind.MonthlyTracker) == 1 &&
            Descendants<CheckBox>(content).Count() == 2 * DateTime.DaysInMonth(today.Year, today.Month), "Second person tracks a separate activity without requiring a target");
        Set("Person 1 name", "Alex updated");
        Check(DailyTrackerLogic.Person(store.State, today.Year, today.Month, person.Id).Activities[0].CheckedDays.Contains(1) &&
            store.State.Achievements.Any(a => a.GoalId == goal.Id), "Renaming through Tracker preserves daily progress and achievements");
        window.Width = 1440; window.Height = 960; Pump(); Render(window, Path.Combine(root, "tracker.png"));
        window.Width = 1000; window.Height = 720; Pump(); Render(window, Path.Combine(root, "tracker-small.png"));
        Check(Descendants<ScrollViewer>(content).Any(s => s.Content is StackPanel p && p.Children.OfType<Border>().Count() == DateTime.DaysInMonth(today.Year, today.Month) && s.ActualHeight > 80),
            "Tracker retains a scrollable daily table at minimum window size");
        Navigate("GoalsNav");
        Check(Descendants<TextBlock>(content).Any(t => t.Text == "Alex updated · Exercise") && Descendants<TextBlock>(content).Any(t => t.Text == "1 of 1 day completed"),
            "Tracker goals show the current person, activity, and day units");
        var card = Descendants<Border>(content).Single(b => b.Child is Grid && Descendants<TextBlock>(b).Any(t => t.Text == "Alex updated · Exercise"));
        Descendants<Button>(card).Single(b => Equals(b.Content, "Edit goal")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(((TextBlock)window.FindName("PageTitle")).Text == "Small steps, every day." && Input("Person 1 name").Text == "Alex updated",
            "Editing a Tracker goal returns to the matching month’s Tracker");
        Navigate("AchievementsNav");
        Check(Descendants<TextBlock>(content).Any(t => t.Text == "Alex updated · Exercise") && Descendants<TextBlock>(content).Any(t => t.Text == "1 of 1 day completed"),
            "Tracker achievement appears with day units in the existing achievements page");
        Render(window, Path.Combine(root, "tracker-achievement.png"));
        Navigate("TrackerNav");
        Descendants<Button>(content).Single(b => Equals(b.Content, "›")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var next = today.AddMonths(1);
        var copied = store.State.GetMonth(next.Year, next.Month);
        Check(((TextBlock)window.FindName("PageTitle")).Text == "Small steps, every day." && Input("Person 1 name").Text == "Alex updated" &&
            Input("Person 1 activity 1 target").Text == "1" && copied.TrackerPeople.All(p => p.Activities[0].CheckedDays.Count == 0) && Descendants<CheckBox>(content).All(b => !b.IsEnabled),
            "Month navigation stays on Tracker, copies setup, and disables future dates");
        Descendants<Button>(content).Single(b => Equals(b.Content, "‹")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(Descendants<CheckBox>(content).Count(b => b.IsChecked == true) == 2, "Returning to a month restores each person’s saved ticks");
        Set("Person 1 activity 1 target", "");
        Check(store.State.Goals.All(g => g.Id != goal.Id) && store.State.Achievements.All(a => a.GoalId != goal.Id) &&
            DailyTrackerLogic.Person(store.State, today.Year, today.Month, person.Id).Activities[0].CheckedDays.Contains(1), "Clearing a target in Tracker retains ticks and removes goal and award");
        var reloaded = new TrackerStore(store.DataDirectory);
        Check(reloaded.State.GetMonth(today.Year, today.Month).TrackerPeople.Count == 2 &&
            DailyTrackerLogic.Person(reloaded.State, today.Year, today.Month, person.Id).Activities[0].CheckedDays.Contains(1), "Desktop daily edits persist when the store is reopened");
    }
    private static void MultipleActivityChecks(string root)
    {
        var data = Path.Combine(root, "multiple-" + Guid.NewGuid().ToString("N"), "Data");
        var store = new TrackerStore(data);
        var window = new MainWindow(store) { Width = 1000, Height = 720, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = 0 };
        var today = DateTime.Today;
        try
        {
            window.Show(); Pump(); var content = (ContentControl)window.FindName("PageContent");
            void Set(string label, string value)
            {
                var input = Descendants<TextBox>(content).Single(t => AutomationProperties.GetName(t) == label); input.Text = value;
                input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, input, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); Pump();
            }
            void Click(string name)
            {
                Descendants<Button>(content).Single(b => AutomationProperties.GetName(b) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            }
            void Tick(string name, bool value)
            {
                var box = Descendants<CheckBox>(content).Single(b => AutomationProperties.GetName(b) == name);
                box.IsChecked = value; box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); Pump();
            }
            ((Button)window.FindName("TrackerNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Set("Person 1 name", "Alex"); Set("Person 1 activity 1", "Exercise"); Set("Person 1 activity 1 target", "1");
            Tick($"Alex · Exercise · activity 1 · {today:yyyy-MM}-01", true);
            Click("Add activity for person 1"); Set("Person 1 activity 2", "Reading"); Set("Person 1 activity 2 target", "1");
            Tick($"Alex · Reading · activity 2 · {today:yyyy-MM}-01", true);
            Click("Add activity for person 1"); Set("Person 1 activity 3", "Reading"); Set("Person 1 activity 3 target", "2");
            Tick($"Alex · Reading · activity 3 · {today:yyyy-MM}-01", true);
            Check(store.State.GetMonth(today.Year, today.Month).TrackerPeople[0].Activities.All(a => a.CheckedDays.SetEquals([1])) && store.State.Achievements.Count == 2,
                "Added activities, including duplicate titles, have independent daily controls and targets");
            Descendants<Button>(content).Single(b => b.Content is string t && t.Contains("Add second person")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Set("Person 2 name", "Sam"); Set("Person 2 activity 1", "Yoga"); Tick($"Sam · Yoga · activity 1 · {today:yyyy-MM}-01", true);
            Click("Add activity for person 2"); Set("Person 2 activity 2", "Cooking"); Set("Person 2 activity 2 target", "2"); Tick($"Sam · Cooking · activity 2 · {today:yyyy-MM}-01", true);
            Click("Add activity for person 2"); Set("Person 2 activity 3", "Walking"); Set("Person 2 activity 3 target", "3"); Tick($"Sam · Walking · activity 3 · {today:yyyy-MM}-01", true);
            var original = store.State.GetMonth(today.Year, today.Month);
            var personId = original.TrackerPeople[0].Id; var thirdActivity = original.TrackerPeople[0].Activities[2].Id;
            Check(Descendants<CheckBox>(content).Count() == 6 * DateTime.DaysInMonth(today.Year, today.Month) && Descendants<CheckBox>(content).Count(b => b.IsEnabled) == 6 * today.Day,
                "Six activity columns render every day and enforce the same future-date restriction");
            Check(!Descendants<Button>(content).Any(b => AutomationProperties.GetName(b).StartsWith("Add activity for person")), "Add activity controls disappear at the three-per-person limit");
            Tick($"Alex · Reading · activity 2 · {today:yyyy-MM}-01", false);
            Check(store.State.Achievements.Count == 1 && DailyTrackerLogic.Activity(store.State, today.Year, today.Month, personId, thirdActivity).CheckedDays.Contains(1),
                "Unticking one activity revokes only its own achievement and preserves the other same-title activity");
            Set("Person 1 name", "Alex updated"); Set("Person 1 activity 3", "Stretching");
            Check(DailyTrackerLogic.Activity(store.State, today.Year, today.Month, personId, thirdActivity).Title == "Stretching" &&
                DailyTrackerLogic.Activity(store.State, today.Year, today.Month, personId, thirdActivity).CheckedDays.Contains(1), "Renaming a person and one of three activities preserves its identity and ticks");
            Set("Person 1 activity 1 target", "");
            Check(store.State.Goals.Count == 4 && store.State.Achievements.Count == 0 && Descendants<CheckBox>(content).Count(b => b.IsChecked == true) == 5,
                "Clearing one activity target retains all five saved ticks and the other four goals");
            Render(window, Path.Combine(root, "tracker-six-activities-small.png"));
            Check(Descendants<ScrollViewer>(content).Any(s => s.Content is StackPanel p && p.Children.OfType<Border>().Count() == DateTime.DaysInMonth(today.Year, today.Month) && s.ActualHeight > 80),
                "Six activities leave a usable daily table at minimum window size");
            window.Width = 1440; window.Height = 960; Pump(); Render(window, Path.Combine(root, "tracker-six-activities.png"));
            Descendants<Button>(content).Single(b => Equals(b.Content, "›")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var next = today.AddMonths(1); var copied = store.State.GetMonth(next.Year, next.Month);
            Check(copied.TrackerPeople.All(p => p.Activities.Count == 3) && copied.TrackerPeople.SelectMany(p => p.Activities).All(a => a.CheckedDays.Count == 0) &&
                copied.TrackerPeople[0].Activities[2].Title == "Stretching" && store.State.Goals.Count(g => g.Year == next.Year && g.Month == next.Month) == 4,
                "The screen copies all six activities and optional targets into the next month without ticks");
            Descendants<Button>(content).Single(b => Equals(b.Content, "‹")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Descendants<CheckBox>(content).Count(b => b.IsChecked == true) == 5, "Month navigation restores six-activity history");
            ((Button)window.FindName("GoalsNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Descendants<TextBlock>(content).Any(t => t.Text == "Alex updated · Reading") && Descendants<TextBlock>(content).Any(t => t.Text == "Alex updated · Stretching") &&
                Descendants<TextBlock>(content).Any(t => t.Text == "Sam · Cooking"), "Goals identify individual activities for each person");
            var reloaded = new TrackerStore(data);
            Check(reloaded.State.GetMonth(today.Year, today.Month).TrackerPeople.SelectMany(p => p.Activities).Sum(a => a.CheckedDays.Count) == 5 &&
                reloaded.State.GetMonth(next.Year, next.Month).TrackerPeople.All(p => p.Activities.Count == 3), "Six-activity edits and copied setup persist after reopening the store");
            ActivityRemovalChecks(window, store, content, root);
        }
        finally { window.Close(); Directory.Delete(Path.GetDirectoryName(data)!, true); }
    }
    private static void ActivityRemovalChecks(MainWindow window, TrackerStore store, ContentControl content, string root)
    {
        var today = DateTime.Today; var next = today.AddMonths(1);
        void Set(string label, string value)
        {
            var input = Descendants<TextBox>(content).Single(t => AutomationProperties.GetName(t) == label); input.Text = value;
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, input, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent }); Pump();
        }
        bool RespondToRemoval(int activityNumber, string response, bool render = false)
        {
            var remove = Descendants<Button>(content).Single(b => AutomationProperties.GetName(b) == $"Remove activity {activityNumber} for person 1");
            var before = JsonSerializer.Serialize(store.State);
            var confirmedBeforeMutation = false; Exception? failure = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                Window? dialog = null;
                try
                {
                    dialog = Application.Current.Windows.OfType<Window>().Single(w => w.Title == "Remove activity?");
                    var cancel = Descendants<Button>(dialog).Single(b => Equals(b.Content, "Cancel"));
                    confirmedBeforeMutation = JsonSerializer.Serialize(store.State) == before && cancel.IsDefault && cancel.IsCancel &&
                        Descendants<TextBlock>(dialog).Any(t => t.Text.Contains("monthly target, and achievement") && t.Text.Contains("completed") && t.Text.Contains(today.ToString("yyyy")));
                    if (render) Render(dialog, Path.Combine(root, "activity-removal-confirmation.png"));
                    if (response == "close") dialog.Close();
                    else Descendants<Button>(dialog).Single(b => Equals(b.Content, response)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { failure = ex; dialog?.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            if (failure != null) throw failure;
            return confirmedBeforeMutation;
        }
        ((Button)window.FindName("TrackerNav")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var month = store.State.GetMonth(today.Year, today.Month);
        var personId = month.TrackerPeople[0].Id; var activityId = month.TrackerPeople[0].Activities[1].Id;
        var otherPerson = JsonSerializer.Serialize(month.TrackerPeople[1]);
        var otherMonth = JsonSerializer.Serialize(store.State.GetMonth(next.Year, next.Month));
        var tick = Descendants<CheckBox>(content).Single(b => AutomationProperties.GetName(b) == $"Alex updated · Reading · activity 2 · {today:yyyy-MM}-01");
        tick.IsChecked = true; tick.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); Pump();
        var goal = DailyTrackerLogic.TargetGoal(store.State, store.State.GetMonth(today.Year, today.Month), personId, activityId)!;
        Check(store.State.Achievements.Any(a => a.GoalId == goal.Id), "Activity removal fixture has saved ticks, a target, and an earned achievement");
        var beforeCancel = JsonSerializer.Serialize(store.State);
        Check(RespondToRemoval(2, "Cancel", render: true) && JsonSerializer.Serialize(store.State) == beforeCancel &&
            Descendants<CheckBox>(content).Count() == 6 * DateTime.DaysInMonth(today.Year, today.Month),
            "Cancel is the safe default and leaves ticks, target, achievement, and visible activity intact");
        Check(RespondToRemoval(2, "close") && JsonSerializer.Serialize(store.State) == beforeCancel,
            "Closing the activity confirmation also leaves all data intact");
        Check(RespondToRemoval(2, "Remove activity") &&
            DailyTrackerLogic.Person(store.State, today.Year, today.Month, personId).Activities.All(a => a.Id != activityId) &&
            store.State.Goals.All(g => g.Id != goal.Id) && store.State.Achievements.All(a => a.GoalId != goal.Id) &&
            Descendants<CheckBox>(content).Count() == 5 * DateTime.DaysInMonth(today.Year, today.Month),
            "Confirming removal deletes the selected activity, ticks, target, and achievement and rebuilds the table");
        Check(JsonSerializer.Serialize(store.State.GetMonth(today.Year, today.Month).TrackerPeople[1]) == otherPerson &&
            JsonSerializer.Serialize(store.State.GetMonth(next.Year, next.Month)) == otherMonth &&
            DailyTrackerLogic.Person(store.State, today.Year, today.Month, personId).Activities[1].Title == "Stretching",
            "Confirmed removal keeps neighboring activities, the other person, and an initialized month intact");
        Render(window, Path.Combine(root, "tracker-activity-removed.png"));
        Descendants<Button>(content).Single(b => AutomationProperties.GetName(b) == "Add activity for person 1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var replacement = DailyTrackerLogic.Person(store.State, today.Year, today.Month, personId).Activities[2];
        Set("Person 1 activity 3", "Cycling"); Set("Person 1 activity 3 target", "1");
        Check(replacement.Id != activityId && replacement.CheckedDays.Count == 0 &&
            DailyTrackerLogic.TargetGoal(store.State, store.State.GetMonth(today.Year, today.Month), personId, replacement.Id)!.Id != goal.Id,
            "A removed slot can be reused with a new activity and goal without restoring old progress");
        var removedIds = DailyTrackerLogic.Person(store.State, today.Year, today.Month, personId).Activities.Select(a => a.Id).ToHashSet();
        for (var i = 0; i < 3; i++)
            if (!RespondToRemoval(1, "Remove activity")) throw new Exception("Activity data changed before confirmation.");
        var emptied = DailyTrackerLogic.Person(store.State, today.Year, today.Month, personId);
        Check(emptied.Name == "Alex updated" && emptied.Activities.Count == 1 && !removedIds.Contains(emptied.Activities[0].Id) &&
            emptied.Activities[0].Title == "" && emptied.Activities[0].CheckedDays.Count == 0 &&
            !store.State.Goals.Any(g => g.Year == today.Year && g.Month == today.Month && g.TrackerPersonId == personId) &&
            !Descendants<TextBox>(content).Single(t => AutomationProperties.GetName(t) == "Person 1 activity 1 target").IsEnabled,
            "Removing the last activity leaves the name and a clean empty editor with no target or achievement");
        Set("Person 1 activity 1", "New activity");
        Check(Descendants<TextBox>(content).Single(t => AutomationProperties.GetName(t) == "Person 1 activity 1 target").IsEnabled &&
            DailyTrackerLogic.Person(new TrackerStore(store.DataDirectory).State, today.Year, today.Month, personId).Activities.Single().Title == "New activity",
            "The empty editor can start a new activity and the removal persists after reopening the store");
    }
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
