using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using FiveMServerLauncher.Configuration;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Domain.Exceptions;
using FiveMServerLauncher.Launch;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private static readonly GameClient[] OpenCandidates = [GameClient.FiveM, GameClient.FiveMEnhanced, GameClient.RedM];

    private readonly ServerResolver _resolver;
    private readonly GameLauncher _launcher;
    private readonly IServerRepository _serverRepository;
    private readonly ExternalAppPreparer _preparer;
    private readonly IClientInstallLocator _installLocator;
    private readonly ConfigurationRepository _settingsRepository;
    private readonly IServerEnrichmentService _enrichment;
    private readonly ICfxStatusService _cfxStatus;
    private readonly ILocalizer _localizer;
    private readonly object _captureGate = new();
    private readonly List<Task> _pendingCaptures = [];
    private LanguageSettingOption _selectedLanguageOption;

    private LauncherSettings _settings;
    private readonly IReleaseFeed? _releaseFeed;
    private readonly IUpdateApplier? _updateApplier;
    private readonly ShortcutDependencies? _shortcuts;
    private readonly LauncherSchemeRegistrar? _webLinks;
    private readonly ISystemAnimationSetting? _systemAnimations;
    private readonly IClipboardService? _clipboard;
    private LauncherUpdate? _latestUpdate;
    private bool _isUpdateAvailable;
    private bool _isUpdateInProgress;
    private bool _isUpdateFailed;
    private bool _isCheckingForUpdates;
    private UpdateCheckOutcome _updateCheckOutcome;

    private string _serverAddress = string.Empty;
    private string _statusText = string.Empty;
    private bool _isBusy;
    private SavedServerItem? _selectedServer;
    private InstalledClientOption? _preferredClientOption;

    public MainViewModel(
        ServerResolver resolver,
        GameLauncher launcher,
        IServerRepository serverRepository,
        ExternalAppPreparer preparer,
        IClientInstallLocator installLocator,
        ConfigurationRepository settingsRepository,
        IServerEnrichmentService enrichment,
        ICfxStatusService cfxStatus,
        ServerBrowserViewModel browserViewModel,
        ILocalizer localizer,
        TimeSpan? refreshCooldown = null,
        CancellationToken? cancellationToken = null,
        IReleaseFeed? releaseFeed = null,
        IUpdateApplier? updateApplier = null,
        ShortcutDependencies? shortcuts = null,
        LauncherSchemeRegistrar? webLinks = null,
        ISystemAnimationSetting? systemAnimations = null,
        IClipboardService? clipboard = null,
        IFiveMDataCleaner? dataCleaner = null)
    {
        _resolver = resolver;
        _launcher = launcher;
        _serverRepository = serverRepository;
        _preparer = preparer;
        _installLocator = installLocator;
        _settingsRepository = settingsRepository;
        _enrichment = enrichment;
        _cfxStatus = cfxStatus;
        _localizer = localizer;
        Browser = browserViewModel;
        FiveMData = new FiveMDataViewModel(localizer, dataCleaner);
        _refreshCooldown = refreshCooldown ?? DefaultRefreshCooldown;
        _cancellationToken = cancellationToken ?? CancellationToken.None;
        _releaseFeed = releaseFeed;
        _updateApplier = updateApplier;
        _shortcuts = shortcuts;
        _webLinks = webLinks;
        _systemAnimations = systemAnimations;
        _clipboard = clipboard;
        if (_systemAnimations is not null)
        {
            _systemAnimations.Changed += (_, _) =>
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMotionEnabled)));
        }

        _settings = settingsRepository.Load();
        LanguageOptions = BuildLanguageOptions();
        _selectedLanguageOption = LanguageOptions.FirstOrDefault(o => o.Tag == _settings.Language)
            ?? LanguageOptions[0];
        // Subscribed before SetLanguage: applying the persisted language raises
        // LanguageChanged, and the option labels are localized strings built from
        // it — subscribing afterwards would leave them in the previous language.
        _localizer.LanguageChanged += OnLanguageChanged;
        _localizer.SetLanguage(_settings.Language);
        StatusText = _localizer.Get("StatusReady");
        FiveMStatus = new CfxStatusItem(GameClient.FiveM, _localizer);
        FiveMEnhancedStatus = new CfxStatusItem(GameClient.FiveMEnhanced, _localizer);
        RedMStatus = new CfxStatusItem(GameClient.RedM, _localizer);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, CanConnect, OnCommandFailed);
        DeleteServerCommand = new RelayCommand(DeleteServer);
        CreateDesktopShortcutCommand = new RelayCommand(CreateDesktopShortcut);
        MoveServerUpCommand = new RelayCommand(p => MoveServerBy(p as SavedServerItem, -1), () => IsReorderAvailable);
        MoveServerDownCommand = new RelayCommand(p => MoveServerBy(p as SavedServerItem, 1), () => IsReorderAvailable);
        CopyAddressCommand = new RelayCommand(CopyAddress);
        OpenClientCommand = new AsyncRelayCommand(OpenClientAsync, CanOpenClient, OnCommandFailed);
        ChoosePreferredClientCommand = new RelayCommand(ChoosePreferredClient);
        NavigateCommand = new AsyncRelayCommand(
            p => p is AppPage page ? NavigateAsync(page) : Task.CompletedTask, onError: OnCommandFailed);
        OpenAddServerDialogCommand = new RelayCommand(OpenAddServerDialog);
        OpenEditServerDialogCommand = new RelayCommand(OpenEditServerDialog);
        SaveServerDialogCommand = new AsyncRelayCommand(SaveServerDialogAsync, onError: OnCommandFailed);
        CancelServerDialogCommand = new RelayCommand(CloseServerDialog);
        ConfirmCommand = new RelayCommand(ConfirmPendingAction);
        CancelConfirmCommand = new RelayCommand(CloseConfirm);
        RefreshServersCommand = new AsyncRelayCommand(RefreshServersAsync, () => !IsRefreshingServers, OnCommandFailed);
        ConnectBrowserServerCommand = new AsyncRelayCommand(p => ConnectFromBrowserAsync((ServerBrowserItem)p!), () => !IsBusy, onError: OnCommandFailed);
        SaveBrowserServerCommand = new RelayCommand(p =>
        {
            if (p is ServerBrowserItem item)
            {
                SaveBrowserServer(item);
            }
        });
        DevLaunchCommand = new AsyncRelayCommand((object? secondClient) => DevLaunchAsync(secondClient is true), () => !IsBusy, OnCommandFailed);
        UpdateCommand = new AsyncRelayCommand(ApplyUpdateAsync, CanApplyUpdate, OnCommandFailed);
        CheckForUpdatesCommand = new AsyncRelayCommand(CheckForUpdatesAsync, CanCheckForUpdates, OnCommandFailed);
        ClearFiveMDataCommand = new RelayCommand(ClearFiveMData, () => !IsBusy && FiveMData.HasSelection);
        RestoreFiveMDataCommand = new RelayCommand(row => RestoreFiveMData((FiveMDataBackupRow)row!), () => !IsBusy);
        DismissUpdateCommand = new RelayCommand(DismissUpdate, CanDismissUpdate);

        SavedServers = new ObservableCollection<SavedServerItem>(
            serverRepository.GetAll().Select(ToItem));
        SavedServersView = CollectionViewSource.GetDefaultView(SavedServers);
        SavedServersView.Filter = MatchesServerSearch;
        foreach (var row in SavedServers)
        {
            row.PropertyChanged += SavedServerRow_PropertyChanged;
        }

        SavedServers.CollectionChanged += SavedServers_CollectionChanged;
        AvailableOpenClients = new ObservableCollection<InstalledClientOption>();
        UpdateRowMoveStates();
        EnsureSelection();

        CfxStatuses = [FiveMStatus, FiveMEnhancedStatus, RedMStatus];
    }

    public ICommand ConnectCommand { get; }

    public ICommand DeleteServerCommand { get; }

    public ICommand CreateDesktopShortcutCommand { get; }

    public ICommand MoveServerUpCommand { get; }

    public ICommand MoveServerDownCommand { get; }

    public ICommand CopyAddressCommand { get; }

    private SavedServerFilter _serverFilter;

    // The Servers page's All / Online / Offline chips; composes with the search text in
    // the one collection view.
    public SavedServerFilter ServerFilter
    {
        get => _serverFilter;
        set
        {
            if (SetProperty(ref _serverFilter, value))
            {
                RefreshSavedServersView();
            }
        }
    }

    // The chip counts are over the whole saved list (the search does not change them);
    // Offline is every row that is not online, including the never-listed ones.
    public int AllServerCount => SavedServers.Count;

    public int OnlineServerCount => SavedServers.Count(server => server.Online);

    public int OfflineServerCount => AllServerCount - OnlineServerCount;

    public bool HasNoSavedServers => SavedServers.Count == 0;

    public bool HasNoServerMatch => SavedServers.Count > 0 && SavedServersView.IsEmpty;

    // Reordering is a whole-list operation, so it is only available when the visible
    // order is the real order: no search text and the All chip (a filtered view is a
    // non-contiguous subset, where "move down one" would mean two real positions) and
    // more than one row to swap.
    public bool IsReorderAvailable => SavedServers.Count > 1
                                      && string.IsNullOrWhiteSpace(_serverSearchText)
                                      && _serverFilter == SavedServerFilter.All;

    public ICommand OpenClientCommand { get; }

    public ICommand ChoosePreferredClientCommand { get; }

    public ICommand OpenAddServerDialogCommand { get; }

    public ICommand OpenEditServerDialogCommand { get; }

    public ICommand SaveServerDialogCommand { get; }

    public ICommand CancelServerDialogCommand { get; }

    public ICommand ConfirmCommand { get; }

    public ICommand CancelConfirmCommand { get; }

    public ICommand RefreshServersCommand { get; }

    public ServerBrowserViewModel Browser { get; }

    public FiveMDataViewModel FiveMData { get; }

    public ICommand ClearFiveMDataCommand { get; }

    /// <summary>Parameter: the <see cref="FiveMDataBackupRow"/> to restore.</summary>
    public ICommand RestoreFiveMDataCommand { get; }

    public ICommand ConnectBrowserServerCommand { get; }

    public ICommand SaveBrowserServerCommand { get; }

    public ICommand UpdateCommand { get; }

    public ICommand DismissUpdateCommand { get; }

    public ICommand CheckForUpdatesCommand { get; }

    private SettingsTab _settingsTab = SettingsTab.General;

    /// <summary>The Settings page's open tab (session-only; survives page switches).</summary>
    public SettingsTab SettingsTab
    {
        get => _settingsTab;
        set
        {
            if (SetProperty(ref _settingsTab, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsGeneralSettingsTab)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDevModeSettingsTab)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFiveMDataSettingsTab)));
                OpenFiveMDataWhenShown();
            }
        }
    }

    public bool IsGeneralSettingsTab => SettingsTab == SettingsTab.General;

    public bool IsDevModeSettingsTab => SettingsTab == SettingsTab.DevMode;

    public bool IsFiveMDataSettingsTab => SettingsTab == SettingsTab.FiveMData;

    // Measuring reads tens of thousands of files, so only while the tab is really on screen.
    private void OpenFiveMDataWhenShown()
    {
        if (IsSettingsPage && IsFiveMDataSettingsTab)
        {
            _ = FiveMData.OpenAsync();
        }
    }

    private void ClearFiveMData()
    {
        OpenConfirm(
            FiveMData.ConfirmationText,
            () => RunFiveMDataWork(FiveMData.ClearAsync),
            isDestructive: FiveMData.IsResetSelected);
    }

    private void RestoreFiveMData(FiveMDataBackupRow row)
    {
        RequestDestructiveConfirmation(
            FiveMData.RestoreConfirmationText(row),
            () => RunFiveMDataWork(() => FiveMData.RestoreAsync(row)));
    }

    // A tray or web link connect may have started behind the question.
    private void RunFiveMDataWork(Func<Task> work)
    {
        if (!IsBusy)
        {
            _ = RunBusyFlowAsync(work);
        }
    }

    private AppPage _currentPage = AppPage.Servers;

    /// <summary>
    /// The whole navigation state: the shell shows exactly this page. The browser view
    /// model is never rebuilt, so its filters, sort, search and rows survive a switch.
    /// </summary>
    public AppPage CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                Browser.SetShown(value == AppPage.Browse);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsServersPage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsBrowsePage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSettingsPage)));
                OpenFiveMDataWhenShown();
            }
        }
    }

    public bool IsServersPage => CurrentPage == AppPage.Servers;

    public bool IsBrowsePage => CurrentPage == AppPage.Browse;

    public bool IsSettingsPage => CurrentPage == AppPage.Settings;

    /// <summary>Parameter: the <see cref="AppPage"/> to show.</summary>
    public ICommand NavigateCommand { get; }

    public async Task NavigateAsync(AppPage page)
    {
        CurrentPage = page;

        if (page == AppPage.Browse)
        {
            await Browser.EnsureLoadedAsync();
        }
    }

    public Task ConnectFromBrowserAsync(ServerBrowserItem item) =>
        ConnectOnServersPageAsync(Domain.ServerAddress.FromCfxId(item.CfxId));

    // Rebuilt every time the tray menu opens, from the full saved list (never the
    // search-filtered view), so it follows adds, removes, reorders and renames for free.
    public IReadOnlyList<TrayMenuEntry> BuildTrayMenu() => TrayMenu.Build(SavedServers, IsBusy, _localizer);

    public async Task HandleForwardedConnectAsync(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return;
        }

        await ConnectOnServersPageAsync(address);
    }

    // A connect started away from the Servers page (browser row, web link, shortcut, tray)
    // shows that page first: its status line is where the outcome is reported. While
    // another connect (or client launch) runs it is ignored, never queued.
    private async Task ConnectOnServersPageAsync(string address)
    {
        if (IsBusy)
        {
            return;
        }

        CurrentPage = AppPage.Servers;
        ServerAddress = address;
        await ConnectAsync();
    }

    private bool _isRefreshingServers;

    private static readonly TimeSpan DefaultRefreshCooldown = TimeSpan.FromSeconds(15);
    private readonly TimeSpan _refreshCooldown;
    private readonly CancellationToken _cancellationToken;

    public bool IsRefreshingServers
    {
        get => _isRefreshingServers;
        private set => SetProperty(ref _isRefreshingServers, value);
    }

    private async Task RefreshServersAsync()
    {
        IsRefreshingServers = true;

        try
        {
            await RefreshServerInfoAsync(forceRefresh: true, _cancellationToken);
        }
        catch (Exception)
        {
            // A failed manual refresh leaves rows untouched.
        }

        // Keep the command disabled for the shared cooldown so the expensive
        // catalog download can't be spammed (scrolling must not re-enable it).
        if (await Cooldown.ElapseAsync(_refreshCooldown, _cancellationToken))
        {
            IsRefreshingServers = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private SavedServerItem? _editingServer;
    private bool _isServerDialogOpen;
    private string _dialogServerName = string.Empty;
    private string _dialogServerAddress = string.Empty;
    private bool _dialogRequiresSteam;
    private bool _dialogRequiresDiscord;
    private string _dialogError = string.Empty;
    private string _dialogCfxId = string.Empty;
    private int? _dialogGameBuild;
    private int? _dialogPureMode;
    private GameClient? _dialogGameClient;
    private bool _isDialogLocalhost;
    private bool _isConfirmOpen;
    private string _confirmText = string.Empty;
    private Action? _pendingConfirmAction;
    private bool _isConfirmDestructive;

    public SavedServerItem? EditingServer
    {
        get => _editingServer;
        private set
        {
            if (SetProperty(ref _editingServer, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ServerDialogTitle)));
            }
        }
    }

    public bool IsServerDialogOpen
    {
        get => _isServerDialogOpen;
        private set => SetProperty(ref _isServerDialogOpen, value);
    }

    public string ServerDialogTitle => EditingServer is null
        ? _localizer.Get("DialogNewServer")
        : _localizer.Get("DialogEditServer");

    public string DialogError
    {
        get => _dialogError;
        private set => SetProperty(ref _dialogError, value);
    }

    public string DialogServerName
    {
        get => _dialogServerName;
        set => SetProperty(ref _dialogServerName, value);
    }

    public string DialogServerAddress
    {
        get => _dialogServerAddress;
        set
        {
            if (SetProperty(ref _dialogServerAddress, value))
            {
                UpdateIsDialogLocalhost();
            }
        }
    }

    public bool IsDialogLocalhost
    {
        get => _isDialogLocalhost;
        private set => SetProperty(ref _isDialogLocalhost, value);
    }

    public bool IsConfirmOpen
    {
        get => _isConfirmOpen;
        private set => SetProperty(ref _isConfirmOpen, value);
    }

    public string ConfirmText
    {
        get => _confirmText;
        private set => SetProperty(ref _confirmText, value);
    }

    // True while the open confirmation guards an action that destroys data (delete): the
    // view draws its confirm button in the danger style.
    public bool IsConfirmDestructive
    {
        get => _isConfirmDestructive;
        private set => SetProperty(ref _isConfirmDestructive, value);
    }

    public void RequestConfirmation(string text, Action onConfirm) =>
        OpenConfirm(text, onConfirm, isDestructive: false);

    public void RequestDestructiveConfirmation(string text, Action onConfirm) =>
        OpenConfirm(text, onConfirm, isDestructive: true);

    private void OpenConfirm(string text, Action onConfirm, bool isDestructive)
    {
        _pendingConfirmAction = onConfirm;
        ConfirmText = text;
        IsConfirmDestructive = isDestructive;
        IsConfirmOpen = true;
    }

    private void ConfirmPendingAction()
    {
        var action = _pendingConfirmAction;
        CloseConfirm();
        action?.Invoke();
    }

    private void CloseConfirm()
    {
        _pendingConfirmAction = null;
        IsConfirmOpen = false;
    }

    public string DialogCfxId
    {
        get => _dialogCfxId;
        set => SetProperty(ref _dialogCfxId, value);
    }

    public int? DialogGameBuild
    {
        get => _dialogGameBuild;
        set
        {
            if (SetProperty(ref _dialogGameBuild, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DialogGameBuildOptions)));
            }
        }
    }

    public IReadOnlyList<GameBuildOption> DialogGameBuildOptions =>
        DialogGameClient is GameClient game
            ? GameBuilds.Options(game, _dialogGameBuild, _localizer.Get("GameClientNone"), _gameBuildData)
            : [];

    public bool IsDialogGameBuildEnabled => DialogGameClient is GameClient game && GameBuilds.SupportsBuildSelection(game);

    public int? DialogPureMode
    {
        get => _dialogPureMode;
        set => SetProperty(ref _dialogPureMode, value);
    }

    public GameClient? DialogGameClient
    {
        get => _dialogGameClient;
        set
        {
            if (SetProperty(ref _dialogGameClient, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DialogGameBuildOptions)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDialogGameBuildEnabled)));
            }
        }
    }

    public IReadOnlyList<GameClientOption> DialogGameClientOptions =>
        [
            new(null, _localizer.Get("GameClientNone")),
            new(GameClient.FiveM, InstalledClientOption.DisplayNameOf(GameClient.FiveM)),
            new(GameClient.FiveMEnhanced, InstalledClientOption.DisplayNameOf(GameClient.FiveMEnhanced)),
            new(GameClient.RedM, InstalledClientOption.DisplayNameOf(GameClient.RedM))
        ];


    private void UpdateIsDialogLocalhost()
    {
        var trimmed = _dialogServerAddress.Trim();
        IsDialogLocalhost = trimmed.Length > 0 && Domain.ServerAddress.IsLoopbackAddress(trimmed);
    }

    public bool DialogRequiresSteam
    {
        get => _dialogRequiresSteam;
        set => SetProperty(ref _dialogRequiresSteam, value);
    }

    public bool DialogRequiresDiscord
    {
        get => _dialogRequiresDiscord;
        set => SetProperty(ref _dialogRequiresDiscord, value);
    }

    private GameClient _devClient = GameClient.FiveM;
    private GameBuildData? _gameBuildData;

    /// <summary>
    /// The session-only Dev mode target: Legacy FiveM or RedM (the segmented control's
    /// two values); any other client is refused.
    /// </summary>
    public GameClient DevClient
    {
        get => _devClient;
        set
        {
            if (value is not (GameClient.FiveM or GameClient.RedM))
            {
                return;
            }

            if (SetProperty(ref _devClient, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevGameBuildOptions)));
            }
        }
    }

    public int? DevGameBuild
    {
        get => _settings.DevGameBuild;
        set
        {
            if (_settings.DevGameBuild == value)
            {
                return;
            }

            var previous = _settings.DevGameBuild;
            _settings.DevGameBuild = value;
            TrySaveSettings(() => _settings.DevGameBuild = previous);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevGameBuild)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevGameBuildOptions)));
        }
    }

    public IReadOnlyList<GameBuildOption> DevGameBuildOptions =>
        GameBuilds.Options(DevClient, _settings.DevGameBuild, _localizer.Get("GameClientNone"), _gameBuildData);

    public void SetGameBuildData(GameBuildData data)
    {
        _gameBuildData = data;

        foreach (var item in SavedServers)
        {
            item.SetGameBuildData(data);
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevGameBuildOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DialogGameBuildOptions)));
    }

    public int? DevPureMode
    {
        get => _settings.DevPureMode;
        set
        {
            if (_settings.DevPureMode == value)
            {
                return;
            }

            var previous = _settings.DevPureMode;
            _settings.DevPureMode = value;
            TrySaveSettings(() => _settings.DevPureMode = previous);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevPureMode)));
        }
    }

    public ICommand DevLaunchCommand { get; }
    public Task DevLaunchAsync(bool secondClient)
    {
        return RunBusyFlowAsync(async () =>
        {
            var options = FiveMLaunchOptions.Create(
                address: null,
                gameClient: DevClient,
                gameBuild: _settings.DevGameBuild,
                pureMode: _settings.DevPureMode,
                secondClient: secondClient);

            var result = await _launcher.OpenAsync(options);
            StatusText = Describe(result);
        });
    }

    public ObservableCollection<SavedServerItem> SavedServers { get; }

    public ICollectionView SavedServersView { get; }

    private string _serverSearchText = string.Empty;

    public string ServerSearchText
    {
        get => _serverSearchText;
        set
        {
            if (SetProperty(ref _serverSearchText, value))
            {
                RefreshSavedServersView();
            }
        }
    }

    private bool MatchesServerSearch(object item)
    {
        var server = (SavedServerItem)item;

        var matchesChip = _serverFilter switch
        {
            SavedServerFilter.Online => server.Online,
            SavedServerFilter.Offline => !server.Online,
            _ => true
        };

        return matchesChip
               && (string.IsNullOrWhiteSpace(_serverSearchText)
                   || server.Name.Contains(_serverSearchText, StringComparison.OrdinalIgnoreCase)
                   || server.Address.Contains(_serverSearchText, StringComparison.OrdinalIgnoreCase));
    }

    // The search text or the chip changed: re-filter, then the reorder gates reopen (or
    // close) and the selection moves only if it was filtered away.
    private void RefreshSavedServersView()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsReorderAvailable)));
        UpdateRowMoveStates();
        RefilterSavedServers();
    }

    private void RefilterSavedServers()
    {
        SavedServersView.Refresh();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNoServerMatch)));
        EnsureSelection();
    }

    private void SavedServers_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var row in e.OldItems?.OfType<SavedServerItem>() ?? [])
        {
            row.PropertyChanged -= SavedServerRow_PropertyChanged;
        }

        foreach (var row in e.NewItems?.OfType<SavedServerItem>() ?? [])
        {
            row.PropertyChanged += SavedServerRow_PropertyChanged;
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNoSavedServers)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNoServerMatch)));
        RaiseServerCounts();
    }

    // Presence moves a row between Online and Offline: the counts follow, and so does
    // the view when a chip other than All is showing.
    private void SavedServerRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SavedServerItem.Online))
        {
            return;
        }

        RaiseServerCounts();

        if (_serverFilter != SavedServerFilter.All)
        {
            RefilterSavedServers();
        }
    }

    private void RaiseServerCounts()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AllServerCount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OnlineServerCount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OfflineServerCount)));
    }

    private List<SavedServerItem> VisibleServers() => SavedServersView.Cast<SavedServerItem>().ToList();

    // The page always has a selected server while it shows rows: a selection that is
    // still visible stays, otherwise the visible row at preferredIndex (clamped) — the
    // first on start, the neighbour after a delete — and none only when nothing shows.
    private void EnsureSelection(int preferredIndex = 0)
    {
        var visible = VisibleServers();

        if (_selectedServer is not null && visible.Contains(_selectedServer))
        {
            return;
        }

        SelectServer(visible.Count == 0 ? null : visible[Math.Clamp(preferredIndex, 0, visible.Count - 1)]);
    }

    private void CopyAddress(object? parameter)
    {
        if (_clipboard is null || (parameter as SavedServerItem ?? SelectedServer) is not { } server)
        {
            return;
        }

        StatusText = _localizer.Get(_clipboard.TrySetText(server.Address) ? "StatusAddressCopied" : "StatusCopyFailed");
    }

    public ObservableCollection<InstalledClientOption> AvailableOpenClients { get; }

    public CfxStatusItem FiveMStatus { get; }

    public CfxStatusItem FiveMEnhancedStatus { get; }

    public CfxStatusItem RedMStatus { get; }

    public IReadOnlyList<CfxStatusItem> CfxStatuses { get; }

    public bool HasInstalledClients => AvailableOpenClients.Count > 0;

    // The open-client button's label: what its main part does.
    public string OpenClientLabel => PreferredClientOption is { } option
        ? _localizer.Format("OpenClientButton", option.DisplayName)
        : _localizer.Get("OpenClientNone");

    public IReadOnlyList<LanguageSettingOption> LanguageOptions { get; private set; }

    public LanguageSettingOption SelectedLanguageOption
    {
        get => _selectedLanguageOption;
        set
        {
            if (value is null || ReferenceEquals(_selectedLanguageOption, value))
            {
                return;
            }

            var previousOption = _selectedLanguageOption;
            var previousTag = _settings.Language;
            _selectedLanguageOption = value;
            _settings.Language = value.Tag;
            var saved = TrySaveSettings(() =>
            {
                _selectedLanguageOption = previousOption;
                _settings.Language = previousTag;
            });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedLanguageOption)));

            if (saved)
            {
                _localizer.SetLanguage(value.Tag);
            }
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var selectedTag = _selectedLanguageOption.Tag;
        LanguageOptions = BuildLanguageOptions();
        _selectedLanguageOption = LanguageOptions.FirstOrDefault(o => o.Tag == selectedTag)
            ?? LanguageOptions[0];

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedLanguageOption)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ServerDialogTitle)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DialogGameClientOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DevGameBuildOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DialogGameBuildOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UpdateBannerText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UpdateCheckText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpenClientLabel)));
    }

    private IReadOnlyList<LanguageSettingOption> BuildLanguageOptions()
    {
        var options = new List<LanguageSettingOption> { new(null, _localizer.Get("LanguageSystemDefault")) };
        options.AddRange(_localizer.Languages.Select(l => new LanguageSettingOption(l.Tag, l.DisplayName)));
        return options;
    }

    public bool AutoLaunch
    {
        get => _settings.AutoLaunch;
        set => SetPersisted(_settings.AutoLaunch, value, v => _settings.AutoLaunch = v);
    }

    // A plain persisted setting: apply, save, and on a failed save revert to the old value
    // (TrySaveSettings reports the status); PropertyChanged fires either way so the
    // checkbox shows what the settings really hold.
    private void SetPersisted<T>(T current, T value, Action<T> apply, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
        {
            return;
        }

        apply(value);
        TrySaveSettings(() => apply(current));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// The persisted motion preference (its Settings UI arrives with the settings page).
    /// A failed save reverts it like any other setting.
    /// </summary>
    public InterfaceAnimations InterfaceAnimations
    {
        get => _settings.InterfaceAnimations;
        set
        {
            SetPersisted(_settings.InterfaceAnimations, value, v => _settings.InterfaceAnimations = v);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMotionEnabled)));
        }
    }

    /// <summary>
    /// Effective motion: the Default preference AND Windows' client-area animations on
    /// (an unwired system seam counts as on). The view binds the window-root motion switch
    /// to it; when false no storyboard runs.
    /// </summary>
    public bool IsMotionEnabled =>
        _settings.InterfaceAnimations == InterfaceAnimations.Default
        && (_systemAnimations?.IsEnabled ?? true);

    /// <summary>
    /// The remembered window size, position and maximized state. The window sets it on
    /// close and when its state changes; a failed save reverts it like any other setting.
    /// </summary>
    public WindowPlacement? WindowPlacement
    {
        get => _settings.Window;
        set => SetPersisted(_settings.Window, value, v => _settings.Window = v);
    }

    // Read by the tray window controller on every minimize; Settings checkbox.
    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set => SetPersisted(_settings.MinimizeToTray, value, v => _settings.MinimizeToTray = v);
    }

    /// <summary>
    /// Opt-in cfxlauncher:// registration. The registry change runs first (a refusal or
    /// fault reverts with its own status); a settings save failure then undoes it
    /// best-effort, so registry and setting never disagree. Unwired registrar = persist only.
    /// </summary>
    public bool WebLinks
    {
        get => _settings.WebLinks;
        set
        {
            if (_settings.WebLinks == value)
            {
                return;
            }

            if (!ApplyWebLinks(value))
            {
                StatusText = _localizer.Get("StatusWebLinksFailed");
            }
            else
            {
                _settings.WebLinks = value;
                TrySaveSettings(() =>
                {
                    _settings.WebLinks = !value;
                    ApplyWebLinks(!value);
                });
            }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WebLinks)));
        }
    }

    private bool ApplyWebLinks(bool enabled)
    {
        return _webLinks is not { } registrar || (enabled ? registrar.TryEnable() : registrar.TryDisable());
    }

    // The ONE preferred-client state: the Settings control and the open-client button's
    // dropdown both edit it, and the button's main part opens it.
    public InstalledClientOption? PreferredClientOption
    {
        get => _preferredClientOption;
        set
        {
            if (ReferenceEquals(_preferredClientOption, value) || value is null)
            {
                return;
            }

            var previousOption = _preferredClientOption;
            var previousClient = _settings.PreferredClient;
            _preferredClientOption = value;
            _settings.PreferredClient = value.Client;
            TrySaveSettings(() =>
            {
                _preferredClientOption = previousOption;
                _settings.PreferredClient = previousClient;
            });
            RaisePreferredClientChanged();
        }
    }

    public SavedServerItem? SelectedServer
    {
        get => _selectedServer;
        set
        {
            // A list deselect (Ctrl+click) never leaves the page without a server: the
            // still-visible selection stays and is re-announced so the list re-selects it.
            // A null for a row that left the view (deleted, filtered) is accepted.
            if (value is null && _selectedServer is not null && SavedServersView.Contains(_selectedServer))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedServer)));
                return;
            }

            SelectServer(value);
        }
    }

    private void SelectServer(SavedServerItem? value)
    {
        if (ReferenceEquals(_selectedServer, value))
        {
            return;
        }

        _selectedServer = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedServer)));

        if (value is not null)
        {
            ServerAddress = value.Address;
        }
    }

    private void OpenAddServerDialog(object? _)
    {
        OpenAddServerDialog();
    }

    private void OpenAddServerDialog()
    {
        EditingServer = null;
        DialogServerName = string.Empty;
        DialogServerAddress = string.Empty;
        DialogRequiresSteam = false;
        DialogRequiresDiscord = false;
        DialogCfxId = string.Empty;
        DialogGameBuild = null;
        DialogPureMode = null;
        DialogGameClient = null;
        DialogError = string.Empty;
        IsServerDialogOpen = true;
    }

    public void SaveBrowserServer(ServerBrowserItem item)
    {
        if (item.IsSaved)
        {
            return;
        }

        SavedServer savedServer;
        try
        {
            // The cfx id is the durable connect address: a saved browser server keeps working
            // when the server moves host, unlike its raw connect endpoint.
            savedServer = SavedServer.Create(
                item.Name, Domain.ServerAddress.FromCfxId(item.CfxId), cfxId: item.CfxId);
        }
        catch (ArgumentException)
        {
            return;
        }

        if (_serverRepository.FindByAddress(savedServer.Address) is not null
            || _serverRepository.FindByCfxId(item.CfxId) is not null)
        {
            item.SetSaved(true);
            return;
        }

        if (AddSavedServerRow(savedServer) is not null)
        {
            item.SetSaved(true);
        }
    }

    // The added row, or null when the store refused it.
    private SavedServerItem? AddSavedServerRow(SavedServer savedServer)
    {
        if (!PersistOrReport(() => _serverRepository.Add(savedServer)))
        {
            return null;
        }

        var row = ToItem(savedServer);
        SavedServers.Add(row);
        UpdateRowMoveStates();
        EnsureSelection();
        TryCaptureCfxId(row);
        return row;
    }

    private void OpenEditServerDialog(object? row)
    {
        if (row is not SavedServerItem item)
        {
            return;
        }

        EditingServer = item;
        DialogServerName = item.Name;
        DialogServerAddress = item.Address;
        DialogRequiresSteam = item.RequiresSteam;
        DialogRequiresDiscord = item.RequiresDiscord;
        DialogCfxId = item.CfxId ?? string.Empty;
        DialogGameBuild = item.GameBuild;
        DialogPureMode = item.PureMode;
        DialogGameClient = item.GameClient;
        DialogError = string.Empty;
        IsServerDialogOpen = true;
    }

    private void CloseServerDialog(object? _ = null)
    {
        IsServerDialogOpen = false;
        EditingServer = null;
    }

    private async Task SaveServerDialogAsync()
    {
        // A second press on an already saved (closed) dialog.
        if (!IsServerDialogOpen)
        {
            return;
        }

        var addressUnchanged = EditingServer is not null
            && string.Equals(EditingServer.Address, DialogServerAddress.Trim(), StringComparison.OrdinalIgnoreCase);

        string? cfxId;
        int? gameBuild = null;
        int? pureMode = null;
        GameClient? gameClient = null;

        if (IsDialogLocalhost)
        {
            var trimmedCfxId = DialogCfxId.Trim();
            cfxId = trimmedCfxId.Length > 0 ? trimmedCfxId : null;
            gameBuild = DialogGameBuild;
            pureMode = DialogPureMode;
            gameClient = DialogGameClient;
        }
        else
        {
            cfxId = addressUnchanged ? EditingServer!.CfxId : null;
        }

        SavedServer savedServer;

        try
        {
            savedServer = SavedServer.Create(
                DialogServerName,
                DialogServerAddress,
                DialogRequiresSteam,
                DialogRequiresDiscord,
                cfxId,
                gameBuild,
                pureMode,
                gameClient);
        }
        catch (ArgumentException)
        {
            DialogError = _localizer.Get("DialogInvalidNameOrAddress");
            return;
        }

        var conflicting = _serverRepository.FindByAddress(savedServer.Address);

        if (EditingServer is null)
        {
            if (conflicting is not null)
            {
                DialogError = _localizer.Get("DialogServerAlreadySaved");
                return;
            }

            if (AddSavedServerRow(savedServer) is not { } added)
            {
                DialogError = _localizer.Get("StatusSaveFailed");
                return;
            }

            if (SavedServersView.Contains(added))
            {
                SelectServer(added);
            }
        }
        else
        {
            if (conflicting is not null
                && !conflicting.MatchesAddress(EditingServer.Address))
            {
                DialogError = _localizer.Get("DialogServerAlreadySaved");
                return;
            }

            var oldRow = SavedServers.FirstOrDefault(s =>
                string.Equals(s.Address, EditingServer.Address, StringComparison.OrdinalIgnoreCase));

            var editedAddress = EditingServer.Address;

            // An edit that changes the address is still an edit, not a remove+add:
            // the server keeps its slot in the list and the store.
            var persisted = string.Equals(editedAddress, savedServer.Address, StringComparison.OrdinalIgnoreCase)
                ? PersistOrReport(() => _serverRepository.Update(savedServer))
                : PersistOrReport(() => _serverRepository.Replace(editedAddress, savedServer));

            if (!persisted)
            {
                DialogError = _localizer.Get("StatusSaveFailed");
                return;
            }

            if (oldRow is not null)
            {
                var wasSelected = ReferenceEquals(_selectedServer, oldRow);
                var visibleIndex = VisibleServers().IndexOf(oldRow);
                var index = SavedServers.IndexOf(oldRow);
                SavedServers.RemoveAt(index);
                var item = ToItem(savedServer);
                SavedServers.Insert(index, item);
                UpdateRowMoveStates();

                // The edited server stays the selected one (unless the edit filtered it away).
                if (wasSelected && SavedServersView.Contains(item))
                {
                    SelectServer(item);
                }

                EnsureSelection(Math.Max(visibleIndex, 0));
                TryCaptureCfxId(item);
            }
        }

        // Saved: the dialog closes now. The refresh below can take seconds, and by its end
        // the user may be typing into another dialog.
        StatusText = _localizer.Get("StatusServerSaved");
        CloseServerDialog();

        await WaitForPendingCapturesAsync();

        try
        {
            await RefreshServerInfoAsync(forceRefresh: true, _cancellationToken);
        }
        catch (Exception)
        {
            // Refresh failure must not fail the save itself.
        }
    }

    private void TryCaptureCfxId(SavedServerItem item)
    {
        if (_serverRepository.FindByAddress(item.Address)?.CfxId is not null)
        {
            return;
        }

        lock (_captureGate)
        {
            var capture = CaptureCfxIdAsync(item);
            _pendingCaptures.Add(capture);
            _ = capture.ContinueWith(t =>
            {
                lock (_captureGate)
                {
                    _pendingCaptures.Remove(capture);
                }
            }, TaskScheduler.Default);
        }
    }

    private async Task CaptureCfxIdAsync(SavedServerItem item)
    {
        try
        {
            var cfxId = await _enrichment.ResolveCfxIdAsync(item.Address);

            if (cfxId is null)
            {
                return;
            }

            var saved = _serverRepository.FindByAddress(item.Address);

            if (saved is null)
            {
                return;
            }

            var updated = SavedServer.Create(
                saved.Name, saved.Address, saved.RequiresSteam, saved.RequiresDiscord, cfxId,
                saved.GameBuild, saved.PureMode, saved.GameClient);
            _serverRepository.Update(updated);
            item.SetCfxId(cfxId);
        }
        catch (Exception ex) when (IsStoreFault(ex))
        {
            // A background capture has no one to tell; the id is simply captured next save.
        }
    }

    public async Task RefreshServerInfoAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Taken before the awaits: they let the user add, delete or reorder rows meanwhile.
        var rows = SavedServers.Where(row => row.HasCfxId).ToArray();
        var presence = await _enrichment.RefreshAsync(forceRefresh, rows.Select(row => row.CfxId!).ToHashSet());

        if (presence is null)
        {
            return;
        }

        foreach (var item in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var serverPresence = presence.TryGetValue(item.CfxId!, out var found)
                ? found
                : ServerPresence.Offline;

            item.ApplyPresence(serverPresence);

            // The snapshot either publishes the icon URL or proves there is none,
            // so the loop never needs to probe /single/ for it.
            if (serverPresence.IconUrl is null)
            {
                continue;
            }

            var icon = await _enrichment.GetIconAsync(serverPresence.IconUrl);

            if (icon is not null && item.Icon != icon)
            {
                item.SetIcon(icon);
            }
        }
    }

    public async Task RefreshCfxStatusAsync()
    {
        var statuses = await _cfxStatus.GetStatusesAsync();

        if (statuses is null)
        {
            return;
        }

        FiveMStatus.Apply(statuses.GetValueOrDefault(GameClient.FiveM, CfxStatus.Unknown));
        FiveMEnhancedStatus.Apply(statuses.GetValueOrDefault(GameClient.FiveMEnhanced, CfxStatus.Unknown));
        RedMStatus.Apply(statuses.GetValueOrDefault(GameClient.RedM, CfxStatus.Unknown));
    }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        private set => SetProperty(ref _isUpdateAvailable, value);
    }

    public bool IsUpdateInProgress
    {
        get => _isUpdateInProgress;
        private set => SetProperty(ref _isUpdateInProgress, value);
    }

    public bool IsUpdateFailed
    {
        get => _isUpdateFailed;
        private set => SetProperty(ref _isUpdateFailed, value);
    }

    public string UpdateBannerText => _latestUpdate is null
        ? string.Empty
        : _localizer.Format("UpdateBannerText", _latestUpdate.Tag);

    /// <summary>True while the startup or an on-demand update check waits on the feed.</summary>
    public bool IsCheckingForUpdates
    {
        get => _isCheckingForUpdates;
        private set
        {
            if (SetProperty(ref _isCheckingForUpdates, value))
            {
                // The button's gate is a CanExecute: re-ask it now, not on the next input.
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>The About row's line for the last on-demand check (empty: nothing to say).</summary>
    public string UpdateCheckText => _updateCheckOutcome switch
    {
        UpdateCheckOutcome.Checking => _localizer.Get("UpdateCheckChecking"),
        UpdateCheckOutcome.UpToDate => _localizer.Get("UpdateCheckUpToDate"),
        UpdateCheckOutcome.Failed => _localizer.Get("UpdateCheckFailed"),
        _ => string.Empty
    };

    private bool IsUpdateFeatureWired => _releaseFeed is not null && _updateApplier is not null;

    private bool CanCheckForUpdates()
    {
        return IsUpdateFeatureWired && !IsCheckingForUpdates && !IsUpdateInProgress;
    }

    /// <summary>
    /// Settings' Check for updates: the startup check on demand. A found update raises the
    /// same pill; the feed's null (its contract folds outage into "no update") reads as up
    /// to date; a throwing feed reads as could not check.
    /// </summary>
    public async Task CheckForUpdatesAsync()
    {
        if (!CanCheckForUpdates())
        {
            return;
        }

        SetUpdateCheckOutcome(UpdateCheckOutcome.Checking);
        var found = await TryCheckFeedAsync();
        SetUpdateCheckOutcome(found switch
        {
            null => UpdateCheckOutcome.Failed,
            true => UpdateCheckOutcome.None,
            false => UpdateCheckOutcome.UpToDate
        });
    }

    private void SetUpdateCheckOutcome(UpdateCheckOutcome outcome)
    {
        _updateCheckOutcome = outcome;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UpdateCheckText)));
    }

    private async Task CheckForUpdateAsync()
    {
        // Both seams or none: the check only runs when the whole update feature is wired
        // (nulls mean a test or embedding declined the feature). The startup check is
        // silent: it never writes the Settings row line.
        if (!IsUpdateFeatureWired)
        {
            return;
        }

        await TryCheckFeedAsync();
    }

    // true = an update was found (the pill shows), false = none, null = the feed threw.
    private async Task<bool?> TryCheckFeedAsync()
    {
        IsCheckingForUpdates = true;
        try
        {
            if (await _releaseFeed!.CheckForUpdateAsync() is not { } update)
            {
                return false;
            }

            _latestUpdate = update;
            IsUpdateFailed = false;
            IsUpdateAvailable = true;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UpdateBannerText)));
            return true;
        }
        catch (Exception)
        {
            // A failing update check never breaks startup and never shows a banner.
            return null;
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    public async Task ApplyUpdateAsync()
    {
        if (_latestUpdate is not { } update
            || _updateApplier is not { } applier
            || !CanApplyUpdate())
        {
            return;
        }

        IsUpdateAvailable = false;
        IsUpdateInProgress = true;

        try
        {
            // true means the applier relaunched and already exited the app — no state
            // change follows. false (or a throw) leaves a dismissable failed banner.
            if (!await applier.ApplyAsync(update))
            {
                IsUpdateInProgress = false;
                IsUpdateFailed = true;
            }
        }
        catch (Exception)
        {
            IsUpdateInProgress = false;
            IsUpdateFailed = true;
        }
    }

    private bool CanApplyUpdate()
    {
        return IsUpdateAvailable && !IsUpdateInProgress;
    }

    private bool CanDismissUpdate()
    {
        // Dismiss is a promise that nothing re-shows the banner this session; it is only
        // honest from the available/failed states. Mid-flight the handoff is underway and a
        // later failure would break that promise, so dismissal is refused.
        return !IsUpdateInProgress;
    }

    private void DismissUpdate()
    {
        if (!CanDismissUpdate())
        {
            return;
        }

        IsUpdateAvailable = false;
        IsUpdateInProgress = false;
        IsUpdateFailed = false;
    }

    public async Task WaitForPendingCapturesAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (_captureGate)
            {
                snapshot = _pendingCaptures.ToArray();
            }

            if (snapshot.Length == 0)
            {
                return;
            }

            await Task.WhenAll(snapshot);
        }
    }

    // Completed while the window is attended; a fresh, pending source while it is away
    // (minimized or inactive). The enrichment loop parks on it before every cycle, so an
    // unseen window downloads no catalog, and the return releases the parked cycle at once.
    private TaskCompletionSource _windowAttended = CompletedAttendance();

    private static TaskCompletionSource CompletedAttendance()
    {
        var attended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        attended.SetResult();
        return attended;
    }

    public void SetWindowAttended(bool attended)
    {
        var current = Volatile.Read(ref _windowAttended);

        if (attended)
        {
            current.TrySetResult();
        }
        else if (current.Task.IsCompleted)
        {
            Volatile.Write(
                ref _windowAttended,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }
    }

    public async Task RunEnrichmentLoopAsync(
        CancellationToken cancellationToken,
        TimeSpan? cadence = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var interval = cadence ?? TimeSpan.FromMinutes(1);
        var wait = delay ?? ((duration, token) => Task.Delay(duration, token));

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Volatile.Read(ref _windowAttended).Task.WaitAsync(cancellationToken);
                await RefreshServerInfoAsync(cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await RefreshCfxStatusAsync();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
            }

            try
            {
                await wait(interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public string ServerAddress
    {
        get => _serverAddress;
        set => SetProperty(ref _serverAddress, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    // The last-resort entry point for the composition root's unhandled-exception hooks:
    // the app stays up and says so in one generic line (no log file by design).
    public void ReportUnexpectedError()
    {
        StatusText = _localizer.Get("StatusUnexpectedError");
    }

    // Every async command's swallowed fault lands here: the app stays up (AsyncRelayCommand
    // never throws) and the status line says something went wrong.
    private void OnCommandFailed(Exception exception)
    {
        ReportUnexpectedError();
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            SetProperty(ref _isBusy, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private SavedServerItem ToItem(SavedServer savedServer)
    {
        SavedServerItem item = null!;

        item = new SavedServerItem(
            savedServer.Name,
            savedServer.Address,
            savedServer.RequiresSteam,
            savedServer.RequiresDiscord,
            () => PersistServer(item),
            _localizer,
            savedServer.CfxId,
            savedServer.GameBuild,
            savedServer.PureMode,
            savedServer.GameClient,
            _gameBuildData);

        return item;
    }

    private void PersistServer(SavedServerItem item)
    {
        PersistOrReport(() => _serverRepository.Update(SavedServer.Create(
            item.Name, item.Address, item.RequiresSteam, item.RequiresDiscord, item.CfxId,
            item.GameBuild, item.PureMode, item.GameClient)));
    }

    private void DeleteServer(object? parameter)
    {
        var server = parameter as SavedServerItem ?? SelectedServer;

        if (server is null)
        {
            return;
        }

        RequestDestructiveConfirmation(
            _localizer.Format("ConfirmDeleteServerText", server.Name),
            () => RemoveServer(server));
    }

    private void RemoveServer(SavedServerItem server)
    {
        if (!PersistOrReport(() => _serverRepository.Remove(server.Address)))
        {
            return;
        }

        var visibleIndex = VisibleServers().IndexOf(server);
        SavedServers.Remove(server);
        UpdateRowMoveStates();
        EnsureSelection(Math.Max(visibleIndex, 0));
    }

    private void CreateDesktopShortcut(object? parameter)
    {
        var shortcuts = _shortcuts;

        if (shortcuts is null)
        {
            return;
        }

        var server = parameter as SavedServerItem ?? SelectedServer;

        if (server is null)
        {
            return;
        }

        var desktopPath = shortcuts.DesktopPathProvider();

        if (string.IsNullOrWhiteSpace(desktopPath))
        {
            StatusText = _localizer.Get("StatusCouldNotCreateShortcut");
            return;
        }

        var shortcutPath = Path.Combine(desktopPath, SanitizeFileName(server.Name) + ".lnk");

        if (File.Exists(shortcutPath))
        {
            RequestConfirmation(
                _localizer.Format("ShortcutOverwriteText", Path.GetFileNameWithoutExtension(shortcutPath)),
                () => WriteShortcut(shortcuts, server, shortcutPath));
            return;
        }

        WriteShortcut(shortcuts, server, shortcutPath);
    }

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.Ordinal)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Where(c => !invalid.Contains(c)).ToArray());

        if (sanitized.Length == 0)
        {
            sanitized = "Server";
        }

        if (ReservedDeviceNames.Contains(sanitized.ToUpperInvariant()))
        {
            sanitized += "_";
        }

        return sanitized;
    }

    private void WriteShortcut(ShortcutDependencies shortcuts, SavedServerItem server, string shortcutPath)
    {
        try
        {
            var targetPath = shortcuts.TargetExePathProvider();

            if (targetPath is null)
            {
                StatusText = _localizer.Get("StatusCouldNotCreateShortcut");
                return;
            }

            var iconPath = shortcuts.IconWriter?.TryWrite(server.Icon);
            shortcuts.Creator.CreateShortcut(
                shortcutPath,
                targetPath,
                "--connect \"" + server.Address + "\"",
                iconPath);
            StatusText = _localizer.Get("StatusShortcutCreated");
        }
        catch
        {
            StatusText = _localizer.Get("StatusCouldNotCreateShortcut");
        }
    }

    // The drag entry point: drop position addressed by row, never by a view index —
    // a filtered view and the real list disagree on indices, so the view hands over
    // *which* row to move and the list resolves its position itself.
    public void MoveServerToIndex(SavedServerItem? row, int newIndex)
    {
        if (row is null || !IsReorderAvailable)
        {
            return;
        }

        var currentIndex = SavedServers.IndexOf(row);

        if (currentIndex < 0 || newIndex < 0 || newIndex >= SavedServers.Count || currentIndex == newIndex)
        {
            return;
        }

        // Persist before the visible move: a rejected write then leaves the list
        // untouched rather than showing an order the store does not have.
        if (!PersistOrReport(() => _serverRepository.Move(row.Address, newIndex)))
        {
            return;
        }

        SavedServers.Move(currentIndex, newIndex);
        UpdateRowMoveStates();
        CommandManager.InvalidateRequerySuggested();
    }

    private void UpdateRowMoveStates()
    {
        for (var i = 0; i < SavedServers.Count; i++)
        {
            SavedServers[i].CanMoveUp = IsReorderAvailable && i > 0;
            SavedServers[i].CanMoveDown = IsReorderAvailable && i < SavedServers.Count - 1;
        }
    }

    private void MoveServerBy(SavedServerItem? row, int offset)
    {
        if (row is not null)
        {
            MoveServerToIndex(row, SavedServers.IndexOf(row) + offset);
        }
    }

    public Task ConnectAsync()
    {
        return RunBusyFlowAsync(ConnectCoreAsync);
    }

    private async Task ConnectCoreAsync()
    {
        StatusText = _localizer.Get("StatusResolving");

        // A pasted address often carries a trailing space or newline; every connect path
        // (typed, forwarded, startup) funnels through here, so trim once at this boundary.
        var address = ServerAddress.Trim();

        try
        {
            var savedServer = _serverRepository.FindByAddress(address)
                ?? FindSavedServerById(address);
            var profile = await _resolver.ResolveAsync(address, savedServer);

            foreach (var app in RequiredApps(profile.Requirements))
            {
                StatusText = _localizer.Format("StatusStartingApp", app);

                if (!await _preparer.TryPrepareAsync(app))
                {
                    StatusText = _localizer.Format("StatusCouldNotStartApp", app);
                    return;
                }
            }

            var result = await _launcher.ConnectAsync(profile);

            StatusText = Describe(result);

            if (result is LaunchResult.Connect or LaunchResult.OpenClient)
            {
                // The launch already happened: a failed save of the reopen memory is
                // reverted silently so the launch status stays on screen.
                var previous = _settings.LastServerAddress;
                _settings.LastServerAddress = address;

                if (!TryPersist(() => _settingsRepository.Save(_settings)))
                {
                    _settings.LastServerAddress = previous;
                }
            }
        }
        catch (InvalidAddressException)
        {
            StatusText = _localizer.Get("StatusInvalidAddress");
        }
    }

    // The busy flows (connect, open client, dev launch) share one shape: busy while they
    // run, and an unexpected fault ends with the last-resort line instead of leaving an
    // in-progress status ("Resolving...") on screen. The startup and forwarded connects
    // call ConnectAsync directly, so this cannot live only in the command.
    private async Task RunBusyFlowAsync(Func<Task> flow)
    {
        IsBusy = true;

        try
        {
            await flow();
        }
        catch (Exception)
        {
            ReportUnexpectedError();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private SavedServer? FindSavedServerById(string address)
    {
        var kind = Domain.ServerAddress.Classify(address);

        return Domain.ServerAddress.IsIdForm(kind)
            ? _serverRepository.FindByCfxId(Domain.ServerAddress.ExtractCfxId(address))
            : null;
    }

    private static List<ExternalApp> RequiredApps(ServerRequirements requirements)
    {
        var apps = new List<ExternalApp>();

        if (requirements.SteamRequired == true)
        {
            apps.Add(ExternalApp.Steam);
        }

        if (requirements.DiscordRequired == true)
        {
            apps.Add(ExternalApp.Discord);
        }

        return apps;
    }

    private bool CanConnect()
    {
        return !string.IsNullOrWhiteSpace(ServerAddress) && !IsBusy;
    }

    public async Task InitializeAsync(string? connectAddress = null)
    {
        try
        {
            AvailableOpenClients.Clear();

            foreach (var client in OpenCandidates)
            {
                if (await _installLocator.IsInstalledAsync(client))
                {
                    AvailableOpenClients.Add(new InstalledClientOption(client));
                }
            }

            // Seeding is not a choice: a stored client that is no longer installed falls back
            // to the first installed one without rewriting the setting.
            _preferredClientOption = AvailableOpenClients.FirstOrDefault(o => o.Client == _settings.PreferredClient)
                                     ?? AvailableOpenClients.FirstOrDefault();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasInstalledClients)));
            RaisePreferredClientChanged();

            // Startup refresh: a moved exe re-points its own registration. Silent — the
            // setting stays on and the next start retries.
            if (_settings.WebLinks)
            {
                ApplyWebLinks(true);
            }

            await RefreshCfxStatusAsync();

            var startupAddress = !string.IsNullOrWhiteSpace(connectAddress)
                ? connectAddress
                : _settings.AutoLaunch ? _settings.LastServerAddress : null;

            if (!string.IsNullOrWhiteSpace(startupAddress))
            {
                ServerAddress = startupAddress;
                await ConnectAsync();
            }
        }
        catch (Exception ex) when (IsStoreFault(ex))
        {
            StatusText = _localizer.Get("StatusStartupFailed");
        }

        // The update check runs last and outside the startup guard: an offline or slow
        // GitHub answer must never delay the auto-launch connect, and the check is fully
        // self-swallowing — it also runs when startup itself failed, so the banner can
        // still offer the update that fixes the broken version.
        await CheckForUpdateAsync();
    }

    public async Task OpenClientAsync()
    {
        if (PreferredClientOption is not { } option)
        {
            return;
        }

        await RunBusyFlowAsync(async () =>
        {
            var result = await _launcher.OpenAsync(option.Client);
            StatusText = Describe(result);
        });
    }

    private bool CanOpenClient()
    {
        return PreferredClientOption is not null && !IsBusy;
    }

    // The dropdown's pick saves the preferred client; it launches nothing.
    private void ChoosePreferredClient(object? option)
    {
        if (option is InstalledClientOption installed)
        {
            PreferredClientOption = installed;
        }
    }

    private void RaisePreferredClientChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreferredClientOption)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpenClientLabel)));
        CommandManager.InvalidateRequerySuggested();
    }

    // A locked, read-only or unreadable store surfaces as one of these two; anything else
    // is a bug and stays loud.
    private static bool IsStoreFault(Exception ex) => ex is IOException or UnauthorizedAccessException;

    private static bool TryPersist(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (IsStoreFault(ex))
        {
            return false;
        }
    }

    // Every user-initiated store write goes through here: a failure shows one status line
    // and the caller skips its UI change, so the UI never shows what the store does not hold.
    private bool PersistOrReport(Action write)
    {
        if (TryPersist(write))
        {
            return true;
        }

        StatusText = _localizer.Get("StatusSaveFailed");
        return false;
    }

    private bool TrySaveSettings(Action revert)
    {
        if (PersistOrReport(() => _settingsRepository.Save(_settings)))
        {
            return true;
        }

        revert();
        return false;
    }

    private string Describe(LaunchResult result)
    {
        return result switch
        {
            LaunchResult.Connect => _localizer.Get("StatusLaunchingFiveM"),
            LaunchResult.OpenClient(var client) => _localizer.Format("StatusOpeningClient", InstalledClientOption.DisplayNameOf(client)),
            LaunchResult.NotInstalled(var client) => _localizer.Format("StatusNotInstalled", InstalledClientOption.DisplayNameOf(client)),
            LaunchResult.StartFailed => _localizer.Get("StatusLaunchFailed"),
            _ => throw new InvalidOperationException("Unknown LaunchResult"),
        };
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}