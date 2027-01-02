using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

// VRFW reads the entire ZIP. The game's CPK directory indexes a subset of the same bytes.
internal static class VrmodWriter
{
    const int Alignment = 2048;
    static readonly HashSet<string> Unlisted = Extensions("toml lua json md txt csv flac hca wav");
    static readonly HashSet<string> Deflated = Extensions(
        "toml lua json txt csv md xml ini cfg tsv glsl hlsl g4tx g4mg g4md g4pk g4pkm g4sk g4mt glb g4nv col g4cm bin objbin ptlb dll");
    static HashSet<string> Extensions(string names) =>
        new HashSet<string>(names.Split(' ').Select(x => "." + x), StringComparer.OrdinalIgnoreCase);

    sealed class Entry
    {
        public string Source, Directory, Name;
        public byte[] PathBytes;
        public uint Header, Data, Crc, Packed, Size;
        public ushort Method;
        // Deflated entries are read through the ZIP local record. Stored files allow direct range reads.
        public uint Start => Method == 0 ? Data : Header;
        public uint Length => Data - Start + Packed;
    }

    public static IEnumerator Write(string root, string id, string destination, Action<int> progress)
    {
        if (!File.Exists(Path.Combine(root, "mod.toml"))) throw new InvalidDataException("Missing mod.toml");
        // Enumerate before creating the temporary archive inside the private staging directory.
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length >= ushort.MaxValue) throw new InvalidDataException("Too many files for a ZIP32 .vrmod.");
        var entries = new List<Entry>();
        var listed = new List<Entry>();
        var buffer = new byte[128 * 1024];
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream);
        stream.Position = Alignment;
        foreach (string file in files) {
            string path = Path.GetRelativePath(root, file).Replace('\\', '/');
            string ext = Path.GetExtension(path);
            int slash = path.LastIndexOf('/');
            var entry = new Entry {
                Source = file, Name = path.Substring(slash + 1),
                Directory = "vrfwpack/" + id + (slash < 0 ? "" : "/" + path.Substring(0, slash)),
                PathBytes = Encoding.UTF8.GetBytes(path),
                Method = (ushort)(Deflated.Contains(ext) ? 8 : 0)
            };
            if (entry.PathBytes.Length > ushort.MaxValue) throw new InvalidDataException("Path too long: " + path);
            entries.Add(entry);
            bool indexed = !Unlisted.Contains(ext);
            if (indexed) listed.Add(entry);

            entry.Header = Offset(stream);
            using var input = File.OpenRead(entry.Source);
            entry.Size = Size32(input.Length);
            while (true) {
                WriteZipHeader(writer, entry, false);
                entry.Data = Offset(stream);
                uint crc = uint.MaxValue;
                using (var encoder = entry.Method == 8 ? new DeflateStream(stream, CompressionLevel.Optimal, true) : null) {
                    Stream output = encoder ?? (Stream)stream;
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
                        output.Write(buffer, 0, count);
                        for (int i = 0; i < count; i++) crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                        if (timer.ElapsedMilliseconds >= 25) {
                            progress?.Invoke((entries.Count - 1) * 100 / files.Length);
                            yield return null;
                            timer.Restart();
                        }
                    }
                }
                entry.Crc = ~crc;
                uint end = Offset(stream);
                entry.Packed = end - entry.Data;
                stream.Position = entry.Header;
                // CPK distinguishes compressed records by their smaller size, including the ZIP header.
                if (indexed && entry.Method == 8 && entry.Length >= entry.Size) {
                    input.Position = 0;
                    entry.Method = 0;
                    stream.SetLength(entry.Header);
                    continue;
                }
                WriteZipHeader(writer, entry, false);
                stream.Position = end;
                break;
            }
        }

        WriteCpk(writer, listed);
        uint central = Offset(stream);
        foreach (var entry in entries) WriteZipHeader(writer, entry, true);
        uint length = Offset(stream) - central;
        writer.Write(0x06054b50);
        writer.Write(0);
        writer.Write((ushort)entries.Count);
        writer.Write((ushort)entries.Count);
        writer.Write(length);
        writer.Write(central);
        writer.Write((ushort)0);
        Offset(stream);
    }

    static uint Offset(Stream stream) => Size32(stream.Position);
    static uint Size32(long size) => size >= uint.MaxValue
        ? throw new InvalidDataException("The .vrmod exceeds the ZIP32 size limit.") : checked((uint)size);

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i => {
        uint v = (uint)i;
        for (int j = 0; j < 8; j++) v = (v >> 1) ^ ((v & 1) == 0 ? 0u : 0xedb88320u);
        return v;
    }).ToArray();

    static void WriteZipHeader(BinaryWriter w, Entry e, bool central)
    {
        w.Write(central ? 0x02014b50 : 0x04034b50);
        if (central) w.Write((ushort)20);
        w.Write((ushort)20);
        w.Write((ushort)0x800); // UTF-8
        w.Write(e.Method);
        w.Write(0x00210000); // DOS 1980-01-01
        w.Write(e.Crc);
        w.Write(e.Packed);
        w.Write(e.Size);
        w.Write((ushort)e.PathBytes.Length);
        w.Write((ushort)0); // no extra fields
        if (central) {
            w.Write((ushort)0); // comment
            w.Write(0); // disk and internal attributes
            w.Write(0); // external attributes
            w.Write(e.Header);
        }
        w.Write(e.PathBytes);
    }

    static long Align(long n, int unit) => (n + unit - 1) / unit * unit;

    static void WriteCpk(BinaryWriter w, List<Entry> files)
    {
        var stream = w.BaseStream;
        var toc = new Utf("CpkTocInfo");
        var etoc = new Utf("CpkEtocInfo", true);
        toc.Column("DirName", Text);
        toc.Column("FileName", Text);
        toc.Column("FileSize", UInt);
        toc.Column("ExtractSize", UInt);
        toc.Column("FileOffset", ULong);
        toc.Column("ID", UInt);
        toc.Column("UserString", 0x3a, "<NULL>");
        etoc.Column("UpdateDateTime", ULong);
        etoc.Column("LocalDir", Text);
        long packed = 0, unpacked = 0;
        int index = 0;
        foreach (var e in files.OrderBy(f => f.Directory, StringComparer.OrdinalIgnoreCase)
                               .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)) {
            toc.Row(e.Directory, e.Name, e.Length, e.Size, e.Start - Alignment, index++);
            etoc.Row(0x07bc010100000000L, e.Directory); // 1980-01-01
            packed += e.Length;
            unpacked += e.Size;
        }
        etoc.Row(0, "");
        stream.Position = Align(stream.Position, Alignment);
        uint tocOffset = Offset(stream);
        long tocSize = toc.Packet(w, "TOC ");
        stream.Position = Align(stream.Position, Alignment);
        uint etocOffset = Offset(stream);
        long etocSize = etoc.Packet(w, "ETOC");
        long end = stream.Position;

        var header = new Utf("CpkHeader");
        header.Column("UpdateDateTime", ULong);
        header.Column("FileSize", 0x16);
        header.Column("ContentOffset", ULong);
        header.Column("ContentSize", ULong);
        header.Column("TocOffset", ULong);
        header.Column("TocSize", ULong);
        header.Column("TocCrc", 0x14);
        header.Column("EtocOffset", ULong);
        header.Column("EtocSize", ULong);
        foreach (string prefix in new[] { "Itoc", "Gtoc" }) {
            header.Column(prefix + "Offset", 0x16);
            header.Column(prefix + "Size", 0x16);
            header.Column(prefix + "Crc", 0x14);
        }
        header.Column("EnabledPackedSize", ULong);
        header.Column("EnabledDataSize", ULong);
        header.Column("TotalDataSize", 0x16);
        header.Column("Tocs", 0x14);
        foreach (string key in new[] { "Files", "Groups", "Attrs" }) header.Column(key, UInt);
        foreach (string key in new[] { "TotalFiles", "Directories", "Updates" }) header.Column(key, 0x14);
        foreach (string key in new[] { "Version", "Revision", "Align", "Sorted" }) header.Column(key, UShort);
        header.Column("EID", 0x12);
        header.Column("CpkMode", UInt);
        header.Column("Tvers", Text);
        header.Column("Comment", 0x1a);
        header.Column("Codec", UInt);
        header.Column("DpkItoc", UInt);
        header.Row(1, Alignment, tocOffset - Alignment, tocOffset, tocSize, etocOffset, etocSize,
            packed, unpacked, files.Count, 0, 0, 7, 2, Alignment, 1, 1, "N/A, DLL3.11.05", 0, 0);
        stream.Position = 0;
        if (header.Packet(w, "CPK ") > Alignment - 6) throw new InvalidDataException("CPK header overflow.");
        stream.Position = Alignment - 6;
        w.Write(Encoding.ASCII.GetBytes("(c)CRI"));
        stream.Position = end;
    }

    // CRI packet sizes are little-endian. @UTF uses big-endian fields and offsets relative to byte 8.
    const byte UShort = 0x52, UInt = 0x54, ULong = 0x56, Text = 0x5a;
    sealed class Utf
    {
        readonly MemoryStream columns = new MemoryStream(), rows = new MemoryStream(), strings = new MemoryStream();
        readonly Dictionary<string, long> offsets = new Dictionary<string, long>();
        readonly List<byte> types = new List<byte>();
        readonly long tableName;
        int count, width, rowCount;

        public Utf(string name, bool nullFirst = false)
        {
            if (nullFirst) Intern("<NULL>");
            tableName = Intern(name);
        }

        long Intern(string text)
        {
            if (offsets.TryGetValue(text, out long position)) return position;
            offsets.Add(text, position = strings.Length);
            var bytes = Encoding.UTF8.GetBytes(text);
            strings.Write(bytes, 0, bytes.Length);
            strings.WriteByte(0);
            return position;
        }

        static void Big(Stream s, long value, int bytes = 4)
        {
            for (int i = bytes - 1; i >= 0; i--) s.WriteByte((byte)(value >> (i * 8)));
        }

        static int Width(byte type) => type == UShort ? 2 : type == ULong ? 8 : 4;

        public void Column(string name, byte type, string constant = null)
        {
            count++;
            columns.WriteByte(type);
            Big(columns, Intern(name));
            if (constant != null) Big(columns, Intern(constant));
            if ((type & 0xf0) == 0x50) {
                types.Add(type);
                width += Width(type);
            }
        }

        public void Row(params object[] values)
        {
            if (values.Length != types.Count) throw new InvalidDataException("Incorrect CPK column count.");
            for (int i = 0; i < values.Length; i++)
                Big(rows, types[i] == Text ? Intern((string)values[i]) : Convert.ToInt64(values[i]), Width(types[i]));
            rowCount++;
        }

        public long Packet(BinaryWriter writer, string tag)
        {
            long rowStart = 24 + columns.Length;
            long stringStart = rowStart + rows.Length;
            long size = Align(stringStart + strings.Length, 8);
            writer.Write(Encoding.ASCII.GetBytes(tag));
            writer.Write(255);
            writer.Write(size + 8);
            writer.Write(Encoding.ASCII.GetBytes("@UTF"));
            var s = writer.BaseStream;
            Big(s, size);
            Big(s, rowStart);
            Big(s, stringStart);
            Big(s, size);
            Big(s, tableName);
            Big(s, count, 2);
            Big(s, width, 2);
            Big(s, rowCount);
            columns.WriteTo(s);
            rows.WriteTo(s);
            strings.WriteTo(s);
            for (long i = stringStart + strings.Length; i < size; i++) s.WriteByte(0);
            return size + 24;
        }
    }
}
