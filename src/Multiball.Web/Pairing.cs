using System.Security.Cryptography;
using System.Text;
using Multiball.Core;

namespace Multiball.Web;

public sealed class PairedDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>SHA-256 of the device's token (hex); the token itself is only ever on the device.</summary>
    public string TokenHash { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime? LastSeen { get; set; }
    public string? LastAddress { get; set; }
    /// <summary>The cabinet's day count (<see cref="DevicesData.Days"/>) when the device was last used; null from before it was kept.</summary>
    public int? SeenDay { get; set; }
}

public sealed class DevicesData
{
    public int SchemaVersion { get; set; } = 1;
    public List<PairedDevice> Devices { get; set; } = new();
    /// <summary>
    /// How many days the cabinet has been on, counted one at a time: a day counts when the date is later than
    /// <see cref="LastDay"/>. So months switched off count as one day, and so does a clock that jumps ahead; a clock
    /// set back counts nothing until it has passed LastDay again.
    /// </summary>
    public int Days { get; set; }
    public DateTime LastDay { get; set; }
}

/// <summary>
/// Pairing: a 6-digit code shown on the cabinet, valid for a few minutes and for a few wrong tries, is
/// exchanged once for a random per-device token. Devices are kept in devices.json and can be removed one by one.
/// Thread-safe: used from the web server's threads.
/// </summary>
public sealed class Pairing
{
    readonly JsonStore<DevicesData> _store;
    readonly DevicesData _data;
    readonly object _gate = new();
    readonly Func<DateTime> _now;
    string? _code;
    DateTime _codeExpires;
    int _wrongTries;
    bool _codeFromNetwork;
    // Codes asked for over the network (no pairing yet): the earliest time the next one may be given, and how many
    // network codes in a row ended with wrong tries (each doubles the wait). A successful pairing clears both.
    DateTime _nextNetworkCode = DateTime.MinValue;
    DateTime _lastNetworkCode = DateTime.MinValue;
    int _strikes;
    DateTime _lockoutLogged = DateTime.MinValue;

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public const int MaxWrongTries = 5;
    /// <summary>The least time between two codes asked for over the network, and the first wait after a guessed-at code.</summary>
    public static readonly TimeSpan NetworkSpacing = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxLockout = TimeSpan.FromHours(1);
    /// <summary>
    /// A device not used on this many days the cabinet was on has to pair again. Days the cabinet was on, not days on
    /// the calendar: a cabinet that was switched off for months must not lose every device at its next start.
    /// </summary>
    public const int DeviceUnusedDays = 90;

    public Pairing(string path, Func<DateTime>? now = null)
    {
        _store = new JsonStore<DevicesData>(path, 1);
        _data = _store.Load();
        _now = now ?? (() => DateTime.UtcNow);
        lock (_gate) if (CountDay() | PruneUnused()) SaveUpkeep();
    }

    /// <summary>
    /// Saves what is only kept up to date (days, when a device was last seen). A full or locked disk must not keep the
    /// companion from starting or a paired device out: a later save writes it too.
    /// </summary>
    void SaveUpkeep()
    {
        try { _store.Save(_data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"paired devices could not be saved: {e.Message}"); }
    }

    /// <summary>Counts today if it is a new day, and starts the count of devices from before days were counted. True: something to save.</summary>
    bool CountDay()
    {
        bool changed = false;
        var today = _now().Date;
        if (today > _data.LastDay) { _data.Days++; _data.LastDay = today; changed = true; }
        foreach (var d in _data.Devices.Where(d => d.SeenDay == null || d.SeenDay > _data.Days)) { d.SeenDay = _data.Days; changed = true; }
        return changed;
    }

    /// <summary>
    /// A new code (replacing any earlier one), to be shown on the cabinet. For codes started on the cabinet itself or
    /// by a device that is already paired: never refused.
    /// </summary>
    public string NewCode()
    {
        lock (_gate) return Issue(fromNetwork: false);
    }

    /// <summary>
    /// A code asked for over the network by a device that is not paired. Refused (null, with the time left) while the
    /// wait since the last such code is not over: at least <see cref="NetworkSpacing"/>, doubling for each network code
    /// that ended with wrong tries, up to <see cref="MaxLockout"/>.
    /// </summary>
    public (string? Code, TimeSpan Wait) RequestCode()
    {
        lock (_gate)
        {
            var now = _now();
            // A network code that has been guessed at ends here, before the check: its strike counts now, so asking
            // for a new code after a few wrong tries (one short of the limit) meets the longer wait.
            RetireCode(now, force: _code != null && _codeFromNetwork && _wrongTries > 0);
            if (now < _nextNetworkCode)
            {
                if (_lockoutLogged != _nextNetworkCode && _strikes > 0)
                {
                    _lockoutLogged = _nextNetworkCode;
                    Log.Warn($"pairing codes from the network refused until {_nextNetworkCode:HH:mm:ss} UTC after {_strikes} code(s) ended with wrong tries");
                }
                return (null, _nextNetworkCode - now);
            }
            var code = Issue(fromNetwork: true);
            _lastNetworkCode = now;
            if (now + NetworkSpacing > _nextNetworkCode) _nextNetworkCode = now + NetworkSpacing; // only ever later
            return (code, TimeSpan.Zero);
        }
    }

