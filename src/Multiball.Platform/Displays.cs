using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Multiball.Platform;

/// <summary>An active monitor: identity (EDID, device path) and its mode on the desktop.</summary>
public sealed record DisplayInfo(
    string GdiName, string FriendlyName, string DevicePath, string Edid,
    int X, int Y, int Width, int Height, double RefreshHz, int Rotation)
{
    public override string ToString() => $"{FriendlyName} [{Edid}] {Width}x{Height} @ {RefreshHz:0.##} Hz at {X},{Y}{(Rotation != 0 ? $" rotated {Rotation}" : "")}";
}

/// <summary>Monitors by identity and putting a drifted mode back, through the Windows display APIs.</summary>
[SupportedOSPlatform("windows")]
public static class Displays
{
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    struct PathInfo
    {
        public LUID SrcAdapter; public uint SrcId, SrcModeIdx, SrcFlags;
        public LUID TgtAdapter; public uint TgtId, TgtModeIdx, OutputTech, Rotation, Scaling, RefreshNum, RefreshDen, ScanLine; public int Available; public uint TgtFlags;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct ModeInfo
    {
        [FieldOffset(0)] public uint InfoType; // 1 source, 2 target
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public LUID Adapter;
        [FieldOffset(16)] public uint SrcWidth;
        [FieldOffset(20)] public uint SrcHeight;
        [FieldOffset(24)] public uint SrcPixelFormat;
        [FieldOffset(28)] public int SrcX;
        [FieldOffset(32)] public int SrcY;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SourceName
    {
        public uint Type, Size; public LUID Adapter; public uint Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TargetName
    {
        public uint Type, Size; public LUID Adapter; public uint Id;
        public uint Flags, OutputTech; public ushort EdidManufacturer, EdidProduct; public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Friendly;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] pathArray, ref uint modes, [Out] ModeInfo[] modeArray, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName info);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName info);

    const uint QDC_ONLY_ACTIVE_PATHS = 2;

    public static List<DisplayInfo> Current()
    {
        for (int attempt = 0; attempt < 3; attempt++) // the topology can change between the two calls
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return new();
            var paths = new PathInfo[np];
            var modes = new ModeInfo[nm];
            int r = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero);
            if (r == 122 /* ERROR_INSUFFICIENT_BUFFER */) continue;
            if (r != 0) return new();
            var list = new List<DisplayInfo>();
            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var src = new SourceName { Type = 1, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId };
                var tgt = new TargetName { Type = 2, Size = (uint)Marshal.SizeOf<TargetName>(), Adapter = p.TgtAdapter, Id = p.TgtId };
                DisplayConfigGetDeviceInfo(ref src);
                DisplayConfigGetDeviceInfo(ref tgt);
                int x = 0, y = 0, w = 0, h = 0;
                if (p.SrcModeIdx < nm && modes[p.SrcModeIdx].InfoType == 1)
                {
                    var m = modes[p.SrcModeIdx];
                    x = m.SrcX; y = m.SrcY; w = (int)m.SrcWidth; h = (int)m.SrcHeight;
                }
                double hz = p.RefreshDen == 0 ? 0 : (double)p.RefreshNum / p.RefreshDen;
                int rot = p.Rotation switch { 2 => 90, 3 => 180, 4 => 270, _ => 0 };
                // EDID ids are big-endian: manufacturer as three letters, product as hex.
                ushort mfg = (ushort)((tgt.EdidManufacturer >> 8) | (tgt.EdidManufacturer << 8));
                string letters = new(new[] { (char)('A' - 1 + ((mfg >> 10) & 31)), (char)('A' - 1 + ((mfg >> 5) & 31)), (char)('A' - 1 + (mfg & 31)) });
                string edid = $"{letters}{tgt.EdidProduct:X4}";
                list.Add(new DisplayInfo(src.GdiName, string.IsNullOrEmpty(tgt.Friendly) ? $"Display {edid}" : tgt.Friendly, tgt.DevicePath ?? "", edid, x, y, w, h, Math.Round(hz, 2), rot));
            }
            return list;
        }
        return new();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public int L, T, R, B, WL, WT, WR, WB;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);

    /// <summary>
    /// The GDI name (\\.\DISPLAY2) of the monitor at a point, in this process's own coordinates: whatever the DPI
    /// scaling, a window library's display bounds and this agree, where they may not agree with QueryDisplayConfig.
    /// </summary>
    public static string? GdiNameAt(int x, int y)
    {
        var m = MonitorFromPoint(new POINT { X = x, Y = y }, 0 /* MONITOR_DEFAULTTONULL */);
        if (m == IntPtr.Zero) return null;
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>(), Device = "" };
        return GetMonitorInfoW(m, ref info) ? info.Device : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SdrWhiteInfo { public uint Type, Size; public LUID Adapter; public uint Id; public uint Level; }
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SdrWhiteInfo info);

    /// <summary>
    /// Where SDR white sits on an HDR monitor (Windows' "SDR content brightness"), in scRGB units (1.0 = 80 nits).
    /// Null if Windows does not say.
    /// </summary>
    public static double? SdrWhite(string gdiName)
    {
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return null;
        var paths = new PathInfo[np];
        var modes = new ModeInfo[nm];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return null;
        for (int i = 0; i < np; i++)
        {
            var p = paths[i];
            var src = new SourceName { Type = 1, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId };
            if (DisplayConfigGetDeviceInfo(ref src) != 0 || !string.Equals(src.GdiName, gdiName, StringComparison.OrdinalIgnoreCase)) continue;
            var w = new SdrWhiteInfo { Type = 11 /* GET_SDR_WHITE_LEVEL */, Size = (uint)Marshal.SizeOf<SdrWhiteInfo>(), Adapter = p.TgtAdapter, Id = p.TgtId };
            return DisplayConfigGetDeviceInfo(ref w) == 0 && w.Level > 0 ? w.Level / 1000.0 : null;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);

    const uint DM_POSITION = 0x20, DM_ORIENTATION = 0x80, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_FREQUENCY = 0x400000;
    const uint CDS_UPDATEREGISTRY = 0x1, CDS_NORESET = 0x10000000;

    /// <summary>
    /// Sets the monitor (by its GDI name, e.g. \\.\DISPLAY1) to the wanted position, size, refresh rate and
    /// rotation, saved for later sign-ins too. Returns an error text, or null when Windows accepted it.
    /// </summary>
    public static string? Apply(string gdiName, int x, int y, int width, int height, double hz, int rotation)
    {
        var dm = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>(), DeviceName = "", FormName = "" };
        if (!EnumDisplaySettings(gdiName, -1 /* ENUM_CURRENT_SETTINGS */, ref dm)) return $"cannot read the mode of {gdiName}";
        dm.PositionX = x; dm.PositionY = y;
        dm.PelsWidth = (uint)width; dm.PelsHeight = (uint)height;
        dm.DisplayFrequency = (uint)Math.Round(hz);
        dm.DisplayOrientation = (uint)(rotation / 90);
        dm.Fields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT | DM_FREQUENCY | DM_ORIENTATION;
        int r = ChangeDisplaySettingsEx(gdiName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY | CDS_NORESET, IntPtr.Zero);
        if (r != 0) return $"Windows refused the mode for {gdiName} (code {r})";
        r = ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); // apply all pending changes at once
        return r == 0 ? null : $"Windows could not apply the display change (code {r})";
    }
}
