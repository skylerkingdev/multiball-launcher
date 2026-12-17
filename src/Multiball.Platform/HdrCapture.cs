using Multiball.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Multiball.Platform;

/// <summary>
/// Screen capture for a monitor in HDR. GDI's BitBlt clips an HDR desktop at SDR white, so bright tables come out
/// blown out. Here the monitor is read through DXGI desktop duplication as 16-bit float scRGB and brought down to
/// SDR: divided by the monitor's SDR white (Windows' "SDR content brightness"), highlights rolled off instead of
/// clipped, then sRGB-encoded to the same BGRA bytes BitBlt gives. Used only for a capture (a few frames a play).
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class HdrCapture
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    /// <summary>
    /// BGRA pixels of the rectangle, if it lies on one monitor that is in HDR; null if that monitor is SDR, or the
    /// read fails (the caller then uses BitBlt).
    /// </summary>
    public static byte[]? TryCapture(int x, int y, int w, int h)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                using (adapter)
                {
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    {
                        using (output)
                        {
                            var r = output.Description.DesktopCoordinates;
                            if (x < r.Left || y < r.Top || x + w > r.Right || y + h > r.Bottom) continue;
                            using var o6 = output.QueryInterfaceOrNull<IDXGIOutput6>();
                            if (o6 == null || o6.Description1.ColorSpace != ColorSpaceType.RgbFullG2084NoneP2020) return null; // SDR
                            return Read(adapter, o6, output.Description.DeviceName, x - r.Left, y - r.Top, w, h);
                        }
                    }
                }
            }
        }
        catch (Exception e) { Log.Warn($"HDR capture: {e.Message}"); }
        return null;
    }

    static byte[]? Read(IDXGIAdapter1 adapter, IDXGIOutput6 output, string gdiName, int x, int y, int w, int h)
    {
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, null, out ID3D11Device? made).CheckError();
        using var device = made!;
        // DuplicateOutput1 is refused (DXGI_ERROR_UNSUPPORTED) unless the thread is per-monitor DPI aware (v2).
        var was = SetThreadDpiAwarenessContext(new IntPtr(-4) /* PER_MONITOR_AWARE_V2 */);
        IDXGIOutputDuplication dupMade;
        try { dupMade = output.DuplicateOutput1(device, new[] { Format.R16G16B16A16_Float }); }
        finally { if (was != IntPtr.Zero) SetThreadDpiAwarenessContext(was); }
        using var dup = dupMade;
        var rotation = dup.Description.Rotation;
        // The first frame after duplicating holds the whole desktop; retry a few times if none comes at once.
        IDXGIResource? res = null;
        for (int i = 0; i < 4 && res == null; i++)
            if (dup.AcquireNextFrame(250, out _, out var got).Success) res = got;
        if (res == null) { Log.Warn("HDR capture: no frame from the monitor"); return null; }
        try
        {
            using var tex = res.QueryInterface<ID3D11Texture2D>();
            var d = tex.Description;
            using var staging = device.CreateTexture2D(new Texture2DDescription
            {
                Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1, Format = d.Format,
                SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
            });
            var ctx = device.ImmediateContext;
            ctx.CopyResource(staging, tex);
            var map = ctx.Map(staging, 0, MapMode.Read);
            try
            {
                double white = Displays.SdrWhite(gdiName) ?? 2.5; // 200 nits if Windows does not say
                var frame = new Frame(map.DataPointer, (int)map.RowPitch, (int)d.Width, (int)d.Height, rotation);
                return ToSdr(frame, x, y, w, h, (float)(1 / white), gdiName, white);
            }
            finally { ctx.Unmap(staging, 0); }
        }
        finally
        {
            res.Dispose();
            dup.ReleaseFrame();
        }
    }

    /// <summary>
    /// The duplicated frame, in the panel's own orientation; At(dx, dy) takes desktop coordinates (relative to the
    /// monitor) and finds the pixel through the rotation Windows applies.
    /// </summary>
    readonly unsafe struct Frame(IntPtr data, int pitch, int tw, int th, ModeRotation rotation)
    {
        public Half* At(int dx, int dy)
        {
            var (tx, ty) = rotation switch
            {
                ModeRotation.Rotate90 => (dy, th - 1 - dx),
                ModeRotation.Rotate180 => (tw - 1 - dx, th - 1 - dy),
                ModeRotation.Rotate270 => (tw - 1 - dy, dx),
                _ => (dx, dy),
            };
            return (Half*)((byte*)data + (long)ty * pitch) + tx * 4;
        }
    }

    // Linear 0..1 (after tone mapping) to sRGB bytes, by table.
    const int Steps = 4096;
    static readonly byte[] Srgb = BuildSrgb();
    static byte[] BuildSrgb()
    {
        var t = new byte[Steps + 1];
        for (int i = 0; i <= Steps; i++)
        {
            double v = (double)i / Steps;
            double s = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            t[i] = (byte)Math.Clamp(Math.Round(s * 255), 0, 255);
        }
        return t;
    }

    /// <summary>
    /// Values up to the knee pass unchanged. A frame whose highlights stay under SDR white (the wheel, an SDR game)
    /// is otherwise left as it is; one brighter than that has the part above the knee rolled off so its peak lands on
    /// white, instead of clipping.
    /// </summary>
    const float Knee = 0.8f;
    static float Tone(float v, float peak)
    {
        if (!(v > 0)) return 0; // also NaN
        if (v <= Knee || peak <= 1) return Math.Min(v, 1);
        float t = (v - Knee) / (peak - Knee);
        return Math.Min(1, Knee + (1 - Knee) * (1 - MathF.Exp(-3 * t)) / (1 - MathF.Exp(-3)));
    }

    static unsafe byte[] ToSdr(Frame frame, int x, int y, int w, int h, float scale, string gdiName, double white)
    {
        // The highlight peak: the 99.7th percentile of the brightest channel, on a sample of the pixels.
        var sample = new List<float>(w * h / 64 + 1);
        for (int row = 0; row < h; row += 8)
            for (int c = 0; c < w; c += 8)
            {
                var p = frame.At(x + c, y + row);
                sample.Add(Math.Max((float)p[0], Math.Max((float)p[1], (float)p[2])) * scale);
            }
        sample.Sort();
        float peak = sample.Count == 0 ? 1 : Math.Max(1, sample[(int)(sample.Count * 0.997)]);
        Log.Info($"HDR capture: {gdiName} (SDR white {white * 80:0} nits), highlights at {peak:0.00}x SDR white{(peak > 1.02 ? ", rolled off" : "")}");

        var bgra = new byte[w * h * 4];
        Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = 2 }, row =>
        {
            int o = row * w * 4;
            for (int c = 0; c < w; c++, o += 4)
            {
                var p = frame.At(x + c, y + row);
                bgra[o + 2] = Srgb[(int)(Tone((float)p[0] * scale, peak) * Steps)];
                bgra[o + 1] = Srgb[(int)(Tone((float)p[1] * scale, peak) * Steps)];
                bgra[o + 0] = Srgb[(int)(Tone((float)p[2] * scale, peak) * Steps)];
                bgra[o + 3] = 255;
            }
        });
        return bgra;
    }
}
