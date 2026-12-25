using System.ComponentModel;
using System.Windows.Input;
using FiveMServerLauncher.Core;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Localization;

namespace FiveMServerLauncher.ViewModels;

/// <summary>One kind of FiveM data the user can choose to clear.</summary>
public sealed class FiveMDataRow : INotifyPropertyChanged
{
    private readonly ILocalizer _localizer;
    private long? _bytes;
    private bool _isLocked;
    private bool _isSelected;

    internal FiveMDataRow(FiveMDataOption option, ILocalizer localizer)
    {
        Option = option;
        _localizer = localizer;
    }

    public FiveMDataOption Option { get; }

    public string Name => NameOf(Option, _localizer);

    internal static string NameOf(FiveMDataOption option, ILocalizer localizer) => localizer.Get(option switch
    {
        FiveMDataOption.ServerCache => "FiveMDataServerCache",
        FiveMDataOption.FiveMCache => "FiveMDataFiveMCache",
        FiveMDataOption.BrowserCache => "FiveMDataBrowserCache",
        FiveMDataOption.Logs => "FiveMDataLogs",
        FiveMDataOption.CrashReports => "FiveMDataCrashReports",
        FiveMDataOption.SecondClientServerCache => "FiveMDataSecondServerCache",
        FiveMDataOption.BrowserData => "FiveMDataBrowserData",
        FiveMDataOption.Keybinds => "FiveMDataKeybinds",
        FiveMDataOption.FiveMSettings => "FiveMDataSettings",
        FiveMDataOption.GraphicsSettings => "FiveMDataGraphics",
        FiveMDataOption.SavedServerData => "FiveMDataServerData",
        FiveMDataOption.SecondClientBrowserCache => "FiveMDataSecondBrowserCache",
        FiveMDataOption.SecondClientBrowserData => "FiveMDataSecondBrowserData",
        FiveMDataOption.SecondClientSavedServerData => "FiveMDataSecondServerData",
        _ => throw new InvalidOperationException($"No name for {option}")
    });

    /// <summary>What the user notices after clearing it.</summary>
    public string Description => _localizer.Get(Option switch
    {
        FiveMDataOption.ServerCache or FiveMDataOption.SecondClientServerCache => "FiveMDataServerCacheDescription",
        FiveMDataOption.FiveMCache => "FiveMDataFiveMCacheDescription",
        FiveMDataOption.BrowserCache or FiveMDataOption.SecondClientBrowserCache => "FiveMDataBrowserCacheDescription",
        FiveMDataOption.Logs => "FiveMDataLogsDescription",
        FiveMDataOption.CrashReports => "FiveMDataCrashReportsDescription",
        FiveMDataOption.BrowserData or FiveMDataOption.SecondClientBrowserData => "FiveMDataBrowserDataDescription",
        FiveMDataOption.Keybinds => "FiveMDataKeybindsDescription",
        FiveMDataOption.FiveMSettings => "FiveMDataSettingsDescription",
        FiveMDataOption.GraphicsSettings => "FiveMDataGraphicsDescription",
        FiveMDataOption.SavedServerData or FiveMDataOption.SecondClientSavedServerData => "FiveMDataServerDataDescription",
        _ => throw new InvalidOperationException($"No description for {Option}")
    });

    /// <summary>Whether a backup is made first or it is gone for good.</summary>
    public string RestoreNote => _localizer.Get(
        Option.NeedsBackup() ? "FiveMDataRestorable" : "FiveMDataNotRestorable");

    /// <summary>Null while it is being measured.</summary>
    public long? Bytes
    {
        get => _bytes;
        internal set
        {
            _bytes = value;
            IsSelected &= CanSelect;
            Raise(string.Empty);
        }
    }

    public string SizeText => _bytes switch
    {
        null => _localizer.Get("FiveMDataCalculating"),
        0 => _localizer.Get("FiveMDataNothing"),
        { } bytes => ByteSize.Format(bytes, _localizer.Culture())
    };

    public bool CanSelect => _bytes > 0 && !_isLocked;

    /// <summary>True while a clean runs: the choice it is working on cannot change.</summary>
    internal bool IsLocked
    {
        set
        {
            _isLocked = value;
            Raise(nameof(CanSelect));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            Raise(nameof(IsSelected));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // An empty name re-reads every property (a new size, another language).
    internal void RaiseTexts() => Raise(string.Empty);

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
