using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using MyEconomyTracker.Core;

namespace MyEconomyTracker.App;

public partial class MainWindow
{
    private sealed record TrackerInput(TextBox Box, Func<string, string?> Validate, Func<string, bool> Save);
    private readonly List<TrackerInput> _trackerInputs = [];
    private readonly Dictionary<Guid, TextBlock> _trackerPeopleHeaders = [];
    private readonly Dictionary<(Guid Person, Guid Activity), (TextBlock Header, TextBlock Progress, ProgressBar Bar, TextBox Target)> _trackerSummaries = [];
    private readonly List<(Guid PersonId, Guid ActivityId, int Day, CheckBox Box)> _trackerChecks = [];

    private StackPanel MonthControls()
    {
        var dates = new StackPanel { Orientation = Orientation.Horizontal };
        dates.Children.Add(Ui.Button("‹", (_, _) => ChangeDate(-1)));
        var month = new ComboBox { ItemsSource = CultureInfo.GetCultureInfo("en-GB").DateTimeFormat.MonthNames.Take(12).ToList(), SelectedIndex = _month - 1, Width = 140, Margin = new Thickness(0, 0, 8, 0) };
        var year = new ComboBox { ItemsSource = Enumerable.Range(1900, 8100).ToArray(), SelectedItem = _year, Width = 95, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(month, "Month"); AutomationProperties.SetName(year, "Year");
        month.SelectionChanged += (_, _) =>
        {
            if (_changingMonth) return;
            if (!FlushEdits() || !SwitchMonth(_year, month.SelectedIndex + 1))
            { _changingMonth = true; month.SelectedIndex = _month - 1; _changingMonth = false; }
        };
        year.SelectionChanged += (_, _) =>
        {
            if (_changingMonth || year.SelectedItem is not int value) return;
            if (!FlushEdits() || !SwitchMonth(value, _month))
            { _changingMonth = true; year.SelectedItem = _year; _changingMonth = false; }
        };
        dates.Children.Add(month); dates.Children.Add(year); dates.Children.Add(Ui.Button("›", (_, _) => ChangeDate(1)));
        return dates;
    }

    private void BuildTracker()
    {
        if (!Current.TrackerInitialized && !Commit(s => DailyTrackerLogic.Initialize(s, _year, _month))) return;
        SetPage("Tracker", "Small steps, every day.", "Up to three activities per person. Names, activities, and day targets save when you leave a field.");
        var root = new DockPanel();
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var dates = MonthControls(); dates.Margin = new Thickness(0, 0, 0, 14); top.Children.Add(dates);
        var setup = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        setup.ColumnDefinitions.Add(new ColumnDefinition()); setup.ColumnDefinitions.Add(new ColumnDefinition());
        for (var index = 0; index < Current.TrackerPeople.Count; index++)
        {
            var person = Current.TrackerPeople[index]; var id = person.Id;
            var panel = new StackPanel();
            var name = TrackerTextInput(person.Name, $"Person {index + 1} name", 100,
                value => string.IsNullOrWhiteSpace(value) && (DailyTrackerLogic.Person(_store.State, _year, _month, id).Activities.Any(a => a.CheckedDays.Count > 0) ||
                    _store.State.Goals.Any(g => g.Kind == GoalKind.MonthlyTracker && g.Year == _year && g.Month == _month && g.TrackerPersonId == id))
                    ? "Keep a name for a person with progress or targets." : null,
                value => Commit(s => DailyTrackerLogic.UpdatePerson(s, _year, _month, id, value)));
            var nameRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) }); nameRow.ColumnDefinitions.Add(new ColumnDefinition());
            var nameLabel = Ui.Text($"PERSON {index + 1} · NAME", 9, Ui.Green, true); nameLabel.VerticalAlignment = VerticalAlignment.Center;
            nameRow.Children.Add(nameLabel); Grid.SetColumn(name, 1); nameRow.Children.Add(name); panel.Children.Add(nameRow);
            var captions = ActivitySetupColumns();
            captions.Children.Add(Ui.Text("ACTIVITY", 9, Ui.Muted, true));
            var targetCaption = Ui.Text("DAY TARGET", 9, Ui.Muted, true); Grid.SetColumn(targetCaption, 1); captions.Children.Add(targetCaption); panel.Children.Add(captions);
            for (var activityIndex = 0; activityIndex < person.Activities.Count; activityIndex++)
            {
                var activity = person.Activities[activityIndex]; var activityId = activity.Id;
                var fields = ActivitySetupColumns(); fields.Margin = new Thickness(0, 5, 0, 0);
                var title = TrackerTextInput(activity.Title, $"Person {index + 1} activity {activityIndex + 1}", 100,
                    value => string.IsNullOrWhiteSpace(value) && (DailyTrackerLogic.Activity(_store.State, _year, _month, id, activityId).CheckedDays.Count > 0 ||
                        DailyTrackerLogic.TargetGoal(_store.State, Current, id, activityId) != null)
                        ? "Keep a title for an activity with progress or a target." : null,
                    value => Commit(s => DailyTrackerLogic.UpdateActivity(s, _year, _month, id, activityId, value)));
                title.Margin = new Thickness(0, 0, 8, 0); fields.Children.Add(title);
                var goal = DailyTrackerLogic.TargetGoal(_store.State, Current, id, activityId);
                var target = TrackerTextInput(goal?.Target.ToString(CultureInfo.InvariantCulture) ?? "", $"Person {index + 1} activity {activityIndex + 1} target", 3,
                    value => string.IsNullOrWhiteSpace(value) || int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days >= 1 && days <= DateTime.DaysInMonth(_year, _month)
                        ? null : $"Enter a whole number from 1 to {DateTime.DaysInMonth(_year, _month)}, or leave blank.",
                    value => Commit(s => DailyTrackerLogic.SetTarget(s, _year, _month, id, activityId,
                        string.IsNullOrWhiteSpace(value) ? null : int.Parse(value, CultureInfo.InvariantCulture))));
                Grid.SetColumn(target, 1); fields.Children.Add(target);
                var remove = Ui.Button("×", (_, _) => RemoveTrackerActivity(id, activityId));
                remove.Foreground = Ui.Red; remove.FontSize = 18; remove.Padding = new Thickness(5, 0, 5, 0); remove.Margin = new Thickness(6, 0, 0, 0);
                remove.ToolTip = "Remove activity, ticks, target, and achievement";
                AutomationProperties.SetName(remove, $"Remove activity {activityIndex + 1} for person {index + 1}");
                Grid.SetColumn(remove, 2); fields.Children.Add(remove); panel.Children.Add(fields);
                var progress = Ui.Text("", 11, Ui.Green); progress.Margin = new Thickness(0, 3, 0, 3); panel.Children.Add(progress);
                var bar = new ProgressBar { Height = 3, Background = Ui.Brush("#324052"), Foreground = Ui.Green, Maximum = 100, BorderThickness = new Thickness(0) }; panel.Children.Add(bar);
                _trackerSummaries[(id, activityId)] = (TrackerHeader(), progress, bar, target);
            }
            if (person.Activities.Count < 3)
            {
                var add = Ui.Button("＋  Add activity", (_, _) =>
                {
                    if (FlushEdits() && Commit(s => DailyTrackerLogic.AddActivity(s, _year, _month, id))) BuildTracker();
                });
                add.Margin = new Thickness(0, 9, 0, 0); add.Padding = new Thickness(10, 7, 10, 7);
                AutomationProperties.SetName(add, $"Add activity for person {index + 1}"); panel.Children.Add(add);
            }
            var card = Ui.Card(panel); card.Margin = new Thickness(0, 0, index == 0 ? 10 : 0, 0); Grid.SetColumn(card, index); setup.Children.Add(card);
        }
        if (Current.TrackerPeople.Count < 2)
        {
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(Ui.Text("Make room for one more.", 18, bold: true));
            var help = Ui.Text("A second person can track up to three activities of their own.", 12, Ui.Muted); help.Margin = new Thickness(0, 8, 0, 16); panel.Children.Add(help);
            panel.Children.Add(Ui.Button("＋  Add second person", (_, _) =>
            {
                if (FlushEdits() && Commit(s => DailyTrackerLogic.AddPerson(s, _year, _month))) BuildTracker();
            }));
            var card = Ui.Card(panel); Grid.SetColumn(card, 1); setup.Children.Add(card);
        }
        top.Children.Add(setup);
        var hint = Ui.Text("Tick today or a past day. Future days are disabled. Each activity has its own optional day target.", 11, Ui.Muted);
        hint.Margin = new Thickness(0, 0, 0, 10); top.Children.Add(hint);
        var activities = Current.TrackerPeople.SelectMany(p => p.Activities.Select(a => (Person: p, Activity: a))).ToList();
        var peopleRow = TrackerColumns(activities.Count); var headerRow = TrackerColumns(activities.Count);
        headerRow.Children.Add(Ui.Text("DAY", 10, Ui.Muted, true));
        var column = 1;
        foreach (var person in Current.TrackerPeople)
        {
            var header = TrackerHeader(); _trackerPeopleHeaders[person.Id] = header;
            Grid.SetColumn(header, column); Grid.SetColumnSpan(header, person.Activities.Count); peopleRow.Children.Add(header);
            foreach (var activity in person.Activities)
            {
                var activityHeader = _trackerSummaries[(person.Id, activity.Id)].Header;
                Grid.SetColumn(activityHeader, column++); headerRow.Children.Add(activityHeader);
            }
        }
        peopleRow.Margin = new Thickness(14, 0, 26, 4); headerRow.Margin = new Thickness(14, 0, 26, 8);
        top.Children.Add(peopleRow); top.Children.Add(headerRow);
        var daysPanel = new StackPanel();
        for (var day = 1; day <= DateTime.DaysInMonth(_year, _month); day++)
        {
            var date = new DateOnly(_year, _month, day);
            var row = TrackerColumns(activities.Count); row.Height = 36;
            var label = Ui.Text(date.ToString("ddd dd", CultureInfo.GetCultureInfo("en-GB")), 12, date == DateOnly.FromDateTime(DateTime.Today) ? Ui.Green : Ui.Muted);
            label.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(label);
            for (var i = 0; i < activities.Count; i++)
            {
                var personId = activities[i].Person.Id; var activityId = activities[i].Activity.Id; var selectedDay = day;
                var box = new CheckBox { Style = (Style)FindResource("TrackerCheckBox"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                box.Click += (_, _) =>
                {
                    var value = box.IsChecked == true;
                    if (!FlushEdits(clearFocus: false) || !Commit(s => DailyTrackerLogic.SetChecked(s, _year, _month, personId, activityId, selectedDay, value, DateOnly.FromDateTime(DateTime.Today))))
                        box.IsChecked = DailyTrackerLogic.Activity(_store.State, _year, _month, personId, activityId).CheckedDays.Contains(selectedDay);
                };
                _trackerChecks.Add((personId, activityId, day, box)); Grid.SetColumn(box, i + 1); row.Children.Add(box);
            }
            daysPanel.Children.Add(new Border { Background = Ui.Brush(day % 2 == 0 ? "#1E2836" : "#1B2330"), Padding = new Thickness(14, 0, 14, 0), Child = row });
        }
        root.Children.Add(new ScrollViewer { Content = daysPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        PageContent.Content = root; UpdateTrackerSummary();
    }

    private static Grid ActivitySetupColumns()
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) }); return grid;
    }

    private void RemoveTrackerActivity(Guid personId, Guid activityId)
    {
        if (!FlushEdits()) return;
        var person = DailyTrackerLogic.Person(_store.State, _year, _month, personId);
        var activity = person.Activities.Single(a => a.Id == activityId);
        var title = string.IsNullOrWhiteSpace(activity.Title) ? "Untitled activity" : activity.Title;
        var name = string.IsNullOrWhiteSpace(person.Name) ? "this person" : person.Name;
        var period = new DateTime(_year, _month, 1).ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en-GB"));
        var dialog = new Window
        {
            Owner = this, Title = "Remove activity?", Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        dialog.SetResourceReference(BackgroundProperty, "CanvasBrush"); dialog.SetResourceReference(ForegroundProperty, "TextBrush");
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Ui.Text($"Remove “{title}” for {name}?", 20, bold: true));
        var explanation = Ui.Text($"This permanently deletes its {activity.CheckedDays.Count} completed {(activity.CheckedDays.Count == 1 ? "day" : "days")}, monthly target, and achievement for {period}. Other activities and months are kept.", 13, Ui.Muted);
        explanation.Margin = new Thickness(0, 14, 0, 0); panel.Children.Add(explanation);
        if (person.Activities.Count == 1)
        {
            var hint = Ui.Text("An empty activity field will remain so you can start a new activity.", 12, Ui.Muted);
            hint.Margin = new Thickness(0, 10, 0, 0); panel.Children.Add(hint);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = Ui.Button("Cancel", (_, _) => dialog.DialogResult = false); cancel.IsCancel = true; cancel.IsDefault = true;
        var confirm = Ui.Button("Remove activity", (_, _) => dialog.DialogResult = true); confirm.Foreground = Ui.Red; confirm.Margin = new Thickness(0);
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); panel.Children.Add(buttons); dialog.Content = panel;
        if (dialog.ShowDialog() == true && Commit(s => DailyTrackerLogic.RemoveActivity(s, _year, _month, personId, activityId))) BuildTracker();
    }

    private static TextBlock TrackerHeader() => new()
    {
        FontSize = 11, Foreground = Ui.Green, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(4, 0, 4, 0)
    };

    private static Grid TrackerColumns(int activities)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        for (var i = 0; i < activities; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    private TextBox TrackerTextInput(string text, string label, int maxLength, Func<string, string?> validate, Func<string, bool> save)
    {
        var box = new TextBox { Text = text, Tag = text, MaxLength = maxLength, ToolTip = label };
        AutomationProperties.SetName(box, label);
        var input = new TrackerInput(box, validate, save); _trackerInputs.Add(input);
        box.LostKeyboardFocus += (_, _) => SaveTrackerInput(input);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); e.Handled = true; } };
        return box;
    }

    private bool SaveTrackerInput(TrackerInput input)
    {
        var box = input.Box; var value = box.Text.Trim();
        var error = input.Validate(value);
        if (error != null)
        {
            box.BorderBrush = Ui.Red; box.ToolTip = error; SaveStatus.Text = error; SaveStatus.Foreground = Ui.Red; return false;
        }
        var corrected = box.BorderBrush == Ui.Red;
        box.ClearValue(Control.BorderBrushProperty); box.ToolTip = AutomationProperties.GetName(box);
        if (corrected && value == (string)box.Tag)
        { SaveStatus.Text = "✓ Tracker setup is valid. Your saved entries are kept locally."; SaveStatus.Foreground = Ui.Green; }
        if (value != (string)box.Tag && !input.Save(value)) { box.Text = (string)box.Tag; return false; }
        box.Tag = value; box.Text = value; return true;
    }

    private bool FlushTrackerInputs()
    {
        var valid = true;
        foreach (var input in _trackerInputs) if (!SaveTrackerInput(input)) valid = false;
        return valid;
    }

    private void UpdateTrackerSummary()
    {
        foreach (var person in Current.TrackerPeople)
        {
            if (_trackerPeopleHeaders.TryGetValue(person.Id, out var personHeader))
            { personHeader.Text = string.IsNullOrWhiteSpace(person.Name) ? "Enter name above" : person.Name; personHeader.ToolTip = personHeader.Text; }
            foreach (var activity in person.Activities)
            {
                if (!_trackerSummaries.TryGetValue((person.Id, activity.Id), out var ui)) continue;
                var goal = DailyTrackerLogic.TargetGoal(_store.State, Current, person.Id, activity.Id);
                ui.Header.Text = activity.Configured ? activity.Title : "Enter activity above"; ui.Header.ToolTip = ui.Header.Text;
                ui.Progress.Text = goal == null ? $"{activity.CheckedDays.Count} {(activity.CheckedDays.Count == 1 ? "day" : "days")} completed · no target" :
                    $"{activity.CheckedDays.Count} / {goal.Target} {(goal.Target == 1 ? "day" : "days")}" + (activity.CheckedDays.Count >= goal.Target ? " · Achieved ✦" : "");
                ui.Bar.Value = goal == null ? 0 : Math.Min(100, 100d * activity.CheckedDays.Count / goal.Target);
                ui.Target.IsEnabled = !string.IsNullOrWhiteSpace(person.Name) && activity.Configured;
            }
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var (personId, activityId, day, box) in _trackerChecks)
        {
            var person = Current.TrackerPeople.Single(p => p.Id == personId);
            var activity = person.Activities.SingleOrDefault(a => a.Id == activityId);
            if (activity == null) continue;
            var date = new DateOnly(_year, _month, day);
            box.IsChecked = activity.CheckedDays.Contains(day);
            box.IsEnabled = !string.IsNullOrWhiteSpace(person.Name) && activity.Configured && date <= today;
            var activityNumber = person.Activities.IndexOf(activity) + 1;
            AutomationProperties.SetName(box, $"{person.Name} · {activity.Title} · activity {activityNumber} · {date:yyyy-MM-dd}");
            box.ToolTip = date > today ? "Future day" : !box.IsEnabled ? "Enter name and activity first" : $"{person.Name} · {activity.Title} · {date:dd MMM yyyy}";
        }
    }
}
