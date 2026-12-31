using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DttPower;

/// <summary>
/// Intel DTT 的功耗动作表。DTT 启动时先看 override.dv 里有没有这张表，没有才用 BIOS 的，
/// 所以只增删 override.dv 里的一个键就能改功耗，不动 BIOS 和驱动文件，其他键原样保留。
/// </summary>
static class Dtt
{
    const string TableKey = "/shared/export/apat";
    const int HeaderSize = 0x94;

    static readonly string Intel = Path.Combine(Environment.SystemDirectory, @"drivers\DriverData\Intel");
    static readonly string OverrideFile = Path.Combine(Intel, @"IPF\dv\override.dv");

    /// <summary>DTT 每次启动都把实际加载的表写到这里。</summary>
    static readonly string LoadedFile = Path.Combine(Intel, @"DTT\Backup\apat.backup");

    public static bool IsCustom() => ReadOverride().Entries.Exists(e => e.Key == TableKey);

    /// <summary>DTT 现在用的上限：显卡到 65°C 后的 CPU 功耗（W）。</summary>
    public static int LoadedWatts()
    {
        var table = Loaded();
        for (int i = 1; i < table.Count; i += 6)
            if (table[i + 1] is "performance_discrete" && table[i + 4] is "PL1PowerLimit")
                return int.Parse((string)table[i + 5]) / 1000;
        throw new InvalidDataException("DTT 的动作表里没有独显档的功耗。");
    }

    public static bool IsLoaded(int watts) => Same(Loaded(), TableFor(watts));

    /// <summary>没有自定义时，核对 DTT 当前加载的表与已验证的机型参数。</summary>
    public static bool BiosTableMatches() => IsCustom() || Same(Loaded(), Msi15M1.DefaultTable());

    public static byte[]? Snapshot() => File.Exists(OverrideFile) ? File.ReadAllBytes(OverrideFile) : null;

    /// <summary>只添加或删除本工具的键，保留其余键和文件头。</summary>
    internal static byte[]? WithLimit(byte[]? original, int? watts)
    {
        var (header, entries) = ParseOverride(original ?? NewHeader());
        entries.RemoveAll(e => e.Key == TableKey);
        if (watts is int w) entries.Add(new Entry(1, TableKey, 7, SerializeTable(TableFor(w))));
        return entries.Count > 0 ? BuildOverride(header, entries) : null;
    }

    /// <summary>写完要 <see cref="Reload"/> 才生效。保存原始内容，以便设备重启失败时回退。</summary>
    public static void Write(byte[]? file)
    {
        if (file is null)
        {
            if (File.Exists(OverrideFile)) File.Delete(OverrideFile);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(OverrideFile)!);
        File.WriteAllBytes(OverrideFile, file);
    }

    /// <summary>表只在 IPF 核心启动时读取，重启 IPF 处理器设备就会重读，约 3 秒。</summary>
    public static void Reload()
    {
        DateTime start = DateTime.UtcNow;
        Device.Restart("ipf_cpu");
        for (int i = 0; i < 80; i++)
        {
            Thread.Sleep(250);
            if (File.GetLastWriteTimeUtc(LoadedFile) < start) continue;
            Thread.Sleep(500); // 等它写完
            return;
        }
        throw new InvalidOperationException("DTT 在 20 秒内没有重新加载。");
    }

