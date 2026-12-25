namespace MyEconomyTracker.Core;

public static class BudgetLogic
{
    private static IEnumerable<CategoryBudget> CopyCategories(BudgetMonth month) =>
        month.Categories.Where(c => c.Category is Category.FixedExpenses or Category.Transport or Category.Pleasure or Category.Savings);

    public static bool HasCopyableInputs(BudgetMonth month) =>
        month.Income != 0 || CopyCategories(month).Any(c => c.Budget != 0 ||
            c.Entries.Any(e => e.Description.Length != 0 || e.Amount != 0 || e.GoalId.HasValue));

    public static BudgetMonth? PreviousBudget(TrackerState state, BudgetMonth current)
    {
        var date = new DateTime(current.Year, current.Month, 1).AddMonths(-1);
        return state.Months.SingleOrDefault(m => m.Year == date.Year && m.Month == date.Month && HasCopyableInputs(m));
    }

    public static void CopyPreviousInputs(TrackerState state, BudgetMonth current)
    {
        if (PreviousBudget(state, current) is not { } previous) return;
        current.Incomes = [.. previous.Incomes];
        foreach (var source in CopyCategories(previous))
        {
            var target = current.Categories.Single(c => c.Category == source.Category);
            target.Budget = source.Budget;
            target.Entries = source.Entries.Select(e => new Entry
            {
                Description = e.Description, Amount = e.Amount, GoalId = e.GoalId
            }).ToList();
        }
    }

    public static BalanceStatus Status(long budget, long actual)
    {
        if (budget == 0 && actual == 0) return BalanceStatus.Neutral;
        if (actual > budget) return BalanceStatus.Over;
        return budget - actual <= budget * 0.2m ? BalanceStatus.Caution : BalanceStatus.Healthy;
    }

    public static long Progress(TrackerState state, Goal goal)
    {
        if (goal.Kind == GoalKind.OngoingSaving)
            return state.Months.SelectMany(m => m.Categories.Where(c => c.Category == Category.Savings))
                .SelectMany(c => c.Entries).Where(e => e.GoalId == goal.Id).Sum(e => e.Amount);
        var month = state.Months.SingleOrDefault(m => m.Year == goal.Year && m.Month == goal.Month);
        if (month == null) return 0;
        if (goal.Kind == GoalKind.MonthlyTracker)
            return month.TrackerPeople.SingleOrDefault(p => p.Id == goal.TrackerPersonId)?.Activities.SingleOrDefault(a => a.Id == goal.TrackerActivityId)?.CheckedDays.Count ?? 0;
        if (goal.Kind == GoalKind.MonthlySaving) return month.Saved;
        return goal.Category is { } category ? month.Categories.Single(c => c.Category == category).Total : month.Spent;
    }

    public static bool Qualifies(TrackerState state, Goal goal)
    {
        var progress = Progress(state, goal);
        if (goal.Kind != GoalKind.MonthlySpending) return progress >= goal.Target;
        return state.Months.Any(m => m.Year == goal.Year && m.Month == goal.Month && m.Complete) && progress <= goal.Target;
    }

    public static void Reconcile(TrackerState state, DateTimeOffset now)
    {
        var earned = state.Goals.Where(g => Qualifies(state, g)).Select(g => g.Id).ToHashSet();
        state.Achievements.RemoveAll(a => !earned.Contains(a.GoalId));
        var existing = state.Achievements.Select(a => a.GoalId).ToHashSet();
        foreach (var id in earned.Except(existing)) state.Achievements.Add(new Achievement { GoalId = id, AchievedAt = now });
    }

    public static void DeleteGoal(TrackerState state, Guid id)
    {
        state.Goals.RemoveAll(g => g.Id == id);
        state.Achievements.RemoveAll(a => a.GoalId == id);
        foreach (var e in state.Months.SelectMany(m => m.Categories).SelectMany(c => c.Entries).Where(e => e.GoalId == id)) e.GoalId = null;
    }

