using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Portfolio.Web.Configuration;

namespace Portfolio.Web.Services;

/// <summary>
/// All-time visitor count. Each network address counts at most once per dedupe window; addresses are kept only as
/// keyed hashes in memory (the key is random per process), and only the total is written to disk.
/// </summary>
public sealed class VisitorCounter
{
    private const string FileName = "visitors.json";
    private const int PruneThreshold = 10_000;

    private readonly VisitorOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<VisitorCounter> _logger;
    private readonly byte[] _hashKey = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastCounted = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private long _count;
    private long _savedCount;
    private bool _saveDisabled;

    public VisitorCounter(IOptions<VisitorOptions> options, TimeProvider time, ILogger<VisitorCounter> logger)
    {
        _options = options.Value;
        _time = time;
        _logger = logger;
        _count = _savedCount = Load();
    }

    /// <summary>Gets the all-time visitor count.</summary>
    public long Count => Interlocked.Read(ref _count);

    /// <summary>Counts the address unless it was counted within the dedupe window; returns whether it counted.</summary>
    public bool TryRecord(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        var now = _time.GetUtcNow();
        var key = HashAddress(address);
        var counted = false;

        _lastCounted.AddOrUpdate(
            key,
            _ =>
            {
                counted = true;
                return now;
            },
            (_, last) =>
            {
                if (now - last < _options.DedupeWindow)
                {
                    counted = false;
                    return last;
                }

                counted = true;
                return now;
            });

        if (counted)
        {
            Interlocked.Increment(ref _count);
        }

        if (_lastCounted.Count > PruneThreshold)
        {
            PruneExpired();
        }

        return counted;
    }

    /// <summary>Drops addresses whose window has passed, so memory stays bounded.</summary>
    public void PruneExpired()
    {
        var cutoff = _time.GetUtcNow() - _options.DedupeWindow;
        foreach (var (key, last) in _lastCounted)
        {
            if (last <= cutoff)
            {
                _lastCounted.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, last));
            }
        }
    }

    /// <summary>Writes the count when it changed since the last save; a temp file + rename never leaves a partial file.</summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.StatePath) || _saveDisabled)
        {
            return;
        }

        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var count = Count;
            if (count == _savedCount)
            {
                return;
            }

            var path = Path.Combine(_options.StatePath, FileName);
            var temporaryPath = path + ".tmp";
            await File.WriteAllTextAsync(
                temporaryPath,
                JsonSerializer.Serialize(new VisitorState(count)),
                cancellationToken);
            File.Move(temporaryPath, path, overwrite: true);
            _savedCount = count;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private long Load()
    {
        if (string.IsNullOrWhiteSpace(_options.StatePath))
        {
            return 0;
        }

        var path = Path.Combine(_options.StatePath, FileName);
        if (!File.Exists(path))
        {
            return 0;
        }

        try
        {
            var state = JsonSerializer.Deserialize<VisitorState>(File.ReadAllText(path));
            return state is { Visitors: >= 0 } ? state.Visitors : 0;
        }
        catch (JsonException exception)
        {
            // Keep the unreadable file for a person to repair instead of replacing it with a recount from 0
            _logger.LogError(exception, "Visitor state {Path} is unreadable; counting in memory only until it is repaired.", path);
            _saveDisabled = true;
            return 0;
        }
    }

    /// <summary>Hashes the address with a per-process key; IPv6 counts by /64 since one person can hold a whole /64.</summary>
    private string HashAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            bytes = bytes[..8];
        }

        return Convert.ToHexString(HMACSHA256.HashData(_hashKey, bytes));
    }

    private sealed record VisitorState(long Visitors);
}
