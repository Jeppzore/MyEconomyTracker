using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

internal static class MultipleActivitiesChecks
{
    public static void Run(Action<bool, string> check, Action<Action, string> reject, string root)
    {
        var store = new TrackerStore(Path.Combine(root, "MultipleActivities"));
        var today = new DateOnly(2024, 1, 15);
        store.Commit(s =>
        {
            DailyTrackerLogic.Initialize(s, 2024, 1); DailyTrackerLogic.AddPerson(s, 2024, 1);
            for (var i = 0; i < 2; i++)
            {
                var person = s.GetMonth(2024, 1).TrackerPeople[i];
                DailyTrackerLogic.UpdatePerson(s, 2024, 1, person.Id, i == 0 ? "Alex" : "Sam");
                DailyTrackerLogic.AddActivity(s, 2024, 1, person.Id); DailyTrackerLogic.AddActivity(s, 2024, 1, person.Id);
                for (var j = 0; j < 3; j++) DailyTrackerLogic.UpdateActivity(s, 2024, 1, person.Id, person.Activities[j].Id, $"Activity {j + 1}");
            }
        });
        var people = store.State.GetMonth(2024, 1).TrackerPeople;
        var alex = people[0].Id; var sam = people[1].Id;
        var alexActivities = people[0].Activities.Select(a => a.Id).ToArray();
        var samActivities = people[1].Activities.Select(a => a.Id).ToArray();
        check(people.Count == 2 && people.All(p => p.Activities.Count == 3), "Two people can each configure three activities");
        foreach (var id in new[] { alex, sam }) reject(() => store.Commit(s => DailyTrackerLogic.AddActivity(s, 2024, 1, id)), "A fourth activity is rejected for " + id);
        reject(() => store.Commit(s => DailyTrackerLogic.Person(s, 2024, 1, alex).Activities.Add(new TrackerActivity())), "Stored data cannot bypass the three-activity limit");
        reject(() => store.Commit(s => DailyTrackerLogic.Person(s, 2024, 1, alex).Activities[1].Id = alexActivities[0]), "Duplicate activity identities within a person are rejected");
        store.Commit(s =>
        {
            DailyTrackerLogic.SetTarget(s, 2024, 1, alex, alexActivities[0], 2);
            DailyTrackerLogic.SetTarget(s, 2024, 1, alex, alexActivities[1], 1);
            DailyTrackerLogic.SetTarget(s, 2024, 1, sam, samActivities[0], 2);
            DailyTrackerLogic.SetTarget(s, 2024, 1, sam, samActivities[2], 31);
            foreach (var id in alexActivities) DailyTrackerLogic.SetChecked(s, 2024, 1, alex, id, 1, true, today);
            DailyTrackerLogic.SetChecked(s, 2024, 1, alex, alexActivities[0], 2, true, today);
            foreach (var id in samActivities.Take(2)) DailyTrackerLogic.SetChecked(s, 2024, 1, sam, id, 1, true, today);
        });
        var month = store.State.GetMonth(2024, 1);
        var firstGoal = DailyTrackerLogic.TargetGoal(store.State, month, alex, alexActivities[0])!;
        var secondGoal = DailyTrackerLogic.TargetGoal(store.State, month, alex, alexActivities[1])!;
        check(month.TrackerPeople.SelectMany(p => p.Activities).Select(a => a.CheckedDays.Count).SequenceEqual([2, 1, 1, 1, 1, 0]) &&
            store.State.Goals.Count == 4 && store.State.Achievements.Select(a => a.GoalId).ToHashSet().SetEquals([firstGoal.Id, secondGoal.Id]),
            "All six activities keep separate ticks and optional goals, and award only their own targets");
        var secondEarned = store.State.Achievements.Single(a => a.GoalId == secondGoal.Id).AchievedAt;
        store.Commit(s => DailyTrackerLogic.SetChecked(s, 2024, 1, alex, alexActivities[0], 2, false, today));
        check(store.State.Achievements.Count == 1 && store.State.Achievements.Single().GoalId == secondGoal.Id && store.State.Achievements.Single().AchievedAt == secondEarned,
            "Correcting one activity revokes only its own achievement");
        store.Commit(s =>
        {
            DailyTrackerLogic.UpdatePerson(s, 2024, 1, alex, "Alex renamed");
            DailyTrackerLogic.UpdateActivity(s, 2024, 1, alex, alexActivities[0], "Exercise");
            DailyTrackerLogic.UpdateActivity(s, 2024, 1, alex, alexActivities[2], "Activity 2");
        });
        check(DailyTrackerLogic.Person(store.State, 2024, 1, alex).Activities.Select(a => a.Id).SequenceEqual(alexActivities) &&
            store.State.Goals.Single(g => g.Id == firstGoal.Id).Title == "Exercise" &&
            DailyTrackerLogic.Activity(store.State, 2024, 1, alex, alexActivities[1]).CheckedDays.SetEquals([1]) &&
            DailyTrackerLogic.Activity(store.State, 2024, 1, alex, alexActivities[2]).CheckedDays.SetEquals([1]),
            "Person/activity renames and duplicate titles preserve distinct activity identities and progress");
        reject(() => store.Commit(s => DailyTrackerLogic.SetChecked(s, 2024, 1, sam, alexActivities[0], 1, true, today)), "An activity cannot be changed through another person");
        reject(() => store.Commit(s => s.Goals.Single(g => g.Id == firstGoal.Id).TrackerActivityId = samActivities[0]), "A target cannot reference another person’s activity");
        reject(() => store.Commit(s => s.Goals.Add(new Goal { Kind = GoalKind.MonthlyTracker, Title = "Duplicate", Target = 1, Year = 2024, Month = 1, TrackerPersonId = alex, TrackerActivityId = alexActivities[0] })), "An activity cannot have duplicate monthly targets");
        store.Commit(s => DailyTrackerLogic.SetTarget(s, 2024, 1, alex, alexActivities[0], 1));
        store.Commit(s => DailyTrackerLogic.SetTarget(s, 2024, 1, alex, alexActivities[1], null));
        check(store.State.Goals.All(g => g.Id != secondGoal.Id) && store.State.Achievements.Count == 1 && store.State.Achievements.Single().GoalId == firstGoal.Id &&
            DailyTrackerLogic.Activity(store.State, 2024, 1, alex, alexActivities[1]).CheckedDays.SetEquals([1]),
            "Clearing an activity target leaves its ticks and all other activity goals intact");
        store.Commit(s => DailyTrackerLogic.Initialize(s, 2024, 2));
        var february = store.State.GetMonth(2024, 2);
        check(february.TrackerPeople.All(p => p.Activities.Count == 3) && february.TrackerPeople[0].Name == "Alex renamed" &&
            february.TrackerPeople.SelectMany(p => p.Activities).All(a => a.CheckedDays.Count == 0 && !alexActivities.Contains(a.Id) && !samActivities.Contains(a.Id)) &&
            DailyTrackerLogic.TargetGoal(store.State, february, february.TrackerPeople[1].Id, february.TrackerPeople[1].Activities[2].Id)!.Target == 29 &&
            DailyTrackerLogic.TargetGoal(store.State, february, february.TrackerPeople[0].Id, february.TrackerPeople[0].Activities[1].Id) == null,
            "Monthly copying preserves all six titles and optional targets, caps each target, and starts fresh activity identities and ticks");
        store.Commit(s => DailyTrackerLogic.UpdateActivity(s, 2024, 1, alex, alexActivities[0], "January only"));
        check(store.State.GetMonth(2024, 2).TrackerPeople[0].Activities[0].Title == "Exercise", "Activity edits do not rewrite another month’s snapshot");
        var backup = Path.Combine(root, "multiple-activities.metbackup"); store.Backup(backup);
        var restored = new TrackerStore(Path.Combine(root, "MultipleRestore")); restored.Restore(backup);
        check(JsonSerializer.Serialize(restored.State) == JsonSerializer.Serialize(store.State) &&
            JsonSerializer.Serialize(new TrackerStore(restored.DataDirectory).State) == JsonSerializer.Serialize(store.State),
            "Six-activity setup, ticks, goals, monthly history, and award dates survive backup/restore and restart");

        CheckVersionTwoMigration(check, root);
    }

