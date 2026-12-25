using System.ComponentModel;
using System.Windows.Input;
using FiveMServerLauncher.Core;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

/// <summary>
/// Settings > FiveM data: what can be cleared, how big it is and what is selected. The
/// confirmation and the busy state belong to <see cref="MainViewModel"/>.
/// </summary>
public sealed class FiveMDataViewModel : INotifyPropertyChanged
{
    private readonly ILocalizer _localizer;
    private readonly IFiveMDataCleaner? _cleaner;

    private int _measurement;
    private bool _isNotFound;
    private bool _isClearing;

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
            Group("FiveMDataSectionSecondClient", isHiddenWhenEmpty: true, options:
            [
                FiveMDataOption.SecondClientServerCache, FiveMDataOption.SecondClientBrowserCache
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

    public bool HasSelection => Rows.Any(row => row.IsSelected);

    public string SelectAllText => _localizer.Get(IsAllSelected ? "FiveMDataSelectNone" : "FiveMDataSelectAll");

    public string ClearText => HasSelection
        ? _localizer.Format("FiveMDataClearSize", Size(SelectedRows.Sum(row => row.Bytes ?? 0)))
        : _localizer.Get("FiveMDataClear");

    /// <summary>The question asked before clearing: every selected kind with its size.</summary>
    public string ConfirmationText => _localizer.Format(
        "FiveMDataConfirm",
        string.Join(Environment.NewLine, SelectedRows.Select(row => $"• {row.Name} ({row.SizeText})")));

    /// <summary>The running clean's progress, or how the last one ended.</summary>
    public string ResultText => _result();

    private IEnumerable<FiveMDataRow> SelectedRows => Rows.Where(row => row.IsSelected);

    private bool IsAllSelected => HasSelection && Rows.All(row => row.IsSelected || !row.CanSelect);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The tab came on screen: sizes may have changed since the last visit.</summary>
    public Task OpenAsync()
    {
        if (_isClearing)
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

        var sizes = await TryMeasureAsync();

        // A newer measurement started meanwhile: its answer is the one to show.
        if (measurement != _measurement)
        {
            return;
        }

        IsNotFound = sizes is null;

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
        if (_cleaner is null || _isClearing || !HasSelection)
        {
            return;
        }

        var options = SelectedRows.Select(row => row.Option).ToArray();
        SetClearing(true);
        ReportFreed(0);

        try
        {
            var progress = new SteppedProgress(new Progress<long>(ReportFreed));
            var result = await _cleaner.ClearAsync(options, progress);
            SetClearing(false);
            SetResult(() => Describe(result));
        }
        catch (Exception)
        {
            SetClearing(false);
            SetResult(() => _localizer.Get("StatusUnexpectedError"));
        }

        await RefreshAsync();
    }

    private void ReportFreed(long bytes)
    {
        // A late report must not replace the outcome.
        if (_isClearing)
        {
            SetResult(() => _localizer.Format("FiveMDataClearing", Size(bytes)));
        }
    }

    private async Task<IReadOnlyDictionary<FiveMDataOption, long>?> TryMeasureAsync()
    {
        try
        {
            return _cleaner is null ? null : await _cleaner.MeasureAsync();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private string Describe(CleanResult result)
    {
        if (result.IsFiveMRunning)
        {
            return _localizer.Get("FiveMDataCloseFiveM");
        }

        return result.Incomplete.Count == 0
            ? _localizer.Format("FiveMDataFreed", Size(result.BytesFreed))
            : _localizer.Format(
                "FiveMDataFreedPartly",
                Size(result.BytesFreed),
                string.Join(", ", Rows.Where(row => result.Incomplete.Contains(row.Option)).Select(row => row.Name)));
    }

    private string Size(long bytes) => ByteSize.Format(bytes, _localizer.Culture());

    private void ToggleSelectAll()
    {
        var select = !IsAllSelected;

        foreach (var row in Rows)
        {
            row.IsSelected = select && row.CanSelect;
        }
    }

    private void SetClearing(bool clearing)
    {
        _isClearing = clearing;

        foreach (var row in Rows)
        {
            row.IsLocked = clearing;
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
