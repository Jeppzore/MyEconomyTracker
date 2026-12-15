namespace MyEconomyTracker.Core;

public static class DailyTrackerLogic
{
    public static void Initialize(TrackerState state, int year, int month)
    {
        var destination = state.GetMonth(year, month);
        if (destination.TrackerInitialized) return;
        var source = state.Months.Where(m => m.TrackerInitialized &&
                (m.Year < year || m.Year == year && m.Month < month) && m.TrackerPeople.Any(p => !string.IsNullOrWhiteSpace(p.Name)))
            .OrderByDescending(m => m.Year).ThenByDescending(m => m.Month).FirstOrDefault();
        destination.TrackerInitialized = true;
        if (source != null)
        {
            foreach (var previous in source.TrackerPeople.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
            {
                var person = new TrackerPerson { Name = previous.Name, Activities = [] };
                destination.TrackerPeople.Add(person);
                foreach (var previousActivity in previous.Activities.Where(a => a.Configured))
                {
                    var activity = new TrackerActivity { Title = previousActivity.Title };
                    person.Activities.Add(activity);
                    var goal = TargetGoal(state, source, previous.Id, previousActivity.Id);
                    if (goal != null) SetTarget(state, year, month, person.Id, activity.Id, (int)Math.Min(goal.Target, DateTime.DaysInMonth(year, month)));
                }
                if (person.Activities.Count == 0) person.Activities.Add(new TrackerActivity());
            }
        }
        if (destination.TrackerPeople.Count == 0) destination.TrackerPeople.Add(new TrackerPerson());
    }

    public static void AddPerson(TrackerState state, int year, int month)
    {
        var current = state.GetMonth(year, month);
        if (!current.TrackerInitialized || current.TrackerPeople.Count >= 2)
            throw new InvalidDataException("A month can track up to two people.");
        current.TrackerPeople.Add(new TrackerPerson());
    }

    public static void AddActivity(TrackerState state, int year, int month, Guid personId)
    {
        var person = Person(state, year, month, personId);
        if (person.Activities.Count >= 3) throw new InvalidDataException("Each person can track up to three activities.");
        person.Activities.Add(new TrackerActivity());
    }

    public static void RemoveActivity(TrackerState state, int year, int month, Guid personId, Guid activityId)
    {
        var current = state.GetMonth(year, month);
        var person = current.TrackerPeople.Single(p => p.Id == personId);
        var activity = person.Activities.Single(a => a.Id == activityId);
        var goal = TargetGoal(state, current, personId, activityId);
        if (goal != null) BudgetLogic.DeleteGoal(state, goal.Id);
        person.Activities.Remove(activity);
        // Keep a fresh empty editor when the last activity is removed, preserving the person's name.
        if (person.Activities.Count == 0) person.Activities.Add(new TrackerActivity());
    }

    public static Goal? TargetGoal(TrackerState state, BudgetMonth month, Guid personId, Guid activityId) => state.Goals.SingleOrDefault(g =>
        g.Kind == GoalKind.MonthlyTracker && g.Year == month.Year && g.Month == month.Month && g.TrackerPersonId == personId && g.TrackerActivityId == activityId);

    public static TrackerPerson Person(TrackerState state, int year, int month, Guid id) =>
        state.GetMonth(year, month).TrackerPeople.Single(p => p.Id == id);

    public static TrackerActivity Activity(TrackerState state, int year, int month, Guid personId, Guid activityId) =>
        Person(state, year, month, personId).Activities.Single(a => a.Id == activityId);

    public static void UpdatePerson(TrackerState state, int year, int month, Guid id, string name)
    {
        var person = Person(state, year, month, id);
        name = name.Trim();
        if (name.Length > 100) throw new InvalidDataException("Names can have up to 100 characters.");
        if (name.Length == 0 && (person.Activities.Any(a => a.CheckedDays.Count > 0) ||
            state.Goals.Any(g => g.Kind == GoalKind.MonthlyTracker && g.Year == year && g.Month == month && g.TrackerPersonId == id)))
            throw new InvalidDataException("Keep a name for a person with progress or targets.");
        person.Name = name;
    }

    public static void UpdateActivity(TrackerState state, int year, int month, Guid personId, Guid activityId, string title)
    {
        var activity = Activity(state, year, month, personId, activityId);
        title = title.Trim();
        if (title.Length > 100) throw new InvalidDataException("Activities can have up to 100 characters.");
        var goal = TargetGoal(state, state.GetMonth(year, month), personId, activityId);
        if (title.Length == 0 && (activity.CheckedDays.Count > 0 || goal != null))
            throw new InvalidDataException("Keep a title for an activity with progress or a target.");
        activity.Title = title;
        if (goal != null) goal.Title = title;
    }

    public static void SetTarget(TrackerState state, int year, int month, Guid personId, Guid activityId, int? target)
    {
        var current = state.GetMonth(year, month);
        var person = current.TrackerPeople.Single(p => p.Id == personId);
        var activity = person.Activities.Single(a => a.Id == activityId);
        if (target.HasValue && (string.IsNullOrWhiteSpace(person.Name) || !activity.Configured || target < 1 || target > DateTime.DaysInMonth(year, month)))
            throw new InvalidDataException("Enter a name, activity, and a whole-day target within this month’s length.");
        var goal = TargetGoal(state, current, personId, activityId);
        if (!target.HasValue)
        {
            if (goal != null) BudgetLogic.DeleteGoal(state, goal.Id);
            return;
        }
        if (goal == null)
        {
            goal = new Goal { Kind = GoalKind.MonthlyTracker, Year = year, Month = month, TrackerPersonId = personId, TrackerActivityId = activityId, Title = activity.Title };
            state.Goals.Add(goal);
        }
        goal.Target = target.Value;
    }

    public static void SetChecked(TrackerState state, int year, int month, Guid personId, Guid activityId, int day, bool value, DateOnly today)
    {
        if (day < 1 || day > DateTime.DaysInMonth(year, month) || new DateOnly(year, month, day) > today)
            throw new InvalidDataException("Only today and past dates can be changed.");
        var person = Person(state, year, month, personId);
        var activity = person.Activities.Single(a => a.Id == activityId);
        if (string.IsNullOrWhiteSpace(person.Name) || !activity.Configured) throw new InvalidDataException("Enter this person’s name and activity first.");
        if (value) activity.CheckedDays.Add(day); else activity.CheckedDays.Remove(day);
    }
}
