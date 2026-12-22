using System.Runtime.InteropServices;

namespace Multiball.Platform;

/// <summary>
/// The two sounds of the Take pictures button: a camera shutter, and a low double tone when nothing usable was on the
/// screens. Heard over a running game, where nothing can be shown.
/// </summary>
public static class Sounds
{
    const int Rate = 44100;
    const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    static IntPtr _shutter, _nothing;

    public static void Shutter() => Play(ref _shutter, ShutterWav);
    public static void Nothing() => Play(ref _nothing, NothingWav);

    // Windows reads the sound from this memory while it plays, so it is kept for as long as the program runs.
    static void Play(ref IntPtr at, Func<byte[]> make)
    {
        if (at == IntPtr.Zero)
        {
            var wav = make();
            at = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, at, wav.Length);
        }
        PlaySound(at, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
    }

    /// <summary>A real camera's shutter: "Camera Shutter Click" by Kodack, freesound.org/s/271010, public domain (CC0).</summary>
    public static byte[] ShutterWav()
    {
        using var s = typeof(Sounds).Assembly.GetManifestResourceStream("shutter.wav")!;
        var wav = new byte[s.Length];
        s.ReadExactly(wav);
        return wav;
    }
    /// <summary>Two low tones.</summary>
    public static byte[] NothingWav() => Wav(0.36, t =>
    {
        double at = t < 0.18 ? t : t - 0.18;
        double edge = Math.Clamp(Math.Min(at, 0.15 - at) / 0.01, 0, 1); // no clicks at the ends
        return Math.Sin(2 * Math.PI * (t < 0.18 ? 220 : 165) * t) * edge * 0.6;
    });

    static byte[] Wav(double seconds, Func<double, double> sample)
    {
        int n = (int)(seconds * Rate);
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)(Math.Clamp(sample((double)i / Rate), -1, 1) * short.MaxValue));
        w.Flush();
        return m.ToArray();
    }
}
