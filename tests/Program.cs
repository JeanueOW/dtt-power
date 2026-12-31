using DttPower;
using System.Buffers.Binary;
using System.Security.Cryptography;

// 离线回归。只调用内存中的编解码和配置计算，不写注册表或系统文件，不重启设备。
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

// 旧版的 150 W 设置只增加 30 W，升级后要允许重按“应用”。
Check(new PowerState(150, true, 30).Mismatch, "legacy cap");
Check(new PowerState(150, true, 0).Mismatch, "missing driver setting");
Check(!new PowerState(105, true, 30).Mismatch, "existing 105 W");
Check(!new PowerState(65, false, 0).Mismatch, "factory state");
Check(TotalPower.Decode(null) == 0, "no override");
Check(TotalPower.Decode(new byte[10]) == null, "truncated data");
Check(TotalPower.Decode(75) == null, "foreign type");
Check(TotalPower.MaxCpuWatts == 150 && TotalPower.GpuWatts == 175, "max budget");
Check(TotalPower.BiosTarget == 255 && TotalPower.ExtraFor(150) == 75, "max target");

byte[] reference = Convert.FromHexString(
    "2305101C01D0020000000000000000000000000000000000002805A000C8000000D8FF0000000000000000000000000000");
Check(TotalPower.Block(75).SequenceEqual(reference), "150 W driver profile");
var baseline = Dtt.TableFor(65);
// 固件参考表的摘要。开源构建不依赖本机配置文件或 BIOS 镜像。
const string referenceHash = "5B2CC7536FE812160C05F265A7A92F8702A4A8FAC89204DF686219AA8F63B2E4";
Check(Convert.ToHexString(SHA256.HashData(Dtt.SerializeTable(Msi15M1.DefaultTable()))) == referenceHash, "MS-15M1 APAT");
Check(Convert.ToHexString(SHA256.HashData(Dtt.SerializeTable(baseline))) == referenceHash, "65 W defaults");
for (int w = 45; w <= 150; w += 5)
{
    int extra = TotalPower.ExtraFor(w);
    Check(extra == Math.Max(0, w - 75), $"extra at {w} W");
    var state = new PowerState(w, true, extra);
    Check(!state.Mismatch && state.Target >= w + 175, $"target at {w} W");
    if (extra > 0)
    {
        var block = TotalPower.Block(extra);
        Check(TotalPower.Decode(block) == extra, $"decode at {w} W");
        var expected = reference.ToArray();
        BinaryPrimitives.WriteInt16LittleEndian(expected.AsSpan(0x19), (short)((90 + extra) * 8));
        Check(block.SequenceEqual(expected), $"non-AC fields at {w} W");
    }

    var table = Dtt.TableFor(w);
    int matched = 0;
    var expectedTable = baseline.ToArray();
    for (int i = 1; i < baseline.Count; i += 6)
    {
        if (baseline[i + 1] is not ("performance_discrete" or "manual_discrete")) continue;
        if (baseline[i + 4] is not ("PL1MAX" or "PL1MIN" or "PL1PowerLimit" or "PL2PowerLimit")) continue;
        int value = baseline[i + 4] is "PL1MIN" ? Math.Min(65, w) : w;
        expectedTable[i + 5] = (1000 * value).ToString();
        matched++;
    }
    Check(matched == 8 && table.SequenceEqual(expectedTable), $"DTT table at {w} W");
    var file = Dtt.WithLimit(null, w)!;
    Check(file.SequenceEqual(Dtt.WithLimit(file, w)!), $"repeat at {w} W");
    Check(Dtt.WithLimit(file, null) == null, $"remove at {w} W");
}

for (int i = 0; i < reference.Length; i++)
{
    var other = reference.ToArray();
    other[i] ^= 1;
    // 修改插电目标高字节可能恰好得到另一档合法值。
    if (i != 0x1A) Check(TotalPower.Decode(other) == null, $"foreign byte {i}");
}
Reject<ArgumentOutOfRangeException>(() => TotalPower.Block(76));
Reject<ArgumentOutOfRangeException>(() => Dtt.TableFor(151));
Reject<ArgumentOutOfRangeException>(() => Dtt.TableFor(44));
Reject<InvalidDataException>(() => Dtt.WithLimit(Dtt.WithLimit(null, 75)![..^1], 150));
Console.WriteLine("PASS: 22 profiles, AC-only changes, legacy settings, restore and invalid data.");