    string Issue(bool fromNetwork)
    {
        RetireCode(_now(), force: true);
        _code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _codeExpires = _now() + CodeLifetime;
        _wrongTries = 0;
        _codeFromNetwork = fromNetwork;
        return _code;
    }

    /// <summary>
    /// Ends the current code if it has expired; a network code ending this way (or replaced, or cancelled) after wrong
    /// tries counts against the network the same as one ended by too many wrong tries.
    /// </summary>
    void RetireCode(DateTime now, bool force = false)
    {
        if (_code == null || (!force && now < _codeExpires)) return;
        if (_codeFromNetwork && _wrongTries > 0) Strike(now);
        _code = null;
    }

    void Strike(DateTime now)
    {
        _strikes++;
        var wait = TimeSpan.FromTicks(Math.Min(MaxLockout.Ticks, NetworkSpacing.Ticks << Math.Min(_strikes - 1, 20)));
        if (now + wait > _nextNetworkCode) _nextNetworkCode = now + wait;
    }

    public (string Code, DateTime Expires)? CurrentCode
    {
        get { lock (_gate) return _code != null && _now() < _codeExpires ? (_code, _codeExpires) : null; }
    }

    public void CancelCode() { lock (_gate) RetireCode(_now(), force: true); }

    /// <summary>Exchanges a code for a token. Null when the code is wrong or expired (too many wrong tries end it).</summary>
    public (PairedDevice Device, string Token)? Pair(string code, string name, string? address)
    {
        lock (_gate)
        {
            code = new string((code ?? "").Where(char.IsDigit).ToArray());
            RetireCode(_now());
            if (_code == null) return null;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(_code)))
            {
                if (++_wrongTries >= MaxWrongTries) { RetireCode(_now(), force: true); Log.Warn("pairing code ended after too many wrong tries"); }
                return null;
            }
            _code = null; // one device per code
            _strikes = 0;
            _nextNetworkCode = _lastNetworkCode == DateTime.MinValue ? DateTime.MinValue : _lastNetworkCode + NetworkSpacing;
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var device = new PairedDevice
            {
                Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(),
                Name = string.IsNullOrWhiteSpace(name) ? "Device" : name.Trim()[..Math.Min(name.Trim().Length, 60)],
                TokenHash = Hash(token),
                Created = _now(),
                LastSeen = _now(),
                LastAddress = address,
            };
            CountDay();
            device.SeenDay = _data.Days;
            _data.Devices.Add(device);
            _store.Save(_data);
            Log.Info($"paired {device.Name} ({device.Id}) from {address}");
            return (device, token);
        }
    }

    /// <summary>The device a token belongs to, or null. Notes when and from where it was last seen.</summary>
    public PairedDevice? Check(string? token, string? address)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Hash(token);
        lock (_gate)
        {
            var d = _data.Devices.FirstOrDefault(x => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.TokenHash), Encoding.ASCII.GetBytes(hash)));
            if (d == null) return null;
            var now = _now();
            // In this order: the day is counted, a device that lapsed is refused like one that is not known (also the
            // one asking), and only then does this use renew it.
            bool save = CountDay() | PruneUnused();
            bool lapsed = !_data.Devices.Contains(d);
            if (!lapsed && (d.SeenDay != _data.Days || d.LastSeen == null || now - d.LastSeen > TimeSpan.FromMinutes(5) || now < d.LastSeen || d.LastAddress != address))
            {
                d.SeenDay = _data.Days;
                d.LastSeen = now;
                d.LastAddress = address;
                save = true;
            }
            if (save) SaveUpkeep();
            return lapsed ? null : d;
        }
    }

    public List<PairedDevice> Devices()
    {
        lock (_gate)
        {
            if (CountDay() | PruneUnused()) SaveUpkeep();
            return _data.Devices.Select(d => d).ToList();
        }
    }

    /// <summary>Drops the devices not used on more than <see cref="DeviceUnusedDays"/> days the cabinet was on. True: something to save.</summary>
    bool PruneUnused()
    {
        var old = _data.Devices.Where(d => _data.Days - (d.SeenDay ?? _data.Days) > DeviceUnusedDays).ToList();
        foreach (var d in old)
        {
            _data.Devices.Remove(d);
            Log.Info($"device {d.Id} ({d.Name}) removed: not used on {DeviceUnusedDays} days the cabinet was on (last on {d.LastSeen ?? d.Created:d}); it pairs again with a code");
        }
        return old.Count > 0;
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            int n = _data.Devices.RemoveAll(d => d.Id == id);
            if (n > 0) { _store.Save(_data); Log.Info($"device {id} removed"); }
            return n > 0;
        }
    }

    public bool Rename(string id, string name)
    {
        lock (_gate)
        {
            var d = _data.Devices.FirstOrDefault(x => x.Id == id);
            if (d == null || string.IsNullOrWhiteSpace(name)) return false;
            d.Name = name.Trim()[..Math.Min(name.Trim().Length, 60)];
            _store.Save(_data);
            return true;
        }
    }

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
