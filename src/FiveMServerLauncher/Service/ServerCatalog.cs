using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using FiveMServerLauncher.Core;
using FiveMServerLauncher.Domain;

namespace FiveMServerLauncher.Service;

public class ServerCatalog(
    HttpClient httpClient,
    TimeProvider? timeProvider = null,
    TimeSpan? cacheTtl = null,
    IDnsResolver? dnsResolver = null,
    long? maxPayloadBytes = null,
    Action? downloaded = null)
{
    private static readonly string CatalogUrl = "https://frontend.cfx-services.net/api/servers/streamRedir/";
    private const long DefaultMaxPayloadBytes = 64 * 1024 * 1024;

    // One retry: a download now and then stalls until the client timeout while the next one
    // takes a second.
    private const int DownloadAttempts = 2;

    /// <summary>
    /// The client a catalog downloads through: it asks for a compressed body (~6 MB instead
    /// of ~20 MB), so the whole download fits the timeout on a ~3 Mbps connection.
    /// </summary>
    public static HttpClient CreateHttpClient()
    {
        return new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli
        })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    // A product token may not contain a space, so "CFX Launcher" travels as "CFXLauncher".
    private static readonly ProductInfoHeaderValue UserAgent =
        new(AppInfo.ProductName.Replace(" ", string.Empty), AppInfo.Version);

    private readonly HttpClient _httpClient = httpClient;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan _cacheTtl = cacheTtl ?? TimeSpan.FromMinutes(5);
    private readonly IDnsResolver _dnsResolver = dnsResolver ?? new DnsResolver();
    private readonly long _maxPayloadBytes = maxPayloadBytes ?? DefaultMaxPayloadBytes;

    private IReadOnlyList<CatalogServer>? _cachedServers;
    private DateTimeOffset _cachedAt;

    private readonly object _snapshotGate = new();
    private Task<IReadOnlyList<CatalogServer>?>? _snapshotFetch;

    public async Task<CatalogServer?> LookupByIpPortAsync(string ipPort)
    {
        var servers = await GetServersAsync();

        return servers.FirstOrDefault(
            s => s.ConnectEndPoints
                .Where(e => !CatalogEndpoint.IsHidden(e))
                .Contains(ipPort));
    }

    public async Task<CatalogServer?> LookupByEndPointAsync(string endPoint)
    {
        var servers = await GetServersAsync();

        return servers.FirstOrDefault(s => s.EndPoint == endPoint);
    }

    public async Task<IReadOnlyList<CatalogServer>> FindByEndpointHostAsync(string host)
    {
        var servers = await GetServersAsync();

        return servers
            .Where(s => s.ConnectEndPoints
                .Where(e => !CatalogEndpoint.IsHidden(e))
                .Select(CatalogEndpoint.HostOf)
                .Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public async Task<CatalogServer?> LookupBareIpAsync(string ip)
    {
        return await LookupByIpPortAsync($"{ip}:{ServerAddress.DefaultPort}");
    }

    public async Task<CatalogServer?> LookupBareDomainAsync(string domain)
    {
        var byHost = await FindByEndpointHostAsync(domain);

        // An ambiguous shared proxy host must never guess one of its servers.
        if (byHost.Count > 1)
        {
            return null;
        }

        if (byHost.Count == 1)
        {
            return byHost[0];
        }

        var ip = await _dnsResolver.ResolveToIpAsync(domain);

        return ip is null ? null : await LookupByIpPortAsync($"{ip}:{ServerAddress.DefaultPort}");
    }

    public Task<IReadOnlyList<CatalogServer>?> GetSnapshotAsync(bool forceRefresh = false)
    {
        Task<IReadOnlyList<CatalogServer>?> fetch;

        // The gate owns both cache fields and the in-flight task, so the cache write
        // is coherent with every read.
        lock (_snapshotGate)
        {
            if (!forceRefresh && IsCacheValid())
            {
                return Task.FromResult<IReadOnlyList<CatalogServer>?>(_cachedServers!);
            }

            // Single-flight: concurrent callers (connect, enrichment loop, browser)
            // share one in-flight download; only that task writes the cache. A forced
            // refresh joins an in-flight download too — it is fresher than any cache.
            if (_snapshotFetch is null || _snapshotFetch.IsCompleted)
            {
                _snapshotFetch = DownloadSnapshotAsync();
            }

            fetch = _snapshotFetch;
        }

        return forceRefresh ? ServeWarmCacheWhenOutageAsync(fetch) : fetch;
    }

    private async Task<IReadOnlyList<CatalogServer>?> ServeWarmCacheWhenOutageAsync(
        Task<IReadOnlyList<CatalogServer>?> fetch)
    {
        return await fetch ?? _cachedServers;
    }

    private async Task<IReadOnlyList<CatalogServer>?> DownloadSnapshotAsync()
    {
        for (var attempt = 1; attempt <= DownloadAttempts; attempt++)
        {
            try
            {
                // Null is the server's own answer (an error status, a body over the cap):
                // asking again would not change it.
                if (await RequestSnapshotAsync() is not { } servers)
                {
                    return null;
                }

                CacheServers(servers);
                downloaded?.Invoke();

                return servers;
            }
            catch (Exception exception) when (BoundedContent.IsOutage(exception))
            {
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<CatalogServer>?> RequestSnapshotAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CatalogUrl);
        request.Headers.UserAgent.Add(UserAgent);

        // Frames decode as the body arrives (the payload is never held whole), on the
        // thread pool so ~33k protobuf parses never run on the calling dispatcher.
        return await BoundedContent.ReadStreamAsync(
            _httpClient,
            request,
            _maxPayloadBytes,
            (body, token) => Task.Run(() => ServerCatalogDecoder.DecodeAsync(body, _maxPayloadBytes, token), token));
    }

    private async Task<IReadOnlyList<CatalogServer>> GetServersAsync()
    {
        return await GetSnapshotAsync() ?? [];
    }

    private bool IsCacheValid()
    {
        return _cachedServers is not null &&
               _timeProvider.GetUtcNow() - _cachedAt < _cacheTtl;
    }

    private void CacheServers(IReadOnlyList<CatalogServer> servers)
    {
        lock (_snapshotGate)
        {
            _cachedServers = servers;
            _cachedAt = _timeProvider.GetUtcNow();
        }
    }
}