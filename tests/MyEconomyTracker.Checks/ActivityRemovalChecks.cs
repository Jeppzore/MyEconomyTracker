using System.Text.Json;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

internal static class ActivityRemovalChecks
{
    public static void Run(Action<bool, string> check, Action<Action, string> reject, string root)
    {
        var store = new TrackerStore(Path.Combine(root, "ActivityRemoval"));
        var today = new DateOnly(2024, 3, 15);
        store.Commit(s =>
        {
            DailyTrackerLogic.Initialize(s, 2024, 1); DailyTrackerLogic.AddPerson(s, 2024, 1);
            foreach (var person in s.GetMonth(2024, 1).TrackerPeople)
            {
                DailyTrackerLogic.UpdatePerson(s, 2024, 1, person.Id, "Person " + (s.GetMonth(2024, 1).TrackerPeople.IndexOf(person) + 1));
                DailyTrackerLogic.AddActivity(s, 2024, 1, person.Id); DailyTrackerLogic.AddActivity(s, 2024, 1, person.Id);
                foreach (var activity in person.Activities)
                {
                    DailyTrackerLogic.UpdateActivity(s, 2024, 1, person.Id, activity.Id, "Same title");
                    DailyTrackerLogic.SetTarget(s, 2024, 1, person.Id, activity.Id, 1);
                    DailyTrackerLogic.SetChecked(s, 2024, 1, person.Id, activity.Id, 1, true, today);
                }
            }
            DailyTrackerLogic.Initialize(s, 2024, 2);
            var februaryPerson = s.GetMonth(2024, 2).TrackerPeople[0];
            DailyTrackerLogic.SetChecked(s, 2024, 2, februaryPerson.Id, februaryPerson.Activities[0].Id, 1, true, today);
            s.Goals.Add(new Goal { Title = "Financial goal", Kind = GoalKind.MonthlySaving, Target = 100, Year = 2024, Month = 1 });
            s.GetMonth(2024, 1).Categories.Single(c => c.Category == Category.Savings).Entries[0].Amount = 100;
        });
        var january = store.State.GetMonth(2024, 1);
        var personId = january.TrackerPeople[0].Id; var otherPersonId = january.TrackerPeople[1].Id;
        var activityId = january.TrackerPeople[0].Activities[0].Id;
        var goal = DailyTrackerLogic.TargetGoal(store.State, january, personId, activityId)!;
        var otherActivities = JsonSerializer.Serialize(january.TrackerPeople[0].Activities.Skip(1));
        var otherPerson = JsonSerializer.Serialize(january.TrackerPeople[1]);
        var otherMonth = JsonSerializer.Serialize(store.State.GetMonth(2024, 2));
        var otherGoals = JsonSerializer.Serialize(store.State.Goals.Where(g => g.Id != goal.Id));
        var otherAwards = JsonSerializer.Serialize(store.State.Achievements.Where(a => a.GoalId != goal.Id));
        store.Commit(s => DailyTrackerLogic.RemoveActivity(s, 2024, 1, personId, activityId));
        check(DailyTrackerLogic.Person(store.State, 2024, 1, personId).Activities.Count == 2 &&
            DailyTrackerLogic.Person(store.State, 2024, 1, personId).Activities.All(a => a.Id != activityId) &&
            store.State.Goals.All(g => g.Id != goal.Id) && store.State.Achievements.All(a => a.GoalId != goal.Id),
            "Removing an activity deletes its ticks, target goal, and earned achievement together");
        check(JsonSerializer.Serialize(DailyTrackerLogic.Person(store.State, 2024, 1, personId).Activities) == otherActivities &&
            JsonSerializer.Serialize(DailyTrackerLogic.Person(store.State, 2024, 1, otherPersonId)) == otherPerson &&
            JsonSerializer.Serialize(store.State.GetMonth(2024, 2)) == otherMonth &&
            JsonSerializer.Serialize(store.State.Goals) == otherGoals && JsonSerializer.Serialize(store.State.Achievements) == otherAwards,
            "Activity removal preserves same-title siblings, the other person, financial goals, other months, and their award dates");
        store.Commit(s => DailyTrackerLogic.AddActivity(s, 2024, 1, personId));
        var replacement = DailyTrackerLogic.Person(store.State, 2024, 1, personId).Activities.Last();
        check(replacement.Id != activityId && replacement.Title == "" && replacement.CheckedDays.Count == 0 &&
            DailyTrackerLogic.TargetGoal(store.State, store.State.GetMonth(2024, 1), personId, replacement.Id) == null,
            "Removing an activity frees a slot for a fresh activity without resurrecting deleted data");
        var beforeInvalid = JsonSerializer.Serialize(store.State);
        reject(() => store.Commit(s => DailyTrackerLogic.RemoveActivity(s, 2024, 1, otherPersonId, replacement.Id)), "An activity cannot be removed through another person");
        reject(() => store.Commit(s => DailyTrackerLogic.RemoveActivity(s, 2024, 1, personId, Guid.NewGuid())), "Unknown activity removal is rejected");
        reject(() => store.Commit(s => { DailyTrackerLogic.RemoveActivity(s, 2024, 1, personId, replacement.Id); throw new IOException("Simulated interrupted change"); }),
            "An interrupted activity removal is rolled back");
        check(JsonSerializer.Serialize(store.State) == beforeInvalid && JsonSerializer.Serialize(new TrackerStore(store.DataDirectory).State) == beforeInvalid,
            "Rejected or interrupted removal leaves both memory and disk intact");
        store.Commit(s => DailyTrackerLogic.RemoveActivity(s, 2024, 1, personId, replacement.Id));
        check(DailyTrackerLogic.Person(store.State, 2024, 1, personId).Activities.Count == 2, "Untargeted blank activities can also be removed");
        var removedIds = DailyTrackerLogic.Person(store.State, 2024, 1, otherPersonId).Activities.Select(a => a.Id).ToArray();
        store.Commit(s => { foreach (var id in removedIds) DailyTrackerLogic.RemoveActivity(s, 2024, 1, otherPersonId, id); });
        var emptied = DailyTrackerLogic.Person(store.State, 2024, 1, otherPersonId);
        check(emptied.Name == "Person 2" && emptied.Activities.Count == 1 && !removedIds.Contains(emptied.Activities[0].Id) &&
            emptied.Activities[0].Title == "" && emptied.Activities[0].CheckedDays.Count == 0 &&
            !store.State.Goals.Any(g => g.Year == 2024 && g.Month == 1 && g.TrackerPersonId == otherPersonId),
            "Removing the last activity preserves the name and leaves a new empty editor without goals or ticks");
        var backup = Path.Combine(root, "activity-removal.metbackup"); store.Backup(backup);
        var restored = new TrackerStore(Path.Combine(root, "ActivityRemovalRestore")); restored.Restore(backup);
        check(JsonSerializer.Serialize(restored.State) == JsonSerializer.Serialize(store.State) &&
            JsonSerializer.Serialize(new TrackerStore(restored.DataDirectory).State) == JsonSerializer.Serialize(store.State),
            "Activity deletions and remaining history survive backup, restore, and restart");

        var history = new TrackerState(); DailyTrackerLogic.Initialize(history, 2024, 1);
        var originalPerson = history.GetMonth(2024, 1).TrackerPeople[0];
        DailyTrackerLogic.UpdatePerson(history, 2024, 1, originalPerson.Id, "Solo");
        DailyTrackerLogic.UpdateActivity(history, 2024, 1, originalPerson.Id, originalPerson.Activities[0].Id, "Old activity");
        DailyTrackerLogic.SetTarget(history, 2024, 1, originalPerson.Id, originalPerson.Activities[0].Id, 1);
        DailyTrackerLogic.SetChecked(history, 2024, 1, originalPerson.Id, originalPerson.Activities[0].Id, 1, true, today);
        DailyTrackerLogic.Initialize(history, 2024, 2);
        var latestPerson = history.GetMonth(2024, 2).TrackerPeople[0];
        DailyTrackerLogic.RemoveActivity(history, 2024, 2, latestPerson.Id, latestPerson.Activities[0].Id);
        DailyTrackerLogic.Initialize(history, 2024, 3); BudgetLogic.Validate(history);
        var copied = history.GetMonth(2024, 3).TrackerPeople[0];
        check(copied.Name == "Solo" && copied.Activities.Count == 1 && copied.Activities[0].Title == "" &&
            !history.Goals.Any(g => g.Year == 2024 && g.Month == 3) && originalPerson.Activities[0].CheckedDays.Contains(1),
            "Rollover after removing all activities keeps the name without reviving an older month’s deleted activity");
    }
}
