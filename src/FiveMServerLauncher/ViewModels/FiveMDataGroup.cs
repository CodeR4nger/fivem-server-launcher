using System.ComponentModel;
using FiveMServerLauncher.Localization;

namespace FiveMServerLauncher.ViewModels;

/// <summary>Options shown together under one heading.</summary>
public sealed class FiveMDataGroup : INotifyPropertyChanged
{
    private readonly ILocalizer _localizer;
    private readonly string _titleKey;
    private readonly bool _isHiddenWhenEmpty;

    internal FiveMDataGroup(
        ILocalizer localizer,
        string titleKey,
        IReadOnlyList<FiveMDataRow> rows,
        bool isHiddenWhenEmpty = false)
    {
        _localizer = localizer;
        _titleKey = titleKey;
        _isHiddenWhenEmpty = isHiddenWhenEmpty;
        Rows = rows;
        IsShown = !isHiddenWhenEmpty;
    }

    public string Title => _localizer.Get(_titleKey);

    public IReadOnlyList<FiveMDataRow> Rows { get; }

    public bool IsShown { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Called once the sizes are known, so a running measurement never makes a group flicker.
    internal void Measured()
    {
        IsShown = !_isHiddenWhenEmpty || Rows.Any(row => row.Bytes > 0);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsShown)));
    }

    internal void RaiseTexts() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
}
