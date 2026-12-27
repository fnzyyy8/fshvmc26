using System;

namespace VmControl;

/// <summary>Memilih port untuk proyek saat port aslinya sudah dipakai.</summary>
public static class PortPlan
{
    const int MaxTries = 100;

    /// <summary>Yang diingat dulu, lalu port aslinya, lalu naik satu demi satu.</summary>
    /// <returns>0 jika tidak ada yang bebas.</returns>
    public static int Pick(int wanted, int? remembered, Func<int, bool> free)
    {
        if (remembered is int before && free(before))
            return before;
        for (int p = wanted; p <= wanted + MaxTries && p <= 65535; p++)
            if (free(p))
                return p;
        return 0;
    }
}
