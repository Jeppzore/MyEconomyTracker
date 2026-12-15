using System.Globalization;

namespace MyEconomyTracker.Core;

public static class Money
{
    public static readonly CultureInfo Swedish = CultureInfo.GetCultureInfo("sv-SE");
    public const long Maximum = 100_000_000_000;
    public static string Format(long ore) => (ore / 100m).ToString("N2", Swedish) + " kr";
    public static string Edit(long ore) => ore == 0 ? "" : (ore / 100m).ToString("0.##", Swedish);
    public static bool TryParse(string? text, out long ore)
    {
        ore = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var clean = text.Trim().Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "").Replace('.', ',');
        if (!decimal.TryParse(clean, NumberStyles.AllowDecimalPoint, Swedish, out var value) ||
            value < 0 || value > Maximum / 100m || decimal.Round(value, 2) != value) return false;
        ore = (long)(value * 100);
        return true;
    }
}

public enum Category { FixedExpenses, Food, Transport, Pleasure, Clothes, Other, Savings }
public enum GoalKind { MonthlySaving, OngoingSaving, MonthlySpending, MonthlyTracker }
public enum BalanceStatus { Neutral, Healthy, Caution, Over }

public static class Categories
{
    public static readonly Category[] All = Enum.GetValues<Category>();
    public static string Name(Category category) => category == Category.FixedExpenses ? "Fixed expenses" : category.ToString();
}

public sealed class Entry
{
    public string Description { get; set; } = "";
    public long Amount { get; set; }
    public Guid? GoalId { get; set; }
}

public sealed class CategoryBudget
{
    public Category Category { get; set; }
    public long Budget { get; set; }
    public List<Entry> Entries { get; set; } = Enumerable.Range(0, 20).Select(_ => new Entry()).ToList();
    public long Total => Entries.Sum(e => e.Amount);
    public long Remaining => Budget - Total;
}

public sealed class BudgetMonth
{
    public int Year { get; set; }
    public int Month { get; set; }
    public long[] Incomes { get; set; } = new long[3];
    public bool Complete { get; set; }
    public bool TrackerInitialized { get; set; }
    public List<TrackerPerson> TrackerPeople { get; set; } = [];
    public List<CategoryBudget> Categories { get; set; } = global::MyEconomyTracker.Core.Categories.All.Select(c => new CategoryBudget { Category = c }).ToList();
    public string Key => $"{Year:D4}-{Month:D2}";
    public long Income => Incomes.Sum();
    public long Spent => Categories.Where(c => c.Category != Category.Savings).Sum(c => c.Total);
    public long Saved => Categories.Single(c => c.Category == Category.Savings).Total;
    public long Planned => Categories.Sum(c => c.Budget);
    public long BudgetLeft => Planned - Spent - Saved;
    public long Available => Income - Spent - Saved;
}

public sealed class TrackerPerson
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<TrackerActivity> Activities { get; set; } = [new TrackerActivity()];
    public bool Configured => !string.IsNullOrWhiteSpace(Name) && Activities.Any(a => a.Configured);
}

public sealed class TrackerActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public HashSet<int> CheckedDays { get; set; } = [];
    public bool Configured => !string.IsNullOrWhiteSpace(Title);
}

public sealed class Goal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public GoalKind Kind { get; set; }
    public long Target { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public Category? Category { get; set; }
    public Guid? TrackerPersonId { get; set; }
    public Guid? TrackerActivityId { get; set; }
    public string Reward { get; set; } = "";
    public string? ImageFile { get; set; }
}

public sealed class Achievement
{
    public Guid GoalId { get; set; }
    public DateTimeOffset AchievedAt { get; set; }
}

public sealed class TrackerState
{
    public int Version { get; set; } = 3;
    public List<BudgetMonth> Months { get; set; } = [];
    public List<Goal> Goals { get; set; } = [];
    public List<Achievement> Achievements { get; set; } = [];
    public BudgetMonth GetMonth(int year, int month)
    {
        if (year is < 1900 or > 9999 || month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(year));
        var found = Months.SingleOrDefault(m => m.Year == year && m.Month == month);
        if (found != null) return found;
        var created = new BudgetMonth { Year = year, Month = month };
        Months.Add(created);
        return created;
    }
}
