using System.Net.Http;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;

namespace FiveMServerLauncher.Service;

public sealed record ServerPresence(
    bool Online,
    int Players,
    int MaxPlayers,
    GameClient? Game,
    string? IconUrl = null,
    int? GameBuild = null,
    int? PureMode = null,
    bool? SteamRequired = null)
{
    public static ServerPresence Offline { get; } = new(false, 0, 0, null);
}

public interface IServerEnrichmentService
{
    /// <summary>
    /// The presence of the published servers among <paramref name="cfxIds"/> (every published
    /// server when null); null on an outage.
    /// </summary>
    Task<IReadOnlyDictionary<string, ServerPresence>?> RefreshAsync(
        bool forceRefresh = false,
        IReadOnlySet<string>? cfxIds = null);

    Task<byte[]?> GetIconAsync(string iconUrl);

    Task<string?> ResolveCfxIdAsync(string address);
}

public sealed class ServerEnrichmentService : IServerEnrichmentService
{
    private static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DefaultForceCooldown = TimeSpan.FromSeconds(15);
    private const long DefaultMaxIconBytes = 8 * 1024 * 1024;
    private const int DefaultMaxConcurrentIconDownloads = 4;
    private const int DefaultMaxCachedIcons = 256;
    private static readonly TimeSpan DefaultIconRetryDelay = TimeSpan.FromMinutes(5);

    private readonly HttpClient _httpClient;
    private readonly ServerCatalog _catalog;
    private readonly IDnsResolver _dnsResolver;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _forceCooldown;
    private readonly long _maxIconBytes;
    private readonly int _maxCachedIcons;
    private readonly SemaphoreSlim _iconDownloadSlots;
    private readonly object _iconGate = new();
    private readonly LruCache<string, byte[]> _iconCache;

    // Failed icon URLs → the moment they may be tried again. Content rejections
    // (over the cap, bomb gate, undecodable) are deterministic for a self-versioned
    // URL and are remembered for the session; transport failures (non-success
    // status, network, timeout) may be transient and expire after the retry
    // delay. Bounded like the icon cache: a forgotten failure is just retried.
    private readonly LruCache<string, DateTimeOffset> _failedIcons;
    private readonly TimeSpan _iconRetryDelay;
    private readonly Dictionary<string, Task<byte[]?>> _inFlightIcons = new();
    private readonly IconImageNormalizer _iconNormalizer = new(new LibWebpDecoder());

    private DateTimeOffset _lastForcedAt = DateTimeOffset.MinValue;

    public ServerEnrichmentService(
        ServerCatalog catalog,
        HttpClient httpClient,
        IDnsResolver? dnsResolver = null,
        TimeProvider? timeProvider = null,
        TimeSpan? forceCooldown = null,
        long? maxIconBytes = null,
        int? maxConcurrentIconDownloads = null,
        int? maxCachedIcons = null,
        TimeSpan? iconRetryDelay = null)
    {
        _catalog = catalog;
        _httpClient = httpClient;
        _dnsResolver = dnsResolver ?? new DnsResolver();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _forceCooldown = forceCooldown ?? DefaultForceCooldown;
        _maxIconBytes = maxIconBytes ?? DefaultMaxIconBytes;
        _maxCachedIcons = Math.Max(1, maxCachedIcons ?? DefaultMaxCachedIcons);
        _iconDownloadSlots = new SemaphoreSlim(Math.Max(1, maxConcurrentIconDownloads ?? DefaultMaxConcurrentIconDownloads));
        _iconCache = new LruCache<string, byte[]>(_maxCachedIcons);
        _failedIcons = new LruCache<string, DateTimeOffset>(_maxCachedIcons);
        _iconRetryDelay = iconRetryDelay ?? DefaultIconRetryDelay;
    }

    public ServerEnrichmentService(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? cacheTtl = null, IDnsResolver? dnsResolver = null, TimeSpan? forceCooldown = null, long? maxIconBytes = null, int? maxConcurrentIconDownloads = null, int? maxCachedIcons = null, TimeSpan? iconRetryDelay = null)
        : this(new ServerCatalog(httpClient, timeProvider, cacheTtl ?? DefaultCacheTtl, dnsResolver), httpClient, dnsResolver, timeProvider, forceCooldown, maxIconBytes, maxConcurrentIconDownloads, maxCachedIcons, iconRetryDelay)
    {
    }

    public async Task<IReadOnlyDictionary<string, ServerPresence>?> RefreshAsync(
        bool forceRefresh = false,
        IReadOnlySet<string>? cfxIds = null)
    {
        var mayForce = forceRefresh && _timeProvider.GetUtcNow() - _lastForcedAt >= _forceCooldown;
        var snapshot = await _catalog.GetSnapshotAsync(mayForce);

        if (snapshot is null)
        {
            return null;
        }

        if (mayForce)
        {
            _lastForcedAt = _timeProvider.GetUtcNow();
        }

        var presence = new Dictionary<string, ServerPresence>();

        foreach (var server in snapshot)
        {
            // A duplicate listing is ignored: the first one wins.
            if (server.HasData
                && !string.IsNullOrEmpty(server.EndPoint)
                && (cfxIds is null || cfxIds.Contains(server.EndPoint))
                && !presence.ContainsKey(server.EndPoint))
            {
                presence.Add(server.EndPoint, ToPresence(server));
            }
        }

        return presence;
    }

    // The same info the connect route uses, so the detail pane shows exactly what a connect
    // would apply.
    private static ServerPresence ToPresence(CatalogServer server) => new(
        Online: true,
        server.Players,
        server.MaxPlayers,
        server.Info.GameClient,
        server.IconUrl,
        server.Info.EnforceGameBuild,
        server.Info.PureLevel,
        server.Info.SteamEnforced);

