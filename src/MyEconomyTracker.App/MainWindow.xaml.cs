using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

namespace MyEconomyTracker.App;

public partial class MainWindow : Window
{
    private readonly TrackerStore _store;
    private int _year = DateTime.Today.Year, _month = DateTime.Today.Month;
    private string _page = "Budget";
    private bool _changingMonth;
    private readonly List<EntryEditor> _editors = [];
    private readonly List<TextBox> _moneyInputs = [];
    private readonly Dictionary<string, TextBlock> _summaries = [];
    private readonly Dictionary<Category, (TextBlock Total, TextBlock Remaining, TextBlock Status, ProgressBar Bar)> _categorySummaries = [];
    private TextBlock? _monthState;
    private Button? _finish;

    public MainWindow(TrackerStore store)
    {
        _store = store;
        InitializeComponent();
        _store.Commit(s => s.GetMonth(_year, _month));
        BuildBudget();
        Closing += OnClosing;
        var dayRefresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        dayRefresh.Tick += (_, _) => { if (_page == "Tracker") UpdateTrackerSummary(); };
        dayRefresh.Start(); Closed += (_, _) => dayRefresh.Stop();
    }

    private BudgetMonth Current => _store.State.Months.Single(m => m.Year == _year && m.Month == _month);
    private void Budget_Click(object sender, RoutedEventArgs e) { if (FlushEdits()) BuildBudget(); }
    private void Tracker_Click(object sender, RoutedEventArgs e) { if (FlushEdits()) BuildTracker(); }
    private void Goals_Click(object sender, RoutedEventArgs e) { if (FlushEdits()) BuildGoals(); }
    private void Achievements_Click(object sender, RoutedEventArgs e) { if (FlushEdits()) BuildAchievements(); }

    private void SetPage(string page, string title, string subtitle)
    {
        _page = page;
        PageTitle.Text = title; PageSubtitle.Text = subtitle;
        PageEyebrow.Text = page switch { "Tracker" => "ONE DAY. ONE SMALL WIN.", "Goals" => "A LITTLE PROGRESS, A LITTLE PRIZE", "Achievements" => "LOOK AT YOU GO", _ => "MAKE ROOM FOR WHAT MATTERS" };
        foreach (var (button, name) in new[] { (BudgetNav, "Budget"), (TrackerNav, "Tracker"), (GoalsNav, "Goals"), (AchievementsNav, "Achievements") })
        { button.Background = Ui.Brush(name == page ? "#304C47" : "#1F2938"); button.Foreground = name == page ? Ui.Green : Ui.Muted; }
        _editors.Clear(); _moneyInputs.Clear(); _summaries.Clear(); _categorySummaries.Clear(); _monthState = null; _finish = null;
        _trackerInputs.Clear(); _trackerPeopleHeaders.Clear(); _trackerSummaries.Clear(); _trackerChecks.Clear();
    }

    private bool Commit(Action<TrackerState> change)
    {
        try
        {
            var before = _store.State.Achievements.Select(a => a.GoalId).ToHashSet();
            _store.Commit(change);
            var gained = _store.State.Achievements.Count(a => !before.Contains(a.GoalId));
            SaveStatus.Text = gained > 0 ? $"✦ Nice work! {gained} achievement{(gained == 1 ? "" : "s")} unlocked. Saved locally at {DateTime.Now:HH:mm}." : $"✓ Saved locally at {DateTime.Now:HH:mm}. " + (_page == "Tracker" ? "Your daily progress is kept on this computer." : "Your wallet can exhale.");
            SaveStatus.Foreground = Ui.Green;
            if (_page == "Budget") UpdateBudgetSummary();
            if (_page == "Tracker") UpdateTrackerSummary();
            return true;
        }
        catch (Exception ex)
        {
            SaveStatus.Text = "Couldn’t save. Your previous data is safe. " + ex.Message; SaveStatus.Foreground = Ui.Red;
            MessageBox.Show(this, "The change couldn’t be saved. Your previous saved data is safe.\n\n" + ex.Message, "Couldn’t save", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private bool FlushEdits(bool clearFocus = true)
    {
        if (clearFocus) Keyboard.ClearFocus();
        if (!FlushTrackerInputs())
        {
            MessageBox.Show(this, "Check the highlighted Tracker field. Targets must be whole days within the selected month; blank means no target.", "Check Tracker setup", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (!_editors.Any(e => e.HasError) && !_moneyInputs.Any(b => !Money.TryParse(b.Text, out _))) return true;
        MessageBox.Show(this, "One amount needs a quick fix. Use a number from 0 to 1,000,000,000 SEK with up to two decimals. A comma or decimal point both work.", "Check that amount", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        Keyboard.ClearFocus();
        if ((!FlushTrackerInputs() || _editors.Any(x => x.HasError) || _moneyInputs.Any(b => !Money.TryParse(b.Text, out _))) &&
            MessageBox.Show(this, "An invalid edit has not been saved. Close and discard that invalid edit? All valid saved entries will be kept.", "Unsaved edit", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
    }

    private TextBox MoneyInput(long amount, Func<long, bool> save)
    {
        var box = new TextBox { Text = Money.Edit(amount), Tag = amount, MinWidth = 95, MaxLength = 18, ToolTip = "SEK · use a comma or point for öre", HorizontalContentAlignment = HorizontalAlignment.Right };
        _moneyInputs.Add(box);
        box.LostKeyboardFocus += (_, _) =>
        {
            if (!Money.TryParse(box.Text, out var value))
            { box.BorderBrush = Ui.Red; SaveStatus.Text = "That amount needs a number with up to two decimals."; SaveStatus.Foreground = Ui.Red; return; }
            box.ClearValue(Control.BorderBrushProperty);
            if (value != (long)box.Tag && !save(value)) box.Text = Money.Edit((long)box.Tag);
            else { box.Tag = value; box.Text = Money.Edit(value); }
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); e.Handled = true; } };
        return box;
    }

    private void CopyLastMonth(object sender, RoutedEventArgs args)
    {
        if (!FlushEdits() || BudgetLogic.PreviousBudget(_store.State, Current) is not { } previous) return;
        if (BudgetLogic.HasCopyableInputs(Current) && MessageBox.Show(this,
            $"Replace income, budgets and entries for Fixed expenses, Transport, Pleasure and Savings in {Current.Key} with values from {previous.Key}?\n\nThis includes blank fields and savings goal assignments.",
            "Copy last month?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (Commit(s => BudgetLogic.CopyPreviousInputs(s, s.GetMonth(_year, _month)))) BuildBudget();
    }

    private void BuildBudget()
    {
        SetPage("Budget", "Give your money a game plan.", "A clear month. A calmer wallet. Enter amounts in SEK; valid edits save automatically when you leave a field.");
        var root = new DockPanel();
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 17) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var copy = Ui.Button("Copy last month", CopyLastMonth);
        copy.IsEnabled = BudgetLogic.PreviousBudget(_store.State, Current) != null;
        copy.ToolTip = copy.IsEnabled
            ? "Copy income, budgets, entries and savings goal assignments for Fixed expenses, Transport, Pleasure and Savings."
            : "The previous month has no eligible inputs to copy.";
        ToolTipService.SetShowOnDisabled(copy, true);
        _monthState = Ui.Text("", 11, Ui.Muted); _monthState.VerticalAlignment = VerticalAlignment.Center; _monthState.Margin = new Thickness(0, 0, 12, 0); actions.Children.Add(_monthState);
        actions.Children.Add(copy);
        _finish = Ui.Button("Finish month  ✓", FinishMonth, true); actions.Children.Add(_finish);
        DockPanel.SetDock(actions, Dock.Right); toolbar.Children.Add(actions);
        toolbar.Children.Add(MonthControls()); top.Children.Add(toolbar);
        var incomes = new Grid { Margin = new Thickness(0, 0, 0, 15) };
        for (var i = 0; i < 3; i++)
        {
            var index = i; incomes.ColumnDefinitions.Add(new ColumnDefinition());
            var panel = new DockPanel(); var label = Ui.Text($"INCOME {i + 1}", 10, Ui.Muted, true); label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new Thickness(0, 0, 12, 0); panel.Children.Add(label);
            panel.Children.Add(MoneyInput(Current.Incomes[index], value => Commit(s => s.GetMonth(_year, _month).Incomes[index] = value)));
            var card = Ui.Card(panel, new Thickness(12)); card.Margin = new Thickness(0, 0, i == 2 ? 0 : 10, 0); Grid.SetColumn(card, i); incomes.Children.Add(card);
        }
        top.Children.Add(incomes);
        var summaryGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (key, title, tint) in new[] { ("income", "TOTAL INCOME", Ui.Muted), ("spent", "SPENT", Ui.Orange), ("saved", "SET ASIDE", Ui.Green), ("available", "FREE TO SPEND", Ui.Green) })
        {
            var index = summaryGrid.ColumnDefinitions.Count; summaryGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var panel = new StackPanel(); panel.Children.Add(Ui.Text(title, 10, tint, true));
            var value = Ui.Text("", 23, bold: true); value.TextWrapping = TextWrapping.NoWrap;
            panel.Children.Add(new Viewbox { Child = value, Height = 33, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 7, 0, 0) }); _summaries[key] = value;
            var card = Ui.Card(panel); card.Margin = new Thickness(0, 0, index == 3 ? 0 : 10, 0); Grid.SetColumn(card, index); summaryGrid.Children.Add(card);
        }
        top.Children.Add(summaryGrid);
        var budgetLine = Ui.Text("", 11, Ui.Muted); budgetLine.Margin = new Thickness(1, 0, 0, 13); _summaries["budget"] = budgetLine; top.Children.Add(budgetLine);
        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var category in Categories.All) columns.Children.Add(BuildCategory(category));
        root.Children.Add(new ScrollViewer { Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        PageContent.Content = root; UpdateBudgetSummary();
    }

    private FrameworkElement BuildCategory(Category category)
    {
        var savings = category == Category.Savings;
        var panel = new StackPanel();
        var heading = Ui.Text(Categories.Name(category), 16, savings ? Ui.Green : null, true); heading.Margin = new Thickness(0, 0, 0, 13); panel.Children.Add(heading);
        var budgetLabel = Ui.Text(savings ? "MONTHLY SAVING TARGET · SEK" : "MONTHLY BUDGET · SEK", 9, Ui.Muted, true); budgetLabel.Margin = new Thickness(0, 0, 0, 6); panel.Children.Add(budgetLabel);
        panel.Children.Add(MoneyInput(Current.Categories.Single(c => c.Category == category).Budget, value => Commit(s => s.GetMonth(_year, _month).Categories.Single(c => c.Category == category).Budget = value)));
        var status = Ui.Text("", 10, Ui.Muted); status.Margin = new Thickness(0, 9, 0, 6); panel.Children.Add(status);
        var bar = new ProgressBar { Height = 4, Background = Ui.Brush("#324052"), Foreground = Ui.Green, Maximum = 100, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 13) }; panel.Children.Add(bar);
        var entries = new List<EntryEditor>();
        var source = Current.Categories.Single(c => c.Category == category);
        for (var i = 0; i < 20; i++)
        {
            var index = i;
            var editor = new EntryEditor(source.Entries[i], row =>
            {
                if (!Money.TryParse(row.Amount, out var amount)) return false;
                return Commit(s => { var entry = s.GetMonth(_year, _month).Categories.Single(c => c.Category == category).Entries[index]; entry.Description = row.Description; entry.Amount = amount; entry.GoalId = row.GoalId; });
            }, () => { if (_editors.Any(e => e.HasError)) { SaveStatus.Text = "An amount needs a number with up to two decimals."; SaveStatus.Foreground = Ui.Red; } });
            entries.Add(editor); _editors.Add(editor);
        }
        var grid = new DataGrid { ItemsSource = entries, Height = 32 + 20 * 42 + 2, EnableRowVirtualization = false, SelectionMode = DataGridSelectionMode.Single };
        grid.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!grid.IsKeyboardFocusWithin) grid.UnselectAllCells();
        };
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None ||
                e.OriginalSource is not DataGridCell { IsEditing: false, IsSelected: true, DataContext: EntryEditor row } cell) return;
            if (cell.Column == grid.Columns[0]) row.Description = "";
            else if (cell.Column == grid.Columns[1]) row.Amount = "";
            else return;
            e.Handled = true;
        };
        ScrollViewer.SetVerticalScrollBarVisibility(grid, ScrollBarVisibility.Disabled); ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Disabled);
        var displayStyle = new Style(typeof(TextBlock)); displayStyle.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(5, 0, 5, 0))); displayStyle.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center)); displayStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        var editStyle = new Style(typeof(TextBox), (Style)FindResource(typeof(TextBox))); editStyle.Setters.Add(new Setter(TextBox.MaxLengthProperty, 300));
        grid.Columns.Add(new DataGridTextColumn { Header = "DESCRIPTION", Width = new DataGridLength(1, DataGridLengthUnitType.Star), Binding = new Binding(nameof(EntryEditor.Description)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, ElementStyle = displayStyle, EditingElementStyle = editStyle });
        var amountStyle = new Style(typeof(TextBlock), displayStyle); amountStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        grid.Columns.Add(new DataGridTextColumn { Header = "SEK", Width = 86, Binding = new Binding(nameof(EntryEditor.Amount)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnDataErrors = true }, ElementStyle = amountStyle });
        if (savings)
        {
            var choices = new[] { new GoalChoice(null, "Unassigned") }.Concat(_store.State.Goals.Where(g => g.Kind == GoalKind.OngoingSaving).Select(g => new GoalChoice(g.Id, g.Title))).ToList();
            grid.Columns.Add(new DataGridComboBoxColumn { Header = "GOAL", Width = 120, ItemsSource = choices, DisplayMemberPath = nameof(GoalChoice.Name), SelectedValuePath = nameof(GoalChoice.Id), SelectedValueBinding = new Binding(nameof(EntryEditor.GoalId)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
        }
        panel.Children.Add(grid);
        var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; footer.Children.Add(Ui.Text(savings ? "TOTAL SET ASIDE" : "TOTAL SPENT", 9, Ui.Muted, true));
        var total = Ui.Text("", 18, bold: true); total.Margin = new Thickness(0, 4, 0, 6); footer.Children.Add(total);
        var remaining = Ui.Text("", 11); footer.Children.Add(remaining); panel.Children.Add(footer);
        _categorySummaries[category] = (total, remaining, status, bar);
        var card = Ui.Card(panel, new Thickness(13)); card.Width = savings ? 410 : 258; card.Margin = new Thickness(0, 0, 10, 5); card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    private void UpdateBudgetSummary()
    {
        if (_summaries.Count == 0) return;
        var current = Current;
        _summaries["income"].Text = Money.Format(current.Income); _summaries["spent"].Text = Money.Format(current.Spent); _summaries["saved"].Text = Money.Format(current.Saved); _summaries["available"].Text = Money.Format(current.Available);
        _summaries["available"].Foreground = Ui.StatusColor(BudgetLogic.Status(current.Income, current.Spent + current.Saved));
        _summaries["budget"].Text = $"PLANNED {Money.Format(current.Planned)}   ·   BUDGET LEFT {Money.Format(current.BudgetLeft)}   ·   UNALLOCATED INCOME {Money.Format(current.Income - current.Planned)}   ·   20 rows per category — scroll right for more →";
        _summaries["budget"].Foreground = Ui.StatusColor(BudgetLogic.Status(current.Planned, current.Spent + current.Saved));
        if (_monthState != null) _monthState.Text = current.Complete ? "✓ COMPLETE" : "IN PROGRESS";
        if (_finish != null) _finish.Content = current.Complete ? "Reopen month" : "Finish month  ✓";
        foreach (var c in current.Categories)
        {
            if (!_categorySummaries.TryGetValue(c.Category, out var ui)) continue;
            var saving = c.Category == Category.Savings;
            var status = BudgetLogic.Status(c.Budget, c.Total);
            var color = saving ? (c.Budget == 0 ? Ui.Muted : c.Total >= c.Budget ? Ui.Green : Ui.Orange) : Ui.StatusColor(status);
            ui.Total.Text = Money.Format(c.Total); ui.Remaining.Text = saving ? (c.Budget == 0 ? "Set a saving target above" : c.Total >= c.Budget ? "Target met. Future you says thanks." : Money.Format(c.Remaining) + " to your target") : Money.Format(c.Remaining) + " left";
            ui.Remaining.Foreground = color; ui.Status.Foreground = color; ui.Bar.Foreground = color;
            ui.Status.Text = saving ? (c.Budget == 0 ? "Saving a little is still saving." : c.Total >= c.Budget ? "Target reached ✦" : "Building your cushion") : Ui.StatusLabel(status);
            ui.Bar.Value = c.Budget == 0 ? 0 : Math.Min(100, 100d * c.Total / c.Budget);
        }
    }

    private void ChangeDate(int offset)
    {
        if (!FlushEdits()) return;
        var date = new DateTime(_year, _month, 1);
        if ((offset < 0 && date == new DateTime(1900, 1, 1)) || (offset > 0 && _year == 9999 && _month == 12)) return;
        date = date.AddMonths(offset); SwitchMonth(date.Year, date.Month);
    }
    private bool SwitchMonth(int year, int month)
    {
        var tracker = _page == "Tracker";
        if (!Commit(s => { s.GetMonth(year, month); if (tracker) DailyTrackerLogic.Initialize(s, year, month); })) return false;
        _year = year; _month = month; if (tracker) BuildTracker(); else BuildBudget();
        return true;
    }
    private void FinishMonth(object sender, RoutedEventArgs args)
    {
        if (!FlushEdits()) return;
        var complete = !Current.Complete;
        if (MessageBox.Show(this, complete ? "All entries in? Finishing the month checks its spending goals. You can still correct entries later." : "Reopening the month removes its spending achievements until you finish it again. Saving achievements stay based on their totals.", complete ? "Wrap up this month?" : "Reopen this month?", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Commit(s => s.GetMonth(_year, _month).Complete = complete);
    }

    private void BuildGoals()
    {
        SetPage("Goals", "Give future you something to cheer for.", "Save for the big stuff. Keep spending in check. Set daily activity targets on Tracker.");
        var root = new DockPanel();
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var add = Ui.Button("＋  New goal", (_, _) => EditGoal(null), true); add.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(add, Dock.Right); toolbar.Children.Add(add);
        toolbar.Children.Add(Ui.Text($"{_store.State.Goals.Count} goals  ·  {_store.State.Achievements.Count} achieved", 13, Ui.Muted));
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        var cards = new StackPanel();
        if (_store.State.Goals.Count == 0) cards.Children.Add(EmptyState("Your next win starts here.", "A holiday fund? A calmer food budget? Add a goal and choose your reward.", "Create your first goal", () => EditGoal(null)));
        foreach (var goal in _store.State.Goals.OrderBy(g => BudgetLogic.Qualifies(_store.State, g)).ThenBy(g => g.Title)) cards.Children.Add(GoalCard(goal, null));
        root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); PageContent.Content = root;
    }
    private void BuildAchievements()
    {
        SetPage("Achievements", "Proof that small steps add up.", "Your reached goals, earned rewards, and the dates you made them happen.");
        var cards = new StackPanel();
        if (_store.State.Achievements.Count == 0) cards.Children.Add(EmptyState("The trophy shelf is warming up.", "Reach a saving or Tracker target, or finish a month within your spending goal. Your wins will appear here.", "See your goals", BuildGoals));
        foreach (var achievement in _store.State.Achievements.OrderByDescending(a => a.AchievedAt))
        { var goal = _store.State.Goals.Single(g => g.Id == achievement.GoalId); cards.Children.Add(GoalCard(goal, achievement)); }
        PageContent.Content = new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    private FrameworkElement GoalCard(Goal goal, Achievement? achievement)
    {
        var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        row.Children.Add(Ui.GoalImage(goal.ImageFile, _store.ImagesDirectory));
        var body = new StackPanel { Margin = new Thickness(0, 0, 20, 0) }; Grid.SetColumn(body, 1); row.Children.Add(body);
        var earned = _store.State.Achievements.Any(a => a.GoalId == goal.Id);
        body.Children.Add(Ui.Text(Ui.GoalPeriod(goal) + (earned ? "  ·  ACHIEVED ✦" : ""), 10, earned ? Ui.Green : Ui.Muted, true));
        var person = goal.Kind == GoalKind.MonthlyTracker ? DailyTrackerLogic.Person(_store.State, goal.Year, goal.Month, goal.TrackerPersonId!.Value) : null;
        var activity = person?.Activities.Single(a => a.Id == goal.TrackerActivityId);
        var title = Ui.Text(person == null ? goal.Title : person.Name + " · " + activity!.Title, 20, bold: true); title.Margin = new Thickness(0, 5, 0, 6); body.Children.Add(title);
        var progress = BudgetLogic.Progress(_store.State, goal);
        body.Children.Add(Ui.Text(goal.Kind == GoalKind.MonthlyTracker ? $"{progress} of {goal.Target} {(goal.Target == 1 ? "day" : "days")} completed" : goal.Kind == GoalKind.MonthlySpending ? Money.Format(progress) + " spent · " + Money.Format(goal.Target) + " limit" : Money.Format(progress) + " of " + Money.Format(goal.Target) + " saved", 13));
        var withinLimit = progress <= goal.Target;
        body.Children.Add(new ProgressBar { Value = Math.Min(100, 100d * progress / goal.Target), Maximum = 100, Height = 5, Background = Ui.Brush("#324052"), Foreground = goal.Kind == GoalKind.MonthlySpending && !withinLimit ? Ui.Red : Ui.Green, BorderThickness = new Thickness(0), Margin = new Thickness(0, 10, 0, 9) });
        var status = achievement != null ? "Achieved " + achievement.AchievedAt.ToLocalTime().ToString("dd MMM yyyy · HH:mm") : earned ? "You did it. Go enjoy that reward." : goal.Kind == GoalKind.MonthlyTracker ? $"{Math.Max(0, goal.Target - progress)} days to go. One tick at a time." : goal.Kind == GoalKind.MonthlySpending ? (withinLimit ? "Within your limit. Finish the month to earn this one." : "Over the limit. A new month is a fresh start.") : Money.Format(Math.Max(0, goal.Target - progress)) + " to go. Every little bit counts.";
        body.Children.Add(Ui.Text(status, 12, earned ? Ui.Green : Ui.Muted));
        var reward = Ui.Text("YOUR REWARD  ·  " + (string.IsNullOrWhiteSpace(goal.Reward) ? "A well-earned proud moment." : goal.Reward), 12, Ui.Orange); reward.Margin = new Thickness(0, 10, 0, 0); body.Children.Add(reward);
        var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(buttons, 2); row.Children.Add(buttons);
        if (achievement == null)
        {
            var edit = Ui.Button("Edit goal", (_, _) => EditGoal(goal)); edit.Margin = new Thickness(0, 0, 0, 9); buttons.Children.Add(edit);
            var delete = Ui.Button("Delete", (_, _) => DeleteGoal(goal)); delete.Margin = new Thickness(0); delete.Foreground = Ui.Red; buttons.Children.Add(delete);
        }
        else buttons.Children.Add(Ui.Text("✦\nYOU EARNED IT", 16, Ui.Green, true));
        var card = Ui.Card(row, new Thickness(20)); card.Margin = new Thickness(0, 0, 0, 14); return card;
    }
    private FrameworkElement EmptyState(string title, string description, string action, Action callback)
    {
        var body = new StackPanel { Margin = new Thickness(30), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 530 };
        var icon = Ui.Text("✦", 45, Ui.Green); icon.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(icon);
        var caption = Ui.Text(title, 24, bold: true); caption.TextAlignment = TextAlignment.Center; caption.Margin = new Thickness(0, 14, 0, 10); body.Children.Add(caption);
        var text = Ui.Text(description, 14, Ui.Muted); text.TextAlignment = TextAlignment.Center; text.Margin = new Thickness(0, 0, 0, 22); body.Children.Add(text);
        var button = Ui.Button(action, (_, _) => callback(), true); button.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(button); return Ui.Card(body);
    }
    private void EditGoal(Goal? goal)
    {
        if (goal?.Kind == GoalKind.MonthlyTracker)
        {
            if (!FlushEdits()) return;
            _year = goal.Year; _month = goal.Month; BuildTracker(); return;
        }
        var dialog = new GoalWindow(goal, _year, _month) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result == null) return;
        string? imported = null;
        try
        {
            var result = dialog.Result;
            if (dialog.SelectedImagePath != null) result.ImageFile = imported = _store.ImportImage(dialog.SelectedImagePath);
            if (Commit(s =>
            {
                // Changing an ongoing goal's type detaches assignments that no longer apply.
                if (result.Kind != GoalKind.OngoingSaving)
                    foreach (var entry in s.Months.SelectMany(m => m.Categories).SelectMany(c => c.Entries).Where(e => e.GoalId == result.Id)) entry.GoalId = null;
                s.Goals.RemoveAll(g => g.Id == result.Id); s.Goals.Add(result);
            })) { BuildGoals(); imported = null; }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Couldn’t save goal", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { if (imported != null) File.Delete(Path.Combine(_store.ImagesDirectory, imported)); }
    }
    private void DeleteGoal(Goal goal)
    {
        var retained = goal.Kind == GoalKind.MonthlyTracker ? "Daily ticks will stay in Tracker. You can set a new target there." : "Savings entries will stay in your budgets and become unassigned.";
        if (MessageBox.Show(this, $"Delete “{goal.Title}” and its achievement? {retained}", "Delete this goal?", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes && Commit(s => BudgetLogic.DeleteGoal(s, goal.Id))) BuildGoals();
    }
    private void Backup_Click(object sender, RoutedEventArgs args)
    {
        if (!FlushEdits()) return;
        var dialog = new SaveFileDialog { Filter = "Tracker backup|*.metbackup", FileName = "MyEconomyTracker-" + DateTime.Today.ToString("yyyy-MM-dd") + ".metbackup" };
        if (dialog.ShowDialog(this) != true) return;
        try { _store.Backup(dialog.FileName); SaveStatus.Text = "✓ Backup saved. Budgets, daily tracking, goals, achievements, and images are all tucked in."; SaveStatus.Foreground = Ui.Green; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Couldn’t create backup", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private void Restore_Click(object sender, RoutedEventArgs args)
    {
        if (!FlushEdits()) return;
        var dialog = new OpenFileDialog { Filter = "Tracker backup|*.metbackup" };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, "Restore this backup in place of your current tracker? A safety copy of your current Data folder will be kept beside the app.", "Restore backup?", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var safety = _store.Restore(dialog.FileName);
            // A backup may not contain the month currently selected in the UI.
            _store.Commit(s => s.GetMonth(_year, _month)); BuildBudget();
            SaveStatus.Text = "✓ Backup restored. Previous data kept at " + safety; SaveStatus.Foreground = Ui.Green;
        }
        catch (Exception ex) { MessageBox.Show(this, "The backup couldn’t be restored.\n\n" + ex.Message, "Couldn’t restore backup", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
