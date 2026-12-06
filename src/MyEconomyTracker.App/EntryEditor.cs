using System.ComponentModel;
using System.Runtime.CompilerServices;
using MyEconomyTracker.Core;

namespace MyEconomyTracker.App;

public sealed record GoalChoice(Guid? Id, string Name);

public sealed class EntryEditor : INotifyPropertyChanged, IDataErrorInfo
{
    private string _description, _amount;
    private Guid? _goalId;
    private readonly Func<EntryEditor, bool> _save;
    private readonly Action _validationChanged;
    public EntryEditor(Entry entry, Func<EntryEditor, bool> save, Action validationChanged)
    { _description = entry.Description; _amount = Money.Edit(entry.Amount); _goalId = entry.GoalId; _save = save; _validationChanged = validationChanged; }
    public string Description
    {
        get => _description;
        set { if (_description == value) return; var old = _description; _description = value; if (!Save()) _description = old; Changed(); }
    }
    public string Amount
    {
        get => _amount;
        set { if (_amount == value) return; var old = _amount; _amount = value; if (!HasError && !Save()) _amount = old; Changed(); _validationChanged(); }
    }
    public Guid? GoalId
    {
        get => _goalId;
        set { if (_goalId == value) return; var old = _goalId; _goalId = value; if (!Save()) _goalId = old; Changed(); }
    }
    public bool HasError => !Money.TryParse(_amount, out _);
    public string Error => HasError ? "Use a positive SEK amount, up to two decimals." : "";
    public string this[string columnName] => columnName == nameof(Amount) ? Error : "";
    private bool Save() => HasError || _save(this);
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
