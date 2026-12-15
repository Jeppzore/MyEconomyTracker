using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

internal static class DailyTrackerChecks
{
    private static TrackerActivity FirstActivity(TrackerState state, int year, int month, Guid personId) => DailyTrackerLogic.Person(state, year, month, personId).Activities[0];
    private static void SetUp(TrackerState state, int year, int month, Guid personId, string name, string title)
    {
        DailyTrackerLogic.UpdatePerson(state, year, month, personId, name);
        DailyTrackerLogic.UpdateActivity(state, year, month, personId, FirstActivity(state, year, month, personId).Id, title);
    }
    private static Goal? FirstGoal(TrackerState state, BudgetMonth month, Guid personId) => DailyTrackerLogic.TargetGoal(state, month, personId, FirstActivity(state, month.Year, month.Month, personId).Id);
    private static void FirstTarget(TrackerState state, int year, int month, Guid personId, int? target) => DailyTrackerLogic.SetTarget(state, year, month, personId, FirstActivity(state, year, month, personId).Id, target);
    private static void FirstCheck(TrackerState state, int year, int month, Guid personId, int day, bool value, DateOnly today) => DailyTrackerLogic.SetChecked(state, year, month, personId, FirstActivity(state, year, month, personId).Id, day, value, today);

    public static void Run(Action<bool, string> check, Action<Action, string> reject, string root)
    {
        var store = new TrackerStore(Path.Combine(root, "Daily"));
        var today = new DateOnly(2024, 1, 15);
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 1));
        var alice = store.State.GetMonth(2024, 1).TrackerPeople.Single().Id;
        store.Commit(s =>
        {
            SetUp(s, 2024, 1, alice, "Alex", "Exercise");
            FirstTarget(s, 2024, 1, alice, 2);
            DailyTrackerLogic.AddPerson(s, 2024, 1);
        });
        var bob = store.State.GetMonth(2024, 1).TrackerPeople[1].Id;
        store.Commit(s =>
        {
            SetUp(s, 2024, 1, bob, "Sam", "Reading");
            FirstTarget(s, 2024, 1, bob, 15);
            FirstCheck(s, 2024, 1, alice, 1, true, today);
            FirstCheck(s, 2024, 1, alice, 2, true, today);
            FirstCheck(s, 2024, 1, bob, 1, true, today);
        });
        var goal = FirstGoal(store.State, store.State.GetMonth(2024, 1), alice)!;
        check(BudgetLogic.Progress(store.State, goal) == 2 && store.State.Achievements.Count == 1 && !store.State.GetMonth(2024, 1).Complete,
            "People have independent daily progress; Tracker award needs no financial month completion");
        var earned = store.State.Achievements.Single().AchievedAt;
        store.Commit(s => SetUp(s, 2024, 1, alice, "Alex renamed", "Workouts"));
        check(store.State.Goals.Single(g => g.Id == goal.Id).Title == "Workouts" && store.State.Achievements.Single().AchievedAt == earned &&
            DailyTrackerLogic.Person(store.State, 2024, 1, alice).Activities[0].CheckedDays.SetEquals([1, 2]), "Renaming preserves ticks, goal identity, and earned date");
        store.Commit(s => FirstCheck(s, 2024, 1, alice, 2, false, today));
        check(store.State.Achievements.Count == 0, "Unticking below the daily target immediately revokes the achievement");
        store.Commit(s => FirstCheck(s, 2024, 1, alice, 2, true, today));
        check(store.State.Achievements.Single().AchievedAt >= earned, "Reaching the daily target again restores one dated award");
        store.Commit(s => FirstCheck(s, 2024, 1, alice, 15, true, today));
        check(DailyTrackerLogic.Person(store.State, 2024, 1, alice).Activities[0].CheckedDays.Contains(15), "Today can be ticked");
        reject(() => store.Commit(s => FirstCheck(s, 2024, 1, alice, 16, true, today)), "Future dates cannot be ticked");
        reject(() => store.Commit(s => FirstCheck(s, 2024, 1, alice, 16, false, today)), "Future dates cannot be unticked");
        reject(() => store.Commit(s => DailyTrackerLogic.AddPerson(s, 2024, 1)), "A third tracking person is rejected");
        foreach (var target in new[] { 0, -1, 32 })
            reject(() => store.Commit(s => FirstTarget(s, 2024, 1, alice, target)), "Out-of-range daily target rejected: " + target);
        reject(() => store.Commit(s => s.Goals.Add(new Goal { Kind = GoalKind.MonthlyTracker, Title = "Broken link", Year = 2024, Month = 1, Target = 1, TrackerPersonId = Guid.NewGuid() })), "Tracker goal must reference a person in its own month");
        reject(() => store.Commit(s => s.Goals.Add(new Goal { Kind = GoalKind.MonthlyTracker, Title = "Duplicate", Year = 2024, Month = 1, Target = 1, TrackerPersonId = alice, TrackerActivityId = FirstActivity(s, 2024, 1, alice).Id })), "Only one target per activity per month");
        store.Commit(s => FirstTarget(s, 2024, 1, alice, 31));
        store.Commit(s => { s.GetMonth(2024, 2); s.GetMonth(2024, 3); });
        check(!store.State.GetMonth(2024, 2).TrackerInitialized && store.State.GetMonth(2024, 2).TrackerPeople.Count == 0, "Budget navigation does not initialize monthly tracking");
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 4));
        var april = store.State.GetMonth(2024, 4);
        check(april.TrackerPeople.Count == 2 && april.TrackerPeople[0].Name == "Alex renamed" && april.TrackerPeople[0].Activities[0].Title == "Workouts" &&
            april.TrackerPeople.All(p => p.Activities[0].CheckedDays.Count == 0 && p.Id != alice && p.Id != bob) &&
            FirstGoal(store.State, april, april.TrackerPeople[0].Id)!.Target == 30,
            "Skipped months copy the latest configured setup with new identities, capped targets, and empty ticks");
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 2));
        var february = store.State.GetMonth(2024, 2);
        check(FirstGoal(store.State, february, february.TrackerPeople[0].Id)!.Target == 29, "Leap-year rollover caps a 31-day target at 29");
        store.Commit(s => SetUp(s, 2024, 1, alice, "January only", "January activity"));
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 4));
        check(store.State.GetMonth(2024, 4).TrackerPeople[0].Name == "Alex renamed", "Initializing again and editing earlier months do not overwrite monthly snapshots");
        foreach (var (year, month, days) in new[] { (2023, 2, 28), (2024, 2, 29), (2024, 4, 30), (2024, 1, 31) })
        {
            var sample = new TrackerState(); DailyTrackerLogic.Initialize(sample, year, month);
            var person = sample.GetMonth(year, month).TrackerPeople[0];
            SetUp(sample, year, month, person.Id, "Person", "Activity");
            FirstTarget(sample, year, month, person.Id, days);
            FirstCheck(sample, year, month, person.Id, days, true, new DateOnly(2025, 1, 1));
            BudgetLogic.Validate(sample);
            check(person.Activities[0].CheckedDays.Contains(days), $"Last valid date works in a {days}-day month");
            reject(() => FirstCheck(sample, year, month, person.Id, days + 1, true, new DateOnly(2025, 1, 1)), $"Nonexistent date rejected in a {days}-day month");
        }
        store.Commit(s => FirstTarget(s, 2024, 1, alice, 2));
        var backup = Path.Combine(root, "daily.metbackup"); store.Backup(backup);
        var restored = new TrackerStore(Path.Combine(root, "DailyRestore")); restored.Restore(backup);
        check(JsonSerializer.Serialize(restored.State) == JsonSerializer.Serialize(store.State) &&
            new TrackerStore(restored.DataDirectory).State.Achievements.Single().GoalId == goal.Id,
            "Daily setup, targets, dates, identities, and achievements survive restart and backup/restore");
        store.Commit(s => FirstTarget(s, 2024, 1, alice, null));
        check(store.State.Goals.All(g => g.Id != goal.Id) && store.State.Achievements.Count == 0 &&
            DailyTrackerLogic.Person(store.State, 2024, 1, alice).Activities[0].CheckedDays.Count == 3, "Clearing a target removes its goal and award but keeps ticks");
        store.Commit(s => FirstTarget(s, 2024, 1, bob, null));
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 5));
        check(FirstGoal(store.State, store.State.GetMonth(2024, 5), store.State.GetMonth(2024, 5).TrackerPeople[1].Id) != null,
            "Copying uses the latest earlier month, independently of edits to older targets");
        var noTarget = new TrackerState(); DailyTrackerLogic.Initialize(noTarget, 2024, 6);
        var solo = noTarget.GetMonth(2024, 6).TrackerPeople.Single();
        SetUp(noTarget, 2024, 6, solo.Id, "Solo", "Reading");
        FirstCheck(noTarget, 2024, 6, solo.Id, 1, true, new DateOnly(2025, 1, 1));
        DailyTrackerLogic.Initialize(noTarget, 2024, 7);
        check(noTarget.GetMonth(2024, 7).TrackerPeople.Single().Name == "Solo" && noTarget.GetMonth(2024, 7).TrackerPeople.Single().Activities[0].CheckedDays.Count == 0 && noTarget.Goals.Count == 0,
            "One-person tracking without a target rolls over without creating a goal");

        // Build a real v1 database/backup without any newly introduced JSON members.
        var legacyData = Path.Combine(root, "Legacy"); var legacy = new TrackerStore(legacyData);
        legacy.Commit(s =>
        {
            s.GetMonth(2020, 6).Incomes[0] = 123456;
            s.Goals.Add(new Goal { Kind = GoalKind.MonthlySaving, Title = "Original saving goal", Year = 2020, Month = 6, Target = 100000 });
        });
        var payload = JsonSerializer.SerializeToNode(legacy.State, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
        payload["Version"] = 1;
        foreach (var item in payload["Months"]!.AsArray())
        { item!.AsObject().Remove("TrackerInitialized"); item.AsObject().Remove("TrackerPeople"); }
        foreach (var item in payload["Goals"]!.AsArray()) { item!.AsObject().Remove("TrackerPersonId"); item.AsObject().Remove("TrackerActivityId"); }
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(legacyData, "tracker.db")};Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "UPDATE tracker SET version=1,payload=$payload"; command.Parameters.AddWithValue("$payload", payload.ToJsonString()); command.ExecuteNonQuery();
        }
        File.WriteAllText(Path.Combine(legacyData, "manifest.json"), "{\"format\":1}");
        var legacyBackup = Path.Combine(root, "legacy.metbackup"); ZipFile.CreateFromDirectory(legacyData, legacyBackup);
        var upgraded = new TrackerStore(legacyData);
        check(upgraded.State.Version == 3 && upgraded.State.Months.Single().Income == 123456 && !upgraded.State.Months.Single().TrackerInitialized && upgraded.State.Goals.Single().Target == 100000,
            "Existing v1 databases load with financial data intact and no initialized Tracker");
        upgraded.Commit(s => DailyTrackerLogic.Initialize(s, 2020, 6));
        check(new TrackerStore(legacyData).State.Months.Single().TrackerPeople.Count == 1, "First save persists the upgraded format");
        restored.Restore(legacyBackup);
        check(restored.State.Version == 3 && restored.State.Months.Single().Income == 123456 && restored.State.Months.Single().TrackerPeople.Count == 0,
            "Existing v1 backups restore with empty daily tracking defaults");
    }
}

