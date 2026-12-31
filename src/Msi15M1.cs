using System.Globalization;

namespace DttPower;

/// <summary>MS-15M1、E15M1IMS.915 的 APAT 默认参数。表中功率使用毫瓦。</summary>
static class Msi15M1
{
    public static List<object> DefaultTable()
    {
        // 版本号后每行六项。动作编号由固件定义，电池档没有 PL1PowerLimit 项。
        List<object> table = [2UL];
        //    ID  档位                     温控表         PL1 最大/最小/设定    PL2  PL4（W）
        Add( 1, "performance_uma",      "p_uma",      150, 130, 150, 220, 330);
        Add(14, "manual_uma",           "p_uma",      150, 130, 150, 220, 330);
        Add( 3, "performance_discrete", "p_discrete",  65,  65,  65,  65, 330);
        Add(15, "manual_discrete",      "p_discrete",  65,  65,  65,  65, 330);
        Add(10, "performance_DC",       "b_discrete",  45,  30, null, 45,  80);
        Add(16, "manual_DC",            "b_discrete",  45,  30, null, 45,  80);
        Add( 4, "balance_uma",          "p_uma",      140, 110, 140, 220, 330);
        Add( 5, "balance_discrete",     "b_discrete",  55,  30,  55,  55, 330);
        Add(11, "balance_DC",           "b_discrete",  40,  30, null, 45,  80);
        Add( 6, "silent",               "silent",      30,   5,  30,  30, 330);
        Add(12, "silent_DC",            "silent",      30,   5, null, 30,  80);
        Add( 7, "super battery",        "silent",      15,   5,  15,  15, 330);
        Add(13, "battery_DC",           "silent",      15,   5, null, 15,  80);
        return table;

        void Add(ulong id, string name, string psvt, int max, int min, int? pl1, int pl2, int pl4)
        {
            table.AddRange([id, name, @"\_SB_.IETM", 14UL, "PSVT", psvt]);
            Limit("PL1MAX", max);
            Limit("PL1MIN", min);
            if (pl1.HasValue) Limit("PL1PowerLimit", pl1.Value);
            Limit("PL2PowerLimit", pl2);
            Limit("PL4PowerLimit", pl4);

            void Limit(string code, int watts) => table.AddRange(
                [id, name, @"\_SB_.PC00.TCPU", 9UL, code, (watts * 1000).ToString(CultureInfo.InvariantCulture)]);
        }
    }
}
