using System.ComponentModel;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

/// <summary>One backup the user can restore.</summary>
public sealed class FiveMDataBackupRow : INotifyPropertyChanged
{
    private readonly ILocalizer _localizer;

    internal FiveMDataBackupRow(FiveMDataBackup backup, ILocalizer localizer)
    {
        Backup = backup;
        _localizer = localizer;
    }

    public FiveMDataBackup Backup { get; }

    /// <summary>When it was made, as the UI language writes dates.</summary>
    public string Title => Backup.Backup.CreatedAt.ToLocalTime().ToString("g", _localizer.Culture());

    public string Contents => string.Join(", ", Names);

    public string RestoreLabel => $"{_localizer.Get("FiveMDataRestore")} {Title}";

    internal IEnumerable<string> Names => Backup.Options.Select(option => FiveMDataRow.NameOf(option, _localizer));

    public event PropertyChangedEventHandler? PropertyChanged;

    // An empty name re-reads every property.
    internal void RaiseTexts() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
