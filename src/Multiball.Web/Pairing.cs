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
}

public sealed class DevicesData
{
    public int SchemaVersion { get; set; } = 1;
    public List<PairedDevice> Devices { get; set; } = new();
}

/// <summary>
/// Pairing (R-REM-1): a 6-digit code shown on the cabinet, valid for a few minutes and for a few wrong tries, is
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

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public const int MaxWrongTries = 5;

    public Pairing(string path, Func<DateTime>? now = null)
    {
        _store = new JsonStore<DevicesData>(path, 1, d => d.SchemaVersion);
        _data = _store.Load();
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>A new code (replacing any earlier one), to be shown on the cabinet.</summary>
    public string NewCode()
    {
        lock (_gate)
        {
            _code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            _codeExpires = _now() + CodeLifetime;
            _wrongTries = 0;
            return _code;
        }
    }

    public (string Code, DateTime Expires)? CurrentCode
    {
        get { lock (_gate) return _code != null && _now() < _codeExpires ? (_code, _codeExpires) : null; }
    }

    public void CancelCode() { lock (_gate) _code = null; }

    /// <summary>Exchanges a code for a token. Null when the code is wrong or expired (too many wrong tries end it).</summary>
    public (PairedDevice Device, string Token)? Pair(string code, string name, string? address)
    {
        lock (_gate)
        {
            code = new string((code ?? "").Where(char.IsDigit).ToArray());
            if (_code == null || _now() >= _codeExpires) return null;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(_code)))
            {
                if (++_wrongTries >= MaxWrongTries) { _code = null; Log.Warn("pairing code ended after too many wrong tries"); }
                return null;
            }
            _code = null; // one device per code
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
            if (d.LastSeen == null || now - d.LastSeen > TimeSpan.FromMinutes(5) || d.LastAddress != address)
            {
                d.LastSeen = now;
                d.LastAddress = address;
                _store.Save(_data);
            }
            return d;
        }
    }

    public List<PairedDevice> Devices() { lock (_gate) return _data.Devices.Select(d => d).ToList(); }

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
