using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

public sealed partial class DatabaseSectionChoice : ObservableObject
{
    internal DatabaseSectionChoice(string key, string title, bool clear, bool export, bool import, bool canClear = true)
    {
        Key = key;
        Title = title;
        CanClear = canClear;
        _clear = clear;
        _export = export;
        _import = import;
    }

    internal string Key { get; }
    public string Title { get; }
    public bool CanClear { get; }

    [ObservableProperty] private bool _clear;
    [ObservableProperty] private bool _export;
    [ObservableProperty] private bool _import;
}
