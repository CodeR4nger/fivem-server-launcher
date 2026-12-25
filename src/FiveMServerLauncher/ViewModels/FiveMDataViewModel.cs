using System.ComponentModel;
using System.Windows.Input;
using FiveMServerLauncher.Core;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

/// <summary>
/// Settings > FiveM data: what can be cleared, how big it is, what is selected and which
/// backups can be restored. The
/// confirmation and the busy state belong to <see cref="MainViewModel"/>.
/// </summary>
public sealed class FiveMDataViewModel : INotifyPropertyChanged
{
    private readonly ILocalizer _localizer;
    private readonly IFiveMDataCleaner? _cleaner;

    private int _measurement;
    private bool _isNotFound;
    private bool _isWorking;

    // Composed on every read, so the last outcome follows a language change.
    private Func<string> _result = () => string.Empty;

    public FiveMDataViewModel(ILocalizer localizer, IFiveMDataCleaner? cleaner = null)
    {
        _localizer = localizer;
        _cleaner = cleaner;
        Groups =
        [
            Group("FiveMDataSectionFreeSpace", options:
            [
                FiveMDataOption.ServerCache, FiveMDataOption.FiveMCache, FiveMDataOption.BrowserCache,
                FiveMDataOption.Logs, FiveMDataOption.CrashReports
            ]),
            Group("FiveMDataSectionReset", options:
            [
                FiveMDataOption.BrowserData, FiveMDataOption.Keybinds, FiveMDataOption.FiveMSettings,
                FiveMDataOption.GraphicsSettings, FiveMDataOption.SavedServerData
            ]),
            Group("FiveMDataSectionSecondClient", isHiddenWhenEmpty: true, options:
            [
                FiveMDataOption.SecondClientServerCache, FiveMDataOption.SecondClientBrowserCache,
                FiveMDataOption.SecondClientBrowserData, FiveMDataOption.SecondClientSavedServerData
            ])
        ];
        Rows = Groups.SelectMany(group => group.Rows).ToArray();
        ToggleSelectAllCommand = new RelayCommand(ToggleSelectAll, () => Rows.Any(row => row.CanSelect));

        foreach (var row in Rows)
        {
            row.PropertyChanged += (_, _) => RaiseSelection();
        }

        _localizer.LanguageChanged += (_, _) => RaiseTexts();
    }

    private FiveMDataGroup Group(string titleKey, FiveMDataOption[] options, bool isHiddenWhenEmpty = false) =>
        new(_localizer, titleKey, options.Select(option => new FiveMDataRow(option, _localizer)).ToArray(), isHiddenWhenEmpty);

    public IReadOnlyList<FiveMDataGroup> Groups { get; }

    /// <summary>Every row of every group, in display order.</summary>
    public IReadOnlyList<FiveMDataRow> Rows { get; }

    public ICommand ToggleSelectAllCommand { get; }

    /// <summary>The backups that can be restored, newest first.</summary>
    public IReadOnlyList<FiveMDataBackupRow> Backups { get; private set; } = [];

    public bool HasBackups => Backups.Count > 0;

    /// <summary>FiveM Legacy is not installed, or its data cannot be read.</summary>
    public bool IsNotFound
    {
        get => _isNotFound;
        private set
        {
            _isNotFound = value;
            Raise(nameof(IsNotFound));
        }
    }

    /// <summary>Something selected cannot be downloaded again: it is backed up first.</summary>
    public bool IsResetSelected => SelectedRows.Any(row => row.Option.NeedsBackup());

    public bool HasSelection => Rows.Any(row => row.IsSelected);

    public string SelectAllText => _localizer.Get(IsAllSelected ? "FiveMDataSelectNone" : "FiveMDataSelectAll");

    public string ClearText => HasSelection
        ? _localizer.Format("FiveMDataClearSize", Size(SelectedRows.Sum(row => row.Bytes ?? 0)))
        : _localizer.Get("FiveMDataClear");

    /// <summary>
    /// The question asked before clearing: every selected kind with its size, what is gone for
    /// good apart from what is backed up.
    /// </summary>
    public string ConfirmationText
    {
        get
        {
            var deleted = Sized(SelectedRows.Where(row => !row.Option.NeedsBackup()));
            var backedUp = Sized(SelectedRows.Where(row => row.Option.NeedsBackup()));

            if (backedUp.Length == 0)
            {
                return _localizer.Format("FiveMDataConfirm", deleted);
            }

            var parts = _localizer.Format("FiveMDataConfirmBackedUp", backedUp);

            if (deleted.Length > 0)
            {
                parts = _localizer.Format("FiveMDataConfirmDeleted", deleted) + "\n\n" + parts;
            }

            return _localizer.Format("FiveMDataConfirmReset", parts);
        }
    }

    private static string Sized(IEnumerable<FiveMDataRow> rows) =>
        Bullets(rows.Select(row => $"{row.Name} ({row.SizeText})"));

    public string RestoreConfirmationText(FiveMDataBackupRow row) =>
        _localizer.Format("FiveMDataConfirmRestore", row.Title, Bullets(row.Names));

    private static string Bullets(IEnumerable<string> lines) =>
        string.Join(Environment.NewLine, lines.Select(line => $"• {line}"));

    /// <summary>The running clean's progress, or how the last one ended.</summary>
    public string ResultText => _result();

    private IEnumerable<FiveMDataRow> SelectedRows => Rows.Where(row => row.IsSelected);

    private bool IsAllSelected => HasSelection && Rows.All(row => row.IsSelected || !row.CanSelect);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The tab came on screen: sizes may have changed since the last visit.</summary>
    public Task OpenAsync()
    {
        if (_isWorking)
        {
            return Task.CompletedTask;
        }

        SetResult(() => string.Empty);
        return RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var measurement = ++_measurement;

        foreach (var row in Rows)
        {
            row.Bytes = null;
        }

        var (sizes, backups) = await TryReadAsync();

        // A newer measurement started meanwhile: its answer is the one to show.
        if (measurement != _measurement)
        {
            return;
        }

        IsNotFound = sizes is null;
        Backups = backups.Select(backup => new FiveMDataBackupRow(backup, _localizer)).ToArray();
        Raise(nameof(Backups));
        Raise(nameof(HasBackups));

        foreach (var row in Rows)
        {
            row.Bytes = sizes?.GetValueOrDefault(row.Option) ?? 0;
        }

        foreach (var group in Groups)
        {
            group.Measured();
        }

        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Clears the selected kinds. Never throws: every outcome ends in <see cref="ResultText"/>.</summary>
    public async Task ClearAsync()
    {
        if (_cleaner is null || _isWorking || !HasSelection)
        {
            return;
        }

        var options = SelectedRows.Select(row => row.Option).ToArray();
        var progress = new SteppedProgress(new Progress<long>(ReportFreed));

        await WorkAsync(
            () => _localizer.Format("FiveMDataClearing", Size(0)),
            async () =>
            {
                var result = await _cleaner.ClearAsync(options, progress);
                return () => Describe(result);
            },
            backupFailureKey: "FiveMDataBackupFailed");
    }

    /// <summary>Puts a backup back. Never throws: every outcome ends in <see cref="ResultText"/>.</summary>
    public async Task RestoreAsync(FiveMDataBackupRow row)
    {
        if (_cleaner is null || _isWorking)
        {
            return;
        }

        await WorkAsync(
            () => _localizer.Get("FiveMDataRestoring"),
            async () =>
            {
                var result = await _cleaner.RestoreAsync(row.Backup);
                return () => Describe(result);
            },
            backupFailureKey: "FiveMDataRestoreFailed");
    }

    // One clean or restore: the rows are locked while it runs, its outcome is shown, and the
    // sizes are read again.
    private async Task WorkAsync(Func<string> running, Func<Task<Func<string>>> work, string backupFailureKey)
    {
        SetWorking(true);
        SetResult(running);
        Func<string> outcome;

        try
        {
            outcome = await work();
        }
        catch (FiveMBackupFolderException)
        {
            outcome = () => _localizer.Get("FiveMDataBackupFolderFailed");
        }
        catch (FiveMBackupException)
        {
            outcome = () => _localizer.Get(backupFailureKey);
        }
        catch (Exception)
        {
            outcome = () => _localizer.Get("StatusUnexpectedError");
        }

        SetWorking(false);
        SetResult(outcome);
        await RefreshAsync();
    }

    private void ReportFreed(long bytes)
    {
        // A late report must not replace the outcome.
        if (_isWorking)
        {
            SetResult(() => _localizer.Format("FiveMDataClearing", Size(bytes)));
        }
    }

    private async Task<(IReadOnlyDictionary<FiveMDataOption, long>? Sizes, IReadOnlyList<FiveMDataBackup> Backups)> TryReadAsync()
    {
        try
        {
            return _cleaner is null ? (null, []) : (await _cleaner.MeasureAsync(), await _cleaner.ListBackupsAsync());
        }
        catch (Exception)
        {
            return (null, []);
        }
    }

    private string Describe(CleanResult result)
    {
        if (result.IsFiveMRunning)
        {
            return _localizer.Get("FiveMDataCloseFiveM");
        }

        var freed = result.Incomplete.Count == 0
            ? _localizer.Format("FiveMDataFreed", Size(result.BytesFreed))
            : _localizer.Format("FiveMDataFreedPartly", Size(result.BytesFreed), Names(result.Incomplete));

        return result.IsBackedUp ? $"{freed}. {_localizer.Get("FiveMDataBackupSaved")}" : freed;
    }

    private string Describe(RestoreResult result)
    {
        if (result.IsFiveMRunning)
        {
            return _localizer.Get("FiveMDataCloseFiveM");
        }

        return result.Incomplete.Count == 0
            ? _localizer.Get("FiveMDataRestored")
            : _localizer.Format("FiveMDataRestoredPartly", Names(result.Incomplete));
    }

    private string Names(IReadOnlyList<FiveMDataOption> options) =>
        string.Join(", ", options.Select(option => FiveMDataRow.NameOf(option, _localizer)));

    private string Size(long bytes) => ByteSize.Format(bytes, _localizer.Culture());

    private void ToggleSelectAll()
    {
        var select = !IsAllSelected;

        foreach (var row in Rows)
        {
            row.IsSelected = select && row.CanSelect;
        }
    }

    private void SetWorking(bool working)
    {
        _isWorking = working;

        foreach (var row in Rows)
        {
            row.IsLocked = working;
        }
    }

    private void SetResult(Func<string> result)
    {
        _result = result;
        Raise(nameof(ResultText));
    }

    private void RaiseSelection()
    {
        Raise(nameof(HasSelection));
        Raise(nameof(SelectAllText));
        Raise(nameof(ClearText));
    }

    private void RaiseTexts()
    {
        foreach (var row in Rows)
        {
            row.RaiseTexts();
        }

        foreach (var group in Groups)
        {
            group.RaiseTexts();
        }

        foreach (var backup in Backups)
        {
            backup.RaiseTexts();
        }

        Raise(nameof(ResultText));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    // A server cache is ~50,000 files: one UI update per file would flood the dispatcher.
    private sealed class SteppedProgress(IProgress<long> target) : IProgress<long>
    {
        private const long Step = 50 * 1024 * 1024;
        private long _last;

        public void Report(long value)
        {
            if (value - _last >= Step)
            {
                _last = value;
                target.Report(value);
            }
        }
    }
}
