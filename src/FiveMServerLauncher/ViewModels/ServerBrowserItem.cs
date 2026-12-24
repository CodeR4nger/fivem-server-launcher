using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Service;

namespace FiveMServerLauncher.ViewModels;

public sealed class ServerBrowserItem : INotifyPropertyChanged
{
    private static readonly Regex ColorCodePattern = new(@"\^[0-9r]", RegexOptions.Compiled);

    private ServerBrowserItem(string cfxId, string name, GameClient? game, int players, int maxPlayers, string address, string? iconUrl)
    {
        CfxId = cfxId;
        Name = name;
        Game = game;
        Players = players;
        MaxPlayers = maxPlayers;
        Address = address;
        IconUrl = iconUrl;
    }

    public string CfxId { get; }

    public string Name { get; }

    // Assigned by ServerBrowserSorting.RankNames when the load builds the rows (off the UI thread).
    internal int NameRank { get; set; }

    internal int NameOrdinal { get; set; }

    internal bool HasSortableName { get; set; }

    public GameClient? Game { get; }

    public int Players { get; }

    public int MaxPlayers { get; }

    private string? _playersText;

    // Formatted on first read: only the few realized rows of the 30k-row list pay for it,
    // and the row template binds a plain string instead of a per-row MultiBinding.
    public string PlayersText => _playersText ??= $"{Players}/{MaxPlayers}";

    public string GameTagLabel => Game is { } game ? InstalledClientOption.DisplayNameOf(game) : string.Empty;

    public bool HasGame => Game is not null;

    public string Address { get; }

    public string? IconUrl { get; }

    private bool _isSaved;

    public bool IsSaved
    {
        get => _isSaved;
        private set
        {
            if (_isSaved == value)
            {
                return;
            }

            _isSaved = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSaved)));
        }
    }

    public void SetSaved(bool saved)
    {
        IsSaved = saved;
    }

    private Func<Task>? _iconRequest;
    private bool _iconRequested;

    // Weak: the bounded icon caches own the bytes. A row that kept its own reference would
    // hold every icon ever scrolled past for as long as the list lives.
    private WeakReference<byte[]>? _icon;

    public byte[]? Icon
    {
        get
        {
            if (_icon is not null)
            {
                if (_icon.TryGetTarget(out var icon))
                {
                    return icon;
                }

                // Evicted since: ask again. A row that never got an icon does not.
                _icon = null;
                _iconRequested = false;
            }

            if (!_iconRequested && _iconRequest is not null)
            {
                _iconRequested = true;
                _ = _iconRequest();
            }

            return _icon is not null && _icon.TryGetTarget(out var loaded) ? loaded : null;
        }
    }

    public void SetIconLoader(Func<Task> loader)
    {
        _iconRequest = loader;
    }

    public void SetIcon(byte[] icon)
    {
        _icon = new WeakReference<byte[]>(icon);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static ServerBrowserItem FromServer(CatalogServer server)
    {
        return new ServerBrowserItem(
            server.EndPoint,
            StripColorCodes(server.DisplayName),
            server.Info.GameClient,
            server.Players,
            server.MaxPlayers,
            ResolveAddress(server),
            server.IconUrl);
    }

    private static string ResolveAddress(CatalogServer server)
    {
        var endpoint = server.ConnectEndPoints.FirstOrDefault();

        return string.IsNullOrEmpty(endpoint) || CatalogEndpoint.IsHidden(endpoint)
            ? ServerAddress.FromCfxId(server.EndPoint)
            : endpoint;
    }

    private static string StripColorCodes(string name)
    {
        return ColorCodePattern.Replace(name, string.Empty).Trim();
    }
}
