using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Xml;
using Multiball.Core;

namespace Multiball.Platform;

/// <summary>
/// Reads what a .vpx says about itself. The file is a Windows compound file whose TableInfo storage holds the author's
/// fields as UTF-16 text. Whatever is missing or unreadable is null.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class VpxFile
{
    const int ReadExclusive = 0x10, ReadDenyWrite = 0x20, MaxText = 400;

    public static TableInfo Read(string path)
    {
        string? name = null, version = null, authors = null, released = null;
        IStorage? file = null, info = null;
        try
        {
            if (StgOpenStorage(path, 0, ReadDenyWrite, 0, 0, out file) == 0 && file!.OpenStorage("TableInfo", 0, ReadExclusive, 0, 0, out info) == 0)
            {
                name = Field(info!, "TableName");
                version = Field(info!, "TableVersion");
                authors = Field(info!, "AuthorName");
                released = Field(info!, "ReleaseDate");
            }
        }
        catch (COMException) { } // a damaged file: what was read so far
        finally
        {
            // now, not at some later collection: the table file stays in use until then
            if (info != null) Marshal.FinalReleaseComObject(info);
            if (file != null) Marshal.FinalReleaseComObject(file);
        }
        var (backglass, by) = Backglass(Path.ChangeExtension(path, ".directb2s"));
        return new(name, version, authors, released, File.GetLastWriteTimeUtc(path), backglass, by);
    }

    static string? Field(IStorage info, string name)
    {
        if (info.OpenStream(name, 0, ReadExclusive, 0, out var stream) != 0) return null;
        var read = Marshal.AllocHGlobal(4);
        try
        {
            var buf = new byte[MaxText * 2];
            Marshal.WriteInt32(read, 0);
            stream!.Read(buf, buf.Length, read);
            return Clean(Encoding.Unicode.GetString(buf, 0, Marshal.ReadInt32(read) & ~1));
        }
        finally
        {
            Marshal.FreeHGlobal(read);
            Marshal.FinalReleaseComObject(stream!);
        }
    }

    static string? Clean(string? s)
    {
        var t = string.Join(' ', new string((s ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return t.Length == 0 ? null : t;
    }

    /// <summary>The name and author in a backglass file's header; the rest of the file (tens of MB of pictures) is not read.</summary>
    static (string? Name, string? Author) Backglass(string path)
    {
        string? name = null, author = null;
        if (!File.Exists(path)) return (null, null);
        try
        {
            using var x = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true, IgnoreComments = true });
            if (!x.ReadToFollowing("DirectB2SData")) return (null, null);
            while (x.Read() && x.NodeType == XmlNodeType.Element && x.IsEmptyElement) // the header: a run of <X Value="…"/>
            {
                if (x.LocalName == "Name") name = Clean(x.GetAttribute("Value"));
                else if (x.LocalName == "Author") author = Clean(x.GetAttribute("Value"));
            }
        }
        catch (Exception e) when (e is IOException or XmlException or UnauthorizedAccessException) { }
        return (name, author);
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    static extern int StgOpenStorage(string name, nint priority, int mode, nint exclude, int reserved, out IStorage? storage);

    /// <summary>The first methods of the Windows interface, in its order; only the Open ones are used.</summary>
    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStorage
    {
        void CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, int mode, int r1, int r2, out IStream stream);
        [PreserveSig] int OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, nint r1, int mode, int r2, out IStream? stream);
        void CreateStorage([MarshalAs(UnmanagedType.LPWStr)] string name, int mode, int r1, int r2, out IStorage storage);
        [PreserveSig] int OpenStorage([MarshalAs(UnmanagedType.LPWStr)] string name, nint priority, int mode, nint exclude, int reserved, out IStorage? storage);
    }
}