    public static void Validate(TrackerState state)
    {
        if (state.Version != 3) throw new InvalidDataException("This data format is not supported by this version of the app.");
        if (state.Months == null || state.Goals == null || state.Achievements == null) throw new InvalidDataException("Incomplete tracker data.");
        if (state.Months.GroupBy(m => m.Key).Any(g => g.Count() != 1) || state.Goals.GroupBy(g => g.Id).Any(g => g.Count() != 1))
            throw new InvalidDataException("Duplicate months or goals.");
        var ids = state.Goals.Where(g => g.Kind == GoalKind.OngoingSaving).Select(g => g.Id).ToHashSet();
        foreach (var m in state.Months)
        {
            if (m.Year is < 1900 or > 9999 || m.Month is < 1 or > 12 || m.Incomes == null || m.Incomes.Length != 3 || m.Categories == null ||
                m.Categories.Count != 7 || m.Categories.Select(c => c.Category).Distinct().Count() != 7)
                throw new InvalidDataException("Invalid month structure.");
            foreach (var income in m.Incomes) CheckMoney(income);
            if (m.TrackerPeople == null || m.TrackerPeople.Count > 2 || (m.TrackerInitialized ? m.TrackerPeople.Count == 0 : m.TrackerPeople.Count != 0) ||
                m.TrackerPeople.Select(p => p.Id).Distinct().Count() != m.TrackerPeople.Count)
                throw new InvalidDataException("Invalid monthly tracker structure.");
            foreach (var p in m.TrackerPeople)
            {
                if (p.Id == Guid.Empty || p.Name == null || p.Name.Length > 100 || p.Activities == null || p.Activities.Count is < 1 or > 3 ||
                    p.Activities.Select(a => a.Id).Distinct().Count() != p.Activities.Count)
                    throw new InvalidDataException("Invalid tracker person or activity structure.");
                foreach (var a in p.Activities)
                    if (a.Id == Guid.Empty || a.Title == null || a.Title.Length > 100 || a.CheckedDays == null ||
                        a.CheckedDays.Any(d => d < 1 || d > DateTime.DaysInMonth(m.Year, m.Month)) ||
                        (a.CheckedDays.Count > 0 && (string.IsNullOrWhiteSpace(p.Name) || !a.Configured)))
                        throw new InvalidDataException("Invalid tracker activity or checked date.");
            }
            foreach (var c in m.Categories)
            {
                if (!Enum.IsDefined(c.Category) || c.Entries == null || c.Entries.Count != 20) throw new InvalidDataException("Invalid category structure.");
                CheckMoney(c.Budget);
                foreach (var e in c.Entries)
                {
                    CheckMoney(e.Amount);
                    if (e.Description == null || e.Description.Length > 300 || (e.GoalId.HasValue && (c.Category != Category.Savings || !ids.Contains(e.GoalId.Value))))
                        throw new InvalidDataException("Invalid entry or savings assignment.");
                }
            }
        }
        foreach (var g in state.Goals)
        {
            if (g.Id == Guid.Empty || !Enum.IsDefined(g.Kind) || string.IsNullOrWhiteSpace(g.Title) || g.Title.Length > 100 ||
                g.Reward == null || g.Reward.Length > 500 || g.Target <= 0 || g.Year is < 1900 or > 9999 || g.Month is < 1 or > 12 ||
                (g.Category.HasValue && (!Enum.IsDefined(g.Category.Value) || g.Category == Category.Savings)) ||
                (g.ImageFile != null && (Path.GetFileName(g.ImageFile) != g.ImageFile || g.ImageFile.Contains(':') || g.ImageFile.Length > 100)))
                throw new InvalidDataException("Invalid goal data.");
            if (g.Kind == GoalKind.MonthlyTracker)
            {
                var month = state.Months.SingleOrDefault(m => m.Year == g.Year && m.Month == g.Month);
                if (g.Category != null || g.TrackerPersonId == null || g.TrackerActivityId == null || g.Target > DateTime.DaysInMonth(g.Year, g.Month) ||
                    month?.TrackerPeople.Any(p => p.Id == g.TrackerPersonId && !string.IsNullOrWhiteSpace(p.Name) && p.Activities.Any(a => a.Id == g.TrackerActivityId && a.Configured)) != true ||
                    state.Goals.Count(other => other.Kind == GoalKind.MonthlyTracker && other.Year == g.Year && other.Month == g.Month && other.TrackerPersonId == g.TrackerPersonId && other.TrackerActivityId == g.TrackerActivityId) != 1)
                    throw new InvalidDataException("Invalid monthly tracker goal.");
            }
            else
            {
                if (g.TrackerPersonId != null || g.TrackerActivityId != null) throw new InvalidDataException("Only tracker goals can reference tracking people and activities.");
                CheckMoney(g.Target);
            }
        }
        if (state.Achievements.GroupBy(a => a.GoalId).Any(g => g.Count() != 1) || state.Achievements.Any(a => !state.Goals.Any(g => g.Id == a.GoalId)))
            throw new InvalidDataException("Invalid achievement data.");
    }

    private static void CheckMoney(long amount)
    {
        if (amount < 0 || amount > Money.Maximum) throw new InvalidDataException("Amounts must be between zero and 1,000,000,000 SEK.");
    }
}