    /// <summary>原始的 override.dv 留一份在程序旁边，内容相同就不重复存。</summary>
    public static void Backup(byte[] file)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "backup");
        Directory.CreateDirectory(dir);
        string copy = Path.Combine(dir, $"override-{Convert.ToHexString(SHA256.HashData(file))[..8]}.dv");
        if (!File.Exists(copy)) File.WriteAllBytes(copy, file);
    }

    // ---- 动作表：第 1 项是版本号，之后每 6 项一行：编号、档位、设备、域、动作、参数 ----

    static List<object> Loaded() => File.Exists(LoadedFile)
        ? ParseTable(File.ReadAllBytes(LoadedFile))
        : throw new InvalidOperationException("没有找到 Intel DTT 加载的动作表，DTT 可能没有运行。");

    internal static List<object> TableFor(int watts)
    {
        if (watts is < TotalPower.MinCpuWatts or > TotalPower.MaxCpuWatts)
            throw new ArgumentOutOfRangeException(nameof(watts), "CPU 功耗上限必须在 45 到 150 W 之间。");
        var table = Msi15M1.DefaultTable();
        int changed = 0;
        for (int i = 1; i < table.Count; i += 6)
        {
            if (table[i + 1] is not ("performance_discrete" or "manual_discrete")) continue;
            if (table[i + 4] is not ("PL1MAX" or "PL1MIN" or "PL1PowerLimit" or "PL2PowerLimit")) continue;
            // 保留 BIOS 的温控下限（65 W），只有用户所选上限更低时才跟着降低。
            int mw = watts * 1000;
            if (table[i + 4] is "PL1MIN") mw = Math.Min(mw, int.Parse((string)table[i + 5]));
            table[i + 5] = mw.ToString();
            changed++;
        }
        if (changed != 8) throw new InvalidDataException("DTT 独显档的功耗参数数量与预期不符。");
        return table;
    }

    /// <summary>DTT 写出的表行序不同，设备也只留短名，所以按内容比。</summary>
    static bool Same(List<object> a, List<object> b) => Rows(a).SequenceEqual(Rows(b));

    static IEnumerable<string> Rows(List<object> table) => table.Skip(1).Chunk(6)
        .Select(r => string.Join('|', r[0], r[1], ((string)r[2]).Split('.')[^1], r[3], r[4], r[5]))
        .Order(StringComparer.Ordinal);

    static List<object> ParseTable(byte[] data)
    {
        var items = new List<object>();
        using var r = new BinaryReader(new MemoryStream(data));
        while (r.BaseStream.Position < data.Length)
        {
            uint type = r.ReadUInt32();
            ulong value = r.ReadUInt64(); // 整数本身，或字符串的长度
            items.Add(type switch
            {
                4 => (object)value,
                8 => Text(r.ReadBytes(checked((int)value))),
                _ => throw new InvalidDataException($"DTT 的动作表里有不认识的类型 {type}。"),
            });
        }
        return items;
    }

    internal static byte[] SerializeTable(List<object> items)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        foreach (object item in items)
        {
            if (item is ulong n)
            {
                w.Write(4u);
                w.Write(n);
                continue;
            }
            byte[] text = Encoding.Latin1.GetBytes((string)item + '\0');
            w.Write(8u);
            w.Write((ulong)text.Length);
            w.Write(text);
        }
        return stream.ToArray();
    }

    // ---- override.dv：0x94 字节的头，之后是一串键值 ----

    sealed record Entry(uint Flags, string Key, uint Type, byte[] Value);

    static (byte[] Header, List<Entry> Entries) ReadOverride() =>
        ParseOverride(Snapshot() ?? NewHeader());

    static (byte[] Header, List<Entry> Entries) ParseOverride(byte[] file)
    {
        // 头：E5 1F、头长、版本 2.x、标志（0x40000000 是压缩）；0x6C 内容的 SHA-256，0x8C 内容长度，0x90 "KEYS"
        if (file.Length < HeaderSize || BitConverter.ToUInt32(file, 0) != 0x00941FE5 || file[7] != 2 ||
            (file[11] & 0x40) != 0 || Text(file[0x90..0x94]) != "KEYS")
            throw new InvalidDataException("override.dv 的格式和预期不同，没有修改。");

        var entries = new List<Entry>();
        using var r = new BinaryReader(new MemoryStream(file));
        r.BaseStream.Position = HeaderSize;
        long end = HeaderSize + (long)BitConverter.ToUInt32(file, 0x8C);
        if (end != file.Length) throw new InvalidDataException("override.dv 的内容长度与文件头不符，没有修改。");
        while (r.BaseStream.Position < end)
        {
            if (r.ReadUInt16() != 0xA0D8) throw new InvalidDataException("override.dv 的内容和预期不同，没有修改。");
            entries.Add(new Entry(r.ReadUInt32(), Text(ReadField()), r.ReadUInt32(), ReadField()));
        }
        return (file[..HeaderSize], entries);

        byte[] ReadField()
        {
            int length = r.ReadInt32();
            if (length < 0 || length > end - r.BaseStream.Position)
                throw new InvalidDataException("override.dv 条目不完整，没有修改。");
            return r.ReadBytes(length);
        }
    }

    static byte[] BuildOverride(byte[] header, List<Entry> entries)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(header);
        foreach (var e in entries)
        {
            byte[] key = Encoding.Latin1.GetBytes(e.Key + '\0');
            w.Write((ushort)0xA0D8);
            w.Write(e.Flags);
            w.Write(key.Length);
            w.Write(key);
            w.Write(e.Type);
            w.Write(e.Value.Length);
            w.Write(e.Value);
        }
        byte[] file = stream.ToArray();
        SHA256.HashData(file.AsSpan(HeaderSize)).CopyTo(file, 0x6C);
        BitConverter.GetBytes(file.Length - HeaderSize).CopyTo(file, 0x8C);
        return file;
    }

    static byte[] NewHeader()
    {
        var header = new byte[HeaderSize];
        new byte[] { 0xE5, 0x1F, 0x94, 0, 0, 0, 0, 2 }.CopyTo(header, 0);
        Encoding.Latin1.GetBytes("override").CopyTo(header, 0x0C);
        Encoding.Latin1.GetBytes("Primitive Overrides").CopyTo(header, 0x2C);
        Encoding.Latin1.GetBytes("KEYS").CopyTo(header, 0x90);
        return header;
    }

    static string Text(byte[] bytes) => Encoding.Latin1.GetString(bytes).TrimEnd('\0');
}
