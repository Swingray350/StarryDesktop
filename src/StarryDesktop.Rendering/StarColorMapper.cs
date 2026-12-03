#nullable enable

using SkiaSharp;

namespace StarryDesktop.Rendering;

/// <summary>
/// 恒星の B-V 色指数から黒体放射に基づく自然な星色を算出します。
/// </summary>
public static class StarColorMapper
{
    /// <summary>
    /// B-V 色指数を画面表示向けの控えめな彩度の星色（RGB）へ変換します。
    /// 欠損時（null）はわずかに青みを帯びた白色を返します。
    /// </summary>
    public static SKColor FromBvIndex(double? bvColorIndex)
    {
        double bv = bvColorIndex is { } value && double.IsFinite(value)
            ? Math.Clamp(value, -0.4, 2.0)
            : 0.15;

        // Ballesteros の経験式により B-V 色指数から有効温度（ケルビン）を推定する
        double temperature = 4600.0 * (1.0 / (0.92 * bv + 1.7) + 1.0 / (0.92 * bv + 0.62));
        temperature = Math.Clamp(temperature, 2000.0, 30000.0);

        (double r, double g, double b) = KelvinToRgb(temperature);

        // 原色寄りの過度な発色を抑え、肉眼・天体写真に近い自然な星色へ寄せるため白とブレンドする
        const double whiteMix = 0.20;
        byte finalR = ToByte((r * (1.0 - whiteMix) + whiteMix) * 255.0);
        byte finalG = ToByte((g * (1.0 - whiteMix) + whiteMix) * 255.0);
        byte finalB = ToByte((b * (1.0 - whiteMix) + whiteMix) * 255.0);

        return new SKColor(finalR, finalG, finalB, 255);
    }

    private static (double R, double G, double B) KelvinToRgb(double kelvin)
    {
        double temp = kelvin / 100.0;

        double r;
        if (temp <= 66.0)
        {
            r = 255.0;
        }
        else
        {
            r = 329.698727446 * Math.Pow(temp - 60.0, -0.1332047592);
        }

        double g;
        if (temp <= 66.0)
        {
            g = 99.4708025861 * Math.Log(temp) - 161.1195681661;
        }
        else
        {
            g = 288.1221695283 * Math.Pow(temp - 60.0, -0.0755148492);
        }

        double b;
        if (temp >= 66.0)
        {
            b = 255.0;
        }
        else if (temp <= 19.0)
        {
            b = 0.0;
        }
        else
        {
            b = 138.5177312231 * Math.Log(temp - 10.0) - 305.0447927307;
        }

        return (
            Math.Clamp(r / 255.0, 0.0, 1.0),
            Math.Clamp(g / 255.0, 0.0, 1.0),
            Math.Clamp(b / 255.0, 0.0, 1.0));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