    private static void CheckVersionTwoMigration(Action<bool, string> check, string root)
    {
        var data = Path.Combine(root, "VersionTwo"); var source = new TrackerStore(data);
        source.Commit(s =>
        {
            DailyTrackerLogic.Initialize(s, 2024, 1);
            var person = s.GetMonth(2024, 1).TrackerPeople[0]; var activity = person.Activities[0];
            DailyTrackerLogic.UpdatePerson(s, 2024, 1, person.Id, "Original person");
            DailyTrackerLogic.UpdateActivity(s, 2024, 1, person.Id, activity.Id, "Original activity");
            DailyTrackerLogic.SetTarget(s, 2024, 1, person.Id, activity.Id, 2);
            DailyTrackerLogic.SetChecked(s, 2024, 1, person.Id, activity.Id, 1, true, new DateOnly(2024, 1, 15));
            DailyTrackerLogic.SetChecked(s, 2024, 1, person.Id, activity.Id, 2, true, new DateOnly(2024, 1, 15));
        });
        var originalPerson = source.State.Months.Single().TrackerPeople.Single().Id;
        var originalGoal = source.State.Goals.Single().Id; var earned = source.State.Achievements.Single().AchievedAt;
        var payload = JsonSerializer.SerializeToNode(source.State, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
        payload["Version"] = 2;
        var personNode = payload["Months"]![0]!["TrackerPeople"]![0]!.AsObject();
        var activityNode = personNode["Activities"]![0]!;
        personNode["ActivityTitle"] = activityNode["Title"]!.DeepClone(); personNode["CheckedDays"] = activityNode["CheckedDays"]!.DeepClone(); personNode.Remove("Activities");
        payload["Goals"]![0]!.AsObject().Remove("TrackerActivityId");
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(data, "tracker.db")};Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "UPDATE tracker SET version=2,payload=$payload"; command.Parameters.AddWithValue("$payload", payload.ToJsonString()); command.ExecuteNonQuery();
        }
        File.WriteAllText(Path.Combine(data, "manifest.json"), "{\"format\":2}");
        var backup = Path.Combine(root, "version-two.metbackup"); ZipFile.CreateFromDirectory(data, backup);
        var migrated = new TrackerStore(data); var person = migrated.State.Months.Single().TrackerPeople.Single();
        check(migrated.State.Version == 3 && person.Id == originalPerson && person.Name == "Original person" && person.Activities.Count == 1 &&
            person.Activities[0].Title == "Original activity" && person.Activities[0].CheckedDays.SetEquals([1, 2]) &&
            migrated.State.Goals.Single().Id == originalGoal && migrated.State.Goals.Single().TrackerActivityId == person.Activities[0].Id && migrated.State.Goals.Single().Target == 2 &&
            migrated.State.Achievements.Single().AchievedAt == earned,
            "Version 2 data migrates its original activity with ticks, goal identity, target, and earned date intact");
        check(new TrackerStore(data).State.Months.Single().TrackerPeople.Single().Activities[0].Id == person.Activities[0].Id, "Repeated reads of unsaved v2 migration keep a stable activity identity");
        migrated.Commit(s => DailyTrackerLogic.AddActivity(s, 2024, 1, originalPerson));
        check(new TrackerStore(data).State.Months.Single().TrackerPeople.Single().Activities.Count == 2 && migrated.State.Achievements.Single().AchievedAt == earned,
            "An upgraded person can add activities and persist format 3 without losing their achievement");
        var restored = new TrackerStore(Path.Combine(root, "VersionTwoRestore")); restored.Restore(backup);
        check(restored.State.Version == 3 && restored.State.Months.Single().TrackerPeople.Single().Activities.Single().CheckedDays.SetEquals([1, 2]) &&
            restored.State.Goals.Single().Id == originalGoal && restored.State.Achievements.Single().AchievedAt == earned,
            "Version 2 backups restore their original activity and achievement into format 3");
    }
}
