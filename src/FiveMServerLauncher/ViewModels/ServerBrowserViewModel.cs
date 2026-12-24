using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using FiveMServerLauncher.Configuration;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

public sealed class ServerBrowserViewModel : INotifyPropertyChanged
{
    private static readonly TimeSpan DefaultRefreshCooldown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultSearchDebounce = TimeSpan.FromMilliseconds(250);

    // Long enough that a detour to another page finds the list as it was left.
    private static readonly TimeSpan HiddenRowsLifetime = TimeSpan.FromMinutes(5);

    private static readonly IReadOnlySet<string> NoServers = new HashSet<string>();

    private readonly ServerCatalog _catalog;
    private readonly IServerEnrichmentService _enrichment;
    private readonly IServerRepository _repository;
    private readonly TimeSpan _refreshCooldown;
    private readonly CancellationToken _cancellationToken;

    private readonly ILocalizer _localizer;
    private readonly TimeSpan _searchDebounce;
    private readonly Func<TimeSpan, CancellationToken, Task> _searchDelay;
    private readonly Func<TimeSpan, CancellationToken, Task> _hiddenRowsDelay;

    public ServerBrowserViewModel(
        ServerCatalog catalog,
        IServerEnrichmentService enrichment,
        IServerRepository repository,
        ILocalizer localizer,
        TimeSpan? refreshCooldown = null,
        TimeSpan? searchDebounce = null,
        Func<TimeSpan, CancellationToken, Task>? searchDelay = null,
        CancellationToken? cancellationToken = null,
        Func<TimeSpan, CancellationToken, Task>? hiddenRowsDelay = null)
    {
        _catalog = catalog;
        _enrichment = enrichment;
        _repository = repository;
        _localizer = localizer;
        _localizer.LanguageChanged += OnLanguageChanged;
        _refreshCooldown = refreshCooldown ?? DefaultRefreshCooldown;
        _searchDebounce = searchDebounce ?? DefaultSearchDebounce;
        _searchDelay = searchDelay ?? ((duration, token) => Task.Delay(duration, token));
        _hiddenRowsDelay = hiddenRowsDelay ?? ((duration, token) => Task.Delay(duration, token));
        _cancellationToken = cancellationToken ?? CancellationToken.None;
        Servers = new ObservableCollection<ServerBrowserItem>();
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsRefreshing);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        GameFilterOptions = BuildGameFilterOptions();
        _selectedGameFilterOption = GameFilterOptions[0];
        SortOptions = BuildSortOptions();
        _selectedSortOption = SortOptions[0];
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var selectedGame = _selectedGameFilterOption.Game;
        GameFilterOptions = BuildGameFilterOptions();
        _selectedGameFilterOption = GameFilterOptions.FirstOrDefault(o => o.Game == selectedGame)
            ?? GameFilterOptions[0];

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GameFilterOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedGameFilterOption)));

        var selectedSort = _selectedSortOption.Sort;
        SortOptions = BuildSortOptions();
        _selectedSortOption = SortOptions.First(o => o.Sort == selectedSort);

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SortOptions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedSortOption)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShownCountText)));
    }

    public sealed record SortOption(string Label, ServerBrowserSort Sort)
    {
        // The item's UI Automation name: WPF falls back to ToString() for a bound item.
        public override string ToString() => Label;
    }

    // Session-only (like the filters); the first option is the default.
    public IReadOnlyList<SortOption> SortOptions { get; private set; }

    private IReadOnlyList<SortOption> BuildSortOptions()
    {
        return
        [
            new SortOption(_localizer.Get("SortMostPlayers"), ServerBrowserSort.PlayersDescending),
            new SortOption(_localizer.Get("SortFewestPlayers"), ServerBrowserSort.PlayersAscending),
            new SortOption(_localizer.Get("SortNameAscending"), ServerBrowserSort.NameAscending),
            new SortOption(_localizer.Get("SortNameDescending"), ServerBrowserSort.NameDescending)
        ];
    }

    private SortOption _selectedSortOption = null!;

    // Pre-sorting, not ICollectionView sorting: a CustomSort would re-sort all rows on every
    // filter/search Refresh(). A sort change re-sorts the backing rows once and swaps them in
    // (same row instances, so icons and saved markers survive; the swap re-attaches the filter).
    public SortOption SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            if (value is null || !SetProperty(ref _selectedSortOption, value))
            {
                return;
            }

            if (Servers.Count > 1)
            {
                Servers = new ObservableCollection<ServerBrowserItem>(ServerBrowserSorting.Sort(Servers, value.Sort));
            }
        }
    }

    public sealed record GameFilterOption(string Label, GameClient? Game)
    {
        // The item's UI Automation name: WPF falls back to ToString() for a bound item.
        public override string ToString() => Label;
    }

    public IReadOnlyList<GameFilterOption> GameFilterOptions { get; private set; }

    private IReadOnlyList<GameFilterOption> BuildGameFilterOptions()
    {
        return
        [
            new GameFilterOption(_localizer.Get("GameFilterAll"), null),
            new GameFilterOption(_localizer.Get("GameFilterFiveM"), GameClient.FiveM),
            new GameFilterOption(_localizer.Get("GameFilterEnhanced"), GameClient.FiveMEnhanced),
            new GameFilterOption(_localizer.Get("GameFilterRedM"), GameClient.RedM)
        ];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private ObservableCollection<ServerBrowserItem> _servers = [];

    public ObservableCollection<ServerBrowserItem> Servers
    {
        get => _servers;
        private set
        {
            if (!SetProperty(ref _servers, value))
            {
                return;
            }

            ServersView = CollectionViewSource.GetDefaultView(value);
            ServersView.Filter = MatchesFilters;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ServersView)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLoadingOverlay)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsLoadFailure)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsCount)));
            UpdateShownCount();
        }
    }

    public ICollectionView ServersView { get; private set; } = CollectionViewSource.GetDefaultView(new List<ServerBrowserItem>());

    public ICommand RefreshCommand { get; }

    public ICommand ClearFiltersCommand { get; }

    private int _shownCount;

    // The rows the list shows right now (after filters and search): the page header count.
    public int ShownCount
    {
        get => _shownCount;
        private set
        {
            if (SetProperty(ref _shownCount, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShownCountText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNoMatch)));
            }
        }
    }

    // Digits group the way the UI language does, not the system culture (an English UI on a
    // Spanish system reads "34,249 servers", not "34.249 servers").
    public string ShownCountText => FormatCount(_localizer, ShownCount, UiCulture(_localizer.Language));

    private static CultureInfo UiCulture(string languageTag)
    {
        try
        {
            return CultureInfo.GetCultureInfo(languageTag);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    public static string FormatCount(ILocalizer localizer, int count, CultureInfo culture) =>
        count == 1
            ? localizer.Get("BrowserServerCountOne")
            : localizer.Format("BrowserServerCount", count.ToString("N0", culture));

    private bool _hasLoaded;

    // A loaded catalog whose rows the filters and search all exclude (never before the first
    // load, never during a failure): the page's "no match" state with its clear action.
    public bool IsNoMatch => _hasLoaded && !LoadFailed && ShownCount == 0;

    // The full failure state only when there is nothing to show: a reload that fails over
    // loaded rows keeps them usable instead of drawing the failure over them.
    public bool ShowsLoadFailure => LoadFailed && Servers.Count == 0;

    // The header count reads only for a loaded list (a filtered-empty one says "0 servers");
    // while loading or after a failed first load there is nothing to count.
    public bool ShowsCount => Servers.Count > 0;

    // A ListCollectionView keeps its filtered list, so Count is O(1) after a Refresh.
    private void UpdateShownCount()
    {
        ShownCount = ((CollectionView)ServersView).Count;
    }

    private void RefreshView()
    {
        ServersView.Refresh();
        UpdateShownCount();
    }

    private void ClearFilters()
    {
        // Set the fields directly so the view refreshes once, and the search is not debounced.
        _searchRefreshDebounce?.Cancel();
        _selectedGameFilterOption = GameFilterOptions[0];
        _gameFilter = null;
        _hideFull = false;
        _hideEmpty = false;
        _searchText = string.Empty;

        foreach (var name in new[]
                 {
                     nameof(SelectedGameFilterOption), nameof(GameFilter), nameof(HideFull),
                     nameof(HideEmpty), nameof(SearchText)
                 })
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        RefreshView();
    }

    private GameFilterOption _selectedGameFilterOption = null!;

    public GameFilterOption SelectedGameFilterOption
    {
        get => _selectedGameFilterOption;
        set
        {
            if (SetProperty(ref _selectedGameFilterOption, value))
            {
                GameFilter = value.Game;
            }
        }
    }

    private bool _isRefreshing;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetProperty(ref _isRefreshing, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLoadingOverlay)));
            }
        }
    }

    // The browser's explanatory progress state (DOC.md UX: only when something
    // needs waiting): visible while a fetch is in flight and there is nothing
    // to show yet — a re-fetch over existing rows never flashes it, and the
    // failure text stands alone.
    public bool IsLoadingOverlay => IsRefreshing && Servers.Count == 0 && !LoadFailed;

    public async Task RefreshAsync()
    {
        IsRefreshing = true;

        try
        {
            await _enrichment.RefreshAsync(forceRefresh: true, NoServers);
        }
        catch (Exception)
        {
            // A failed manual refresh keeps the current rows.
        }

        await LoadAsync();

        if (await Cooldown.ElapseAsync(_refreshCooldown, _cancellationToken))
        {
            IsRefreshing = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private GameClient? _gameFilter;

    public GameClient? GameFilter
    {
        get => _gameFilter;
        set => SetFilter(ref _gameFilter, value);
    }

    private bool _hideFull;

    public bool HideFull
    {
        get => _hideFull;
        set => SetFilter(ref _hideFull, value);
    }

    private bool _hideEmpty;

    public bool HideEmpty
    {
        get => _hideEmpty;
        set => SetFilter(ref _hideEmpty, value);
    }

    private string _searchText = string.Empty;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value, nameof(SearchText)))
            {
                ScheduleSearchRefresh();
            }
        }
    }

    private CancellationTokenSource? _searchRefreshDebounce;

    // Typing must not re-run the filter over the 30k-row view per keystroke: the
    // refresh waits out an idle window and rapid keystrokes coalesce into the final
    // text. Discrete filters (game/hide) still refresh immediately.
    private void ScheduleSearchRefresh()
    {
        _searchRefreshDebounce?.Cancel();

        var cancellation = _searchRefreshDebounce = new CancellationTokenSource();
        _ = DebounceSearchRefreshAsync(cancellation);
    }

    private async Task DebounceSearchRefreshAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await _searchDelay(_searchDebounce, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellation.IsCancellationRequested)
        {
            return;
        }

        try
        {
            RefreshView();
        }
        catch (Exception)
        {
            // A throwing refresh must never crash the fire-and-forget dispatcher
            // continuation; the next keystroke starts a fresh debounce.
        }
    }

    private void SetFilter<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (SetProperty(ref field, value, name))
        {
            RefreshView();
        }
    }

    private bool _loadFailed;

    public bool LoadFailed
    {
        get => _loadFailed;
        private set
        {
            if (SetProperty(ref _loadFailed, value))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLoadingOverlay)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNoMatch)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsLoadFailure)));
            }
        }
    }

    private CancellationTokenSource? _hiddenRowsRelease;

    /// <summary>
    /// Whether the page is on screen. A page left for the whole hidden lifetime releases its
    /// ~32k rows; filters, search and sort stay, and the next visit loads the rows again.
    /// </summary>
    public void SetShown(bool shown)
    {
        _hiddenRowsRelease?.Cancel();
        _hiddenRowsRelease = null;

        if (!shown)
        {
            _hiddenRowsRelease = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
            _ = ReleaseHiddenRowsAsync(_hiddenRowsRelease.Token);
        }
    }

    private async Task ReleaseHiddenRowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            // A refresh still running (or cooling down) would refuse the reload on return.
            do
            {
                await _hiddenRowsDelay(HiddenRowsLifetime, cancellationToken);
            }
            while (IsRefreshing);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested || Servers.Count == 0)
        {
            return;
        }

        _hasLoaded = false;
        Servers = [];
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNoMatch)));
    }

    /// <summary>
    /// The page-visit load: the catalog loads on the first visit (and again after a
    /// visit that left no rows, e.g. an outage), never while a load is running; a
    /// loaded browser keeps its rows so a return visit lands where it was left.
    /// </summary>
    public Task EnsureLoadedAsync() =>
        Servers.Count == 0 && !IsRefreshing ? LoadAsync() : Task.CompletedTask;

    public async Task LoadAsync()
    {
        // The open path owns the refreshing flag only when nothing else raised
        // it: the manual refresh keeps the flag up for its cooldown window and
        // must not see it cleared early by the load it triggers.
        var ownsRefreshing = !IsRefreshing;

        if (ownsRefreshing)
        {
            IsRefreshing = true;
        }

        try
        {
            var snapshot = await _catalog.GetSnapshotAsync();

            if (snapshot is null)
            {
                LoadFailed = true;
                return;
            }

            LoadFailed = false;

            // Build the 33k rows off the UI thread and swap the collection wholesale —
            // 33k individual ObservableCollection.Adds would freeze the UI on open.
            // The culture-aware name ranking runs there too; the cheap keyed sort runs at the
            // swap with the sort selected THEN, so a refresh (or a sort change mid-load) always
            // lands in the selected order.
            var rows = await Task.Run(() =>
            {
                var built = snapshot
                    .Where(s => s.HasData)
                    .Select(ServerBrowserItem.FromServer)
                    .ToList();
                ServerBrowserSorting.RankNames(built);
                return built;
            });
            var items = ServerBrowserSorting.Sort(rows, _selectedSortOption.Sort);

            foreach (var item in items)
            {
                item.SetIconLoader(() => LoadIconAsync(item));
            }

            _hasLoaded = true;
            Servers = new ObservableCollection<ServerBrowserItem>(items);
            MarkSavedRows();
        }
        finally
        {
            if (ownsRefreshing)
            {
                IsRefreshing = false;
            }
        }
    }

    private async Task LoadIconAsync(ServerBrowserItem item)
    {
        // The snapshot is the proof: a server publishing no `icon_url` var has no
        // icon, so the row never probes /single/ for one (request hygiene).
        if (item.IconUrl is null)
        {
            return;
        }

        var icon = await _enrichment.GetIconAsync(item.IconUrl);

        if (icon is not null)
        {
            item.SetIcon(icon);
        }
    }

    private void MarkSavedRows()
    {
        var saved = _repository.GetAll();

        // Keyed lookup: the per-row scan over every saved server was O(rows x saved)
        // on a 30k-row load.
        var savedAddresses = new HashSet<string>(
            saved.Select(s => s.Address),
            StringComparer.OrdinalIgnoreCase);
        var savedIds = new HashSet<string>(
            saved.Where(s => s.CfxId is not null).Select(s => s.CfxId!));

        foreach (var row in Servers)
        {
            row.SetSaved(savedAddresses.Contains(row.Address)
                || (row.CfxId is not null && savedIds.Contains(row.CfxId)));
        }
    }

    private bool MatchesFilters(object item)
    {
        var server = (ServerBrowserItem)item;

        if (_gameFilter is not null && server.Game != _gameFilter)
        {
            return false;
        }

        if (_hideFull && server.MaxPlayers > 0 && server.Players >= server.MaxPlayers)
        {
            return false;
        }

        if (_hideEmpty && server.Players == 0)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(_searchText)
               || server.Name.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string name = "")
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