    public Task<byte[]?> GetIconAsync(string iconUrl)
    {
        // The URL is server-published, untrusted input: only a validated absolute
        // https URL is ever fetched. Rejection happens before HttpClient is reached
        // — GetAsync on a non-http scheme (e.g. file://) throws
        // NotSupportedException, which sits outside the sanctioned swallow set.
        if (!IsSafeIconUrl(iconUrl))
        {
            return Task.FromResult<byte[]?>(null);
        }

        var key = iconUrl;
        TaskCompletionSource<byte[]?>? pending = null;

        lock (_iconGate)
        {
            if (_iconCache.TryGet(key, out var cached))
            {
                return Task.FromResult<byte[]?>(cached);
            }

            if (_failedIcons.TryGet(key, out var retryAt) && _timeProvider.GetUtcNow() < retryAt)
            {
                return Task.FromResult<byte[]?>(null);
            }

            // Single-flight per icon: concurrent requests (e.g. several browser rows for
            // the same server) share one download.
            if (_inFlightIcons.TryGetValue(key, out var inFlight))
            {
                return inFlight;
            }

            // Register before starting: a download that completes synchronously (the
            // routed test handler, OS-cached responses) must never leave a completed
            // task parked as in-flight to serve stale bytes after an eviction.
            pending = new TaskCompletionSource<byte[]?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _inFlightIcons[key] = pending.Task;
        }

        // Started outside the gate: a download that completes without suspending must
        // not hold the gate (and stall every other icon lookup) through its HTTP read.
        _ = CompleteIconDownloadAsync(key, pending);

        return pending.Task;
    }

    private async Task CompleteIconDownloadAsync(
        string key,
        TaskCompletionSource<byte[]?> completion)
    {
        try
        {
            completion.SetResult(await DownloadIconAsync(key).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            completion.SetException(exception);
        }
        finally
        {
            lock (_iconGate)
            {
                _inFlightIcons.Remove(key);
            }
        }
    }

    private async Task<byte[]?> DownloadIconAsync(string iconUrl)
    {
        try
        {
            // ConfigureAwait(false) throughout: this service is awaited from the
            // UI thread (the enrichment loop runs on the window dispatcher and
            // browser icons load from a binding getter), and the work after the
            // HTTP read — the bounded read plus the native WebP decode and PNG
            // re-encode — must run on the pool, never on the dispatcher. Callers'
            // own awaits still capture their context; only these continuations
            // move.
            await _iconDownloadSlots.WaitAsync().ConfigureAwait(false);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, iconUrl);
                var body = await BoundedContent.GetBytesAsync(_httpClient, request, _maxIconBytes).ConfigureAwait(false);

                if (body.Bytes is not { } icon)
                {
                    return RememberFailure(iconUrl, transient: !body.TooLarge);
                }

                // Normalize before caching: the icon host serves WebP, which WPF
                // cannot render; the cache stores bounded PNG so every consumer
                // stays byte-format-agnostic and LRU entries hold ~KBs, not MBs.
                var normalized = _iconNormalizer.Normalize(icon);

                if (normalized is null)
                {
                    return RememberFailure(iconUrl, transient: false);
                }

                lock (_iconGate)
                {
                    _iconCache.Set(iconUrl, normalized);
                }

                return normalized;
            }
            finally
            {
                _iconDownloadSlots.Release();
            }
        }
        catch (Exception exception) when (BoundedContent.IsOutage(exception))
        {
            return RememberFailure(iconUrl, transient: true);
        }
    }

    private byte[]? RememberFailure(string iconUrl, bool transient)
    {
        var retryAt = transient
            ? _timeProvider.GetUtcNow() + _iconRetryDelay
            : DateTimeOffset.MaxValue;

        lock (_iconGate)
        {
            _failedIcons.Set(iconUrl, retryAt);
        }

        return null;
    }

    // Measured 2026-11-15: 25,171 of 25,171 published icon_url vars use this host
    // (see .scratch/icon-pipeline-hardening/spec.md), so nothing else is fetched.
    private const string AllowedIconHost = "cfx-server-metadata.cfx-services.net";

    private static bool IsSafeIconUrl(string? iconUrl)
    {
        return !string.IsNullOrWhiteSpace(iconUrl)
            && Uri.TryCreate(iconUrl, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.Equals(uri.Host, AllowedIconHost, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo);
    }

    public async Task<string?> ResolveCfxIdAsync(string address)
    {
        var kind = ServerAddress.Classify(address);

        if (ServerAddress.IsIdForm(kind))
        {
            return ServerAddress.ExtractCfxId(address);
        }

        if (kind is ServerAddressKind.IpAddress or ServerAddressKind.DomainName)
        {
            return await ResolveBareAddressCfxIdAsync(address, kind);
        }

        var ipPort = kind switch
        {
            ServerAddressKind.IpPort => address,
            ServerAddressKind.DomainPort => await ResolveDomainToIpPortAsync(address),
            _ => null
        };

        if (ipPort is null)
        {
            return null;
        }

        var server = await _catalog.LookupByIpPortAsync(ipPort);

        return server?.EndPoint;
    }

    private async Task<string?> ResolveDomainToIpPortAsync(string address)
    {
        ServerAddress.TrySplitHostPort(address, out var host, out var port);

        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(port))
        {
            return null;
        }

        var ip = await _dnsResolver.ResolveToIpAsync(host);

        return ip is null ? null : $"{ip}:{port}";
    }

    private async Task<string?> ResolveBareAddressCfxIdAsync(string address, ServerAddressKind kind)
    {
        var server = kind == ServerAddressKind.DomainName
            ? await _catalog.LookupBareDomainAsync(address)
            : await _catalog.LookupBareIpAsync(address);

        return server?.EndPoint;
    }
}