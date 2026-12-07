using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed record QuickInput(Guid Id, string Name, IReadOnlyList<InputStep> Steps)
{
    public IReadOnlyList<InputStep> StepsFor(MappingTarget target) =>
        Steps.Where(step => step is not InputStep.KeyStep key || key.Target == target).ToArray();

    public bool Equals(QuickInput? other) =>
        other is not null &&
        Id == other.Id &&
        Name == other.Name &&
        Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Steps.Count);
}

public sealed class QuickInputs : INotifyPropertyChanged
{
    public static QuickInputs Shared { get; } = new(PreferenceStore.Shared);

    private const string StorageKey = "quickInputs";

    private readonly PreferenceStore _store;
    private IReadOnlyList<QuickInput> _inputs;

    public event PropertyChangedEventHandler? PropertyChanged;

    private QuickInputs(PreferenceStore store)
    {
        _store = store;
        _inputs = _store.Value(StorageKey, ModelJsonContext.Default.ListQuickInput) ?? [];
    }

    public IReadOnlyList<QuickInput> Inputs => _inputs;

    public void Add(QuickInput input)
    {
        _inputs = [.. _inputs, input];
        Save();
    }

    public void Update(QuickInput input)
    {
        var list = _inputs.ToList();
        var index = list.FindIndex(item => item.Id == input.Id);
        if (index < 0)
        {
            return;
        }
        list[index] = input;
        _inputs = list;
        Save();
    }

    public void Remove(Guid id)
    {
        _inputs = _inputs.Where(item => item.Id != id).ToArray();
        Save();
    }

    private void Save()
    {
        _store.Set(StorageKey, _inputs.ToList(), ModelJsonContext.Default.ListQuickInput);
        UiDispatcher.Post(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Inputs))));
    }
}
