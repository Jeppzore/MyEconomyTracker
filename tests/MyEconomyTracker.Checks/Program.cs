using System.IO.Compression;
using Microsoft.Data.Sqlite;
using MyEconomyTracker.Core;
using MyEconomyTracker.Storage;

var checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); checks++; }
void Reject(Action action, string name)
{
    try { action(); } catch { Check(true, name); return; }
    throw new Exception("FAILED: expected rejection: " + name);
}
var root = Path.Combine(Path.GetTempPath(), "MyEconomyTracker-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Check(Money.TryParse("1 234,56", out var ore) && ore == 123456, "Swedish separators preserve exact öre");
    Check(Money.TryParse("1234.56", out ore) && ore == 123456, "Decimal point accepted");
    Check(Money.TryParse("", out ore) && ore == 0, "Empty amount is zero");
    foreach (var bad in new[] { "-1", "12,345", "hello", "1e4", "1,234.56", "1000000001" }) Check(!Money.TryParse(bad, out _), "Reject invalid amount " + bad);
    Check(BudgetLogic.Status(10000, 7999) == BalanceStatus.Healthy && BudgetLogic.Status(10000, 8000) == BalanceStatus.Caution && BudgetLogic.Status(10000, 10000) == BalanceStatus.Caution && BudgetLogic.Status(10000, 10001) == BalanceStatus.Over, "20%, zero remaining, and overspending boundaries");
    Check(BudgetLogic.Status(0, 0) == BalanceStatus.Neutral && BudgetLogic.Status(0, 1) == BalanceStatus.Over, "Zero budget states");

    var history = new TrackerState();
    var copySource = history.GetMonth(2026, 12);
    var january = history.GetMonth(2027, 1);
    january.Complete = true;
    january.Incomes[0] = 100;
    copySource.Categories.Single(c => c.Category == Category.Food).Budget = 500;
    BudgetLogic.CopyPreviousInputs(history, january);
    Check(january.Income == 100 && BudgetLogic.PreviousBudget(history, january) == null, "Excluded inputs alone cannot overwrite a month");
    copySource.Incomes = [10, 20, 30];
    var assignment = Guid.NewGuid();
    foreach (var category in copySource.Categories)
    {
        category.Budget = 500;
        category.Entries[19] = new Entry { Description = "Recurring", Amount = 200, GoalId = category.Category == Category.Savings ? assignment : null };
    }
    foreach (var category in january.Categories)
    {
        category.Budget = 700;
        category.Entries[0].Amount = 300;
    }
    BudgetLogic.CopyPreviousInputs(history, january);
    Check(january.Incomes.SequenceEqual(copySource.Incomes) && january.Complete, "January copies December income and keeps its completion status");
    Check(january.Categories.Where(c => c.Category is Category.Food or Category.Clothes or Category.Other)
        .All(c => c.Budget == 700 && c.Total == 300), "Copy preserves excluded budgets and rows");
    Check(january.Categories.Where(c => c.Category is Category.FixedExpenses or Category.Transport or Category.Pleasure or Category.Savings)
        .All(c => c.Budget == 500 && c.Total == 200 && c.Entries[19].Description == "Recurring")
        && january.Categories.Single(c => c.Category == Category.Savings).Entries[19].GoalId == assignment, "Copy replaces eligible rows and carries savings assignments");
    january.Incomes[0] = 0;
    january.Categories[0].Entries[19].Amount = 0;
    Check(copySource.Income == 60 && copySource.Categories[0].Total == 200, "Copied inputs are independent");
    Check(BudgetLogic.PreviousBudget(history, history.GetMonth(2027, 3)) == null && history.Months.Count == 3, "Missing months are neither skipped nor created");

    var store = new TrackerStore(Path.Combine(root, "Data"));
    var holiday = new Goal { Title = "Holiday", Kind = GoalKind.OngoingSaving, Target = 150000, Year = 2026, Month = 12, Reward = "A weekend away" };
    var emergency = new Goal { Title = "Cushion", Kind = GoalKind.OngoingSaving, Target = 200000, Year = 2026, Month = 12 };
    var monthly = new Goal { Title = "This month", Kind = GoalKind.MonthlySaving, Target = 100000, Year = 2026, Month = 12 };
    var food = new Goal { Title = "Food cap", Kind = GoalKind.MonthlySpending, Category = Category.Food, Target = 50000, Year = 2026, Month = 12 };
    store.Commit(s =>
    {
        s.Goals.AddRange([holiday, emergency, monthly, food]);
        var month = s.GetMonth(2026, 12); month.Incomes[0] = 2_000_000;
        month.Categories.Single(c => c.Category == Category.Food).Entries[0] = new Entry { Description = "Groceries", Amount = 50000 };
        var savings = month.Categories.Single(c => c.Category == Category.Savings);
        savings.Entries[0] = new Entry { Amount = 60000, GoalId = holiday.Id };
        savings.Entries[1] = new Entry { Amount = 90000, GoalId = emergency.Id };
    });
    var december = store.State.GetMonth(2026, 12);
    Check(december.Available == 1_800_000 && december.Spent == 50000 && december.Saved == 150000, "Income minus expenses minus savings");
    Check(december.Categories.Count == 7 && december.Categories.All(c => c.Entries.Count == 20), "Seven categories with 20 rows each");
    Check(BudgetLogic.Progress(store.State, holiday) == 60000 && BudgetLogic.Progress(store.State, emergency) == 90000, "Savings assignments do not double count");
    Check(store.State.Achievements.Any(a => a.GoalId == monthly.Id) && store.State.Achievements.All(a => a.GoalId != food.Id), "Saving awards immediate; unfinished spending goal not awarded");
    store.Commit(s => s.GetMonth(2026, 12).Complete = true);
    Check(store.State.Achievements.Any(a => a.GoalId == food.Id), "Finishing month earns spending achievement at exact limit");
    var earned = store.State.Achievements.Single(a => a.GoalId == food.Id).AchievedAt;
    store.Commit(s => s.GetMonth(2026, 12).Complete = true);
    Check(store.State.Achievements.Count(a => a.GoalId == food.Id) == 1 && store.State.Achievements.Single(a => a.GoalId == food.Id).AchievedAt == earned, "Repeated month completion preserves one award and date");
    store.Commit(s => s.GetMonth(2026, 12).Categories.Single(c => c.Category == Category.Food).Entries[1].Amount = 1);
    Check(store.State.Achievements.All(a => a.GoalId != food.Id), "Forgotten expense removes invalid achievement");
    store.Commit(s => s.GetMonth(2026, 12).Categories.Single(c => c.Category == Category.Food).Entries[1].Amount = 0);
    Check(store.State.Achievements.Any(a => a.GoalId == food.Id), "Correction can restore qualification");
    store.Commit(s => s.GetMonth(2026, 12).Complete = false);
    Check(store.State.Achievements.All(a => a.GoalId != food.Id) && store.State.Achievements.Any(a => a.GoalId == monthly.Id), "Reopen removes spending awards while saving award remains");
    store.Commit(s => s.GetMonth(2027, 1).Categories.Single(c => c.Category == Category.Savings).Entries[0] = new Entry { Amount = 90000, GoalId = holiday.Id });
    Check(BudgetLogic.Progress(store.State, holiday) == 150000 && store.State.Achievements.Any(a => a.GoalId == holiday.Id), "Ongoing goal accumulates across years and unlocks at target");
    Check(BudgetLogic.Progress(store.State, monthly) == 150000 && store.State.GetMonth(2027, 1).Saved == 90000, "Monthly goal stays scoped to selected month");
    Reject(() => store.Commit(s => s.GetMonth(2026, 12).Incomes[0] = -1), "Invalid transaction rejected");
    Check(store.State.GetMonth(2026, 12).Income == 2_000_000 && new TrackerStore(store.DataDirectory).State.GetMonth(2026, 12).Income == 2_000_000, "Rejected transaction leaves memory and disk intact");
    Reject(() => store.Commit(s => s.GetMonth(2026, 12).Categories.Single(c => c.Category == Category.Food).Entries[2].GoalId = holiday.Id), "Only savings can be assigned to goals");
    var image = Path.Combine(root, "sample.png");
    File.WriteAllBytes(image, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg=="));
    var imported = store.ImportImage(image); store.Commit(s => s.Goals.Single(g => g.Id == holiday.Id).ImageFile = imported);
    var backup = Path.Combine(root, "snapshot.metbackup"); store.Backup(backup);
    var restored = new TrackerStore(Path.Combine(root, "Restored")); var safety = restored.Restore(backup);
    Check(Directory.Exists(safety) && restored.State.Months.Count == 2 && restored.State.Goals.Count == 4, "Restore imports data and keeps safety copy");
    Check(restored.State.Achievements.Single(a => a.GoalId == monthly.Id).AchievedAt == store.State.Achievements.Single(a => a.GoalId == monthly.Id).AchievedAt && File.ReadAllBytes(Path.Combine(restored.ImagesDirectory, imported)).SequenceEqual(File.ReadAllBytes(image)), "Backup preserves achievement dates and images");
    var moved = Path.Combine(root, "Moved"); Directory.Move(restored.DataDirectory, moved);
    Check(new TrackerStore(moved).State.Goals.Single(g => g.Id == holiday.Id).ImageFile == imported && File.Exists(Path.Combine(moved, "Images", imported)), "Moving portable data preserves image references");
    var malformed = Path.Combine(root, "bad.metbackup"); File.WriteAllText(malformed, "not a zip");
    Reject(() => store.Restore(malformed), "Malformed backup rejected");
    Check(new TrackerStore(store.DataDirectory).State.Goals.Count == 4, "Invalid backup leaves live database intact");
    using (var zip = ZipFile.Open(Path.Combine(root, "traversal.metbackup"), ZipArchiveMode.Create))
    { using var writer = new StreamWriter(zip.CreateEntry("../escape.txt").Open()); writer.Write("bad"); }
    Reject(() => store.Restore(Path.Combine(root, "traversal.metbackup")), "Archive path traversal rejected");
    Check(!File.Exists(Path.Combine(root, "escape.txt")), "Traversal writes no escaped file");
    using (var connection = new SqliteConnection($"Data Source={Path.Combine(store.DataDirectory, "tracker.db")};Pooling=False"))
    {
        connection.Open(); using var transaction = connection.BeginTransaction(); using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE tracker SET payload=payload WHERE id=1"; command.ExecuteNonQuery();
        Reject(() => store.Commit(s => s.GetMonth(2026, 12).Incomes[0] = 123), "Database write failure rejects transaction");
        Check(store.State.GetMonth(2026, 12).Income == 2_000_000, "Failed disk write leaves visible state unchanged");
        transaction.Rollback();
    }
    store.Commit(s => BudgetLogic.DeleteGoal(s, holiday.Id));
    Check(store.State.Achievements.All(a => a.GoalId != holiday.Id) && store.State.Months.SelectMany(m => m.Categories).SelectMany(c => c.Entries).All(e => e.GoalId != holiday.Id), "Deleting a goal detaches savings and removes its award");
    var empty = new TrackerStore(Path.Combine(root, "Empty")); empty.Backup(Path.Combine(root, "empty.metbackup"));
    new TrackerStore(Path.Combine(root, "EmptyRestore")).Restore(Path.Combine(root, "empty.metbackup"));
    Check(true, "An empty tracker can be backed up and restored");
    using (var connection = new SqliteConnection($"Data Source={Path.Combine(store.DataDirectory, "tracker.db")};Pooling=False"))
    { connection.Open(); using var cmd = connection.CreateCommand(); cmd.CommandText = "UPDATE tracker SET version=99"; cmd.ExecuteNonQuery(); }
    Reject(() => new TrackerStore(store.DataDirectory), "Future database version cannot silently reset data");
    DailyTrackerChecks.Run(Check, Reject, root);
    MultipleActivitiesChecks.Run(Check, Reject, root);
    ActivityRemovalChecks.Run(Check, Reject, root);
    Console.WriteLine($"\nAll {checks} checks passed.");
}
finally { Directory.Delete(root, true); }
