#nullable enable

using SkiaSharp;
using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Data;
using StarryDesktop.Core.Models;

namespace StarryDesktop.Rendering;

/// <summary>
/// 星空レンダリング結果のPNGバイト列および統計情報を保持します。
/// </summary>
/// <param name="PngBytes">生成されたPNG画像データ。</param>
/// <param name="VisibleStarsCount">画面内に描画された恒星の数。</param>
/// <param name="DrawnConstellationSegmentsCount">画面内に描画された星座線分の数。</param>
public sealed record SkyRenderResult(
    byte[] PngBytes,
    int VisibleStarsCount,
    int DrawnConstellationSegmentsCount);

/// <summary>
/// 天文カタログと観測条件から、リアルな疑似星空＋星座線のPNG画像を生成するレンダラーです。
/// 昼間であっても太陽による昼光は描画せず、常にその時刻の星配置を深い夜空として再現します。
/// </summary>
public sealed class SkyRenderer
{
    private readonly record struct DrawableStar(
        float X,
        float Y,
        double AltitudeDeg,
        double Magnitude,
        SKColor Color);

    /// <summary>
    /// 指定されたカタログと描画条件に基づいて星空を描画し、PNGバイト列および統計を返します。
    /// </summary>
    public SkyRenderResult Render(StarCatalog catalog, SkyRenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(options);

        int width = Math.Clamp(options.Width, 64, 7680);
        int height = Math.Clamp(options.Height, 64, 4320);

        double lstDeg = AstroCalculator.CalculateLocalSiderealTimeDeg(
            options.ObservationTimeUtc,
            options.LongitudeDeg);

        var camera = new SkyCamera(
            options.ViewAzimuthDeg,
            options.ViewAltitudeDeg,
            options.FieldOfViewDeg,
            width,
            height);

        // 1080pを基準としたスケール係数。プレビュー縮小画像や4Kでも星・線の見た目を揃える
        float scale = Math.Clamp(Math.Min(width, height) / 1080f, 0.45f, 2.5f);

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null)
        {
            throw new InvalidOperationException("Failed to create SkiaSharp drawing surface.");
        }

        SKCanvas canvas = surface.Canvas;
        canvas.Clear(new SKColor(3, 6, 15));

        DrawNightSkyBackground(canvas, camera, width, height);

        int drawnSegments = 0;
        if (options.ShowConstellationLines)
        {
            drawnSegments = DrawConstellationLines(canvas, catalog, options, camera, lstDeg, scale);
        }

        int visibleStars = DrawStars(canvas, catalog, options, camera, lstDeg, scale);

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new SkyRenderResult(data.ToArray(), visibleStars, drawnSegments);
    }

    /// <summary>
    /// 星空を描画し、PNGバイト列のみを返します。
    /// </summary>
    public byte[] RenderToPngBytes(StarCatalog catalog, SkyRenderOptions options)
    {
        return Render(catalog, options).PngBytes;
    }

    /// <summary>
    /// 星空を描画し、指定パスへPNGファイルとして保存します。
    /// </summary>
    public SkyRenderResult RenderToFile(StarCatalog catalog, SkyRenderOptions options, string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output path must not be empty.", nameof(outputPath));
        }

        SkyRenderResult result = Render(catalog, options);
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(outputPath, result.PngBytes);
        return result;
    }

    private static void DrawNightSkyBackground(SKCanvas canvas, SkyCamera camera, int width, int height)
    {
        // 高速かつ任意の仰角・視野角で地平線の湾曲まで正確に表現するため、低解像度グリッドから補間拡大する
        const int gridW = 72;
        const int gridH = 44;

        using var bgBitmap = new SKBitmap(gridW, gridH, SKColorType.Rgba8888, SKAlphaType.Premul);

        for (int gy = 0; gy < gridH; gy++)
        {
            float sy = gridH > 1 ? gy * (height - 1f) / (gridH - 1f) : 0f;
            for (int gx = 0; gx < gridW; gx++)
            {
                float sx = gridW > 1 ? gx * (width - 1f) / (gridW - 1f) : 0f;
                double altDeg = camera.UnprojectAltitudeDeg(sx, sy);
                bgBitmap.SetPixel(gx, gy, EvaluateSkyGradientColor(altDeg));
            }
        }

        using var bgImage = SKImage.FromBitmap(bgBitmap);
        using var paint = new SKPaint
        {
            IsAntialias = true
        };

        var destRect = new SKRect(0, 0, width, height);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        canvas.DrawImage(bgImage, destRect, sampling, paint);
    }

    private static SKColor EvaluateSkyGradientColor(double altDeg)
    {
        if (altDeg < 0.0)
        {
            // 地平線直下は薄い霞から素早く暗い地上シルエットへ落とす
            double tGround = Math.Clamp(-altDeg / 2.2, 0.0, 1.0);
            tGround = SmoothStep(0.0, 1.0, tGround);
            return LerpColor(new SKColor(15, 29, 52), new SKColor(3, 6, 12), tGround);
        }

        if (altDeg < 18.0)
        {
            // 地平線付近のわずかな大気光から中空の深い紺色へ遷移する
            double tLow = SmoothStep(0.0, 18.0, altDeg);
            return LerpColor(new SKColor(17, 33, 60), new SKColor(7, 15, 34), tLow);
        }

        // 中空から天頂付近の深い夜空へ遷移する
        double tHigh = SmoothStep(18.0, 80.0, altDeg);
        return LerpColor(new SKColor(7, 15, 34), new SKColor(2, 5, 14), tHigh);
    }

    private static int DrawConstellationLines(
        SKCanvas canvas,
        StarCatalog catalog,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        float scale)
    {
        float margin = 80f * scale;
        float minX = -margin;
        float maxX = camera.Width + margin;
        float minY = -margin;
        float maxY = camera.Height + margin;

        double baseOpacity = Math.Clamp(options.ConstellationLineOpacity, 0.02, 1.0);
        float strokeWidth = 1.15f * scale;
        float trimPx = 5.5f * scale;

        using var linePaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            StrokeCap = SKStrokeCap.Round
        };

        int drawnCount = 0;

        foreach (ConstellationLineSet constellation in catalog.Constellations)
        {
            if (options.FamousConstellationsOnly && !constellation.IsFamous)
            {
                continue;
            }

            foreach (ConstellationSegment segment in constellation.Segments)
            {
                HorizontalCoordinate h1 = AstroCalculator.EquatorialToHorizontal(
                    segment.Ra1Deg,
                    segment.Dec1Deg,
                    options.LatitudeDeg,
                    lstDeg);

                HorizontalCoordinate h2 = AstroCalculator.EquatorialToHorizontal(
                    segment.Ra2Deg,
                    segment.Dec2Deg,
                    options.LatitudeDeg,
                    lstDeg);

                // 両端とも地平線下に沈んでいる線分は描画しない
                if (h1.AltitudeDeg < 0.0 && h2.AltitudeDeg < 0.0)
                {
                    continue;
                }

                // 片側だけ地平線下にある場合は、地平線（高度0度）との交点までクリップして自然に途切れさせる
                if (h1.AltitudeDeg < 0.0)
                {
                    h1 = ClipSegmentToHorizon(h2, h1);
                }
                else if (h2.AltitudeDeg < 0.0)
                {
                    h2 = ClipSegmentToHorizon(h1, h2);
                }

                ProjectedPoint? p1 = camera.Project(h1);
                ProjectedPoint? p2 = camera.Project(h2);
                if (p1 is null || p2 is null)
                {
                    continue;
                }

                float x1 = p1.Value.X;
                float y1 = p1.Value.Y;
                float x2 = p2.Value.X;
                float y2 = p2.Value.Y;

                // バウンディングボックスによる簡易画面外カリング
                if ((x1 < minX && x2 < minX) || (x1 > maxX && x2 > maxX) ||
                    (y1 < minY && y2 < minY) || (y1 > maxY && y2 > maxY))
                {
                    continue;
                }

                float dx = x2 - x1;
                float dy = y2 - y1;
                float length = MathF.Sqrt(dx * dx + dy * dy);
                if (length < 4f * scale)
                {
                    continue;
                }

                // 星本体と線が重なりすぎて星の色が濁らないよう、線分が長い場合は両端をわずかに手前で止める
                if (length > trimPx * 3.0f)
                {
                    float ux = dx / length;
                    float uy = dy / length;
                    x1 += ux * trimPx;
                    y1 += uy * trimPx;
                    x2 -= ux * trimPx;
                    y2 -= uy * trimPx;
                }

                // 地平線すれすれの線は薄く馴染ませる
                double avgAlt = (h1.AltitudeDeg + h2.AltitudeDeg) * 0.5;
                double horizonFade = SmoothStep(0.0, 8.0, avgAlt);
                double effectiveAlpha = baseOpacity * (0.35 + 0.65 * horizonFade);

                byte alpha = (byte)Math.Clamp((int)Math.Round(effectiveAlpha * 255.0), 0, 255);
                linePaint.Color = new SKColor(138, 184, 255, alpha);

                canvas.DrawLine(x1, y1, x2, y2, linePaint);
                drawnCount++;
            }
        }

        return drawnCount;
    }

    private static HorizontalCoordinate ClipSegmentToHorizon(
        HorizontalCoordinate aboveHorizon,
        HorizontalCoordinate belowHorizon)
    {
        (double E, double N, double U) a = AstroCalculator.HorizontalToEnu(aboveHorizon.AzimuthDeg, aboveHorizon.AltitudeDeg);
        (double E, double N, double U) b = AstroCalculator.HorizontalToEnu(belowHorizon.AzimuthDeg, belowHorizon.AltitudeDeg);

        double denom = a.U - b.U;
        if (Math.Abs(denom) < 1e-9)
        {
            return new HorizontalCoordinate(aboveHorizon.AzimuthDeg, 0.0);
        }

        double t = Math.Clamp(a.U / denom, 0.0, 1.0);
        double e = a.E + (b.E - a.E) * t;
        double n = a.N + (b.N - a.N) * t;
        double azDeg = AstroCalculator.NormalizeDegrees(AstroCalculator.RadiansToDegrees(Math.Atan2(e, n)));

        return new HorizontalCoordinate(azDeg, 0.0);
    }

    private static int DrawStars(
        SKCanvas canvas,
        StarCatalog catalog,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        float scale)
    {
        float margin = 36f * scale;
        var visibleStars = new List<DrawableStar>(2500);

        foreach (StarRecord star in catalog.Stars)
        {
            HorizontalCoordinate horiz = AstroCalculator.EquatorialToHorizontal(
                star.RightAscensionDeg,
                star.DeclinationDeg,
                options.LatitudeDeg,
                lstDeg);

            if (horiz.AltitudeDeg < 0.0)
            {
                continue;
            }

            ProjectedPoint? projected = camera.Project(horiz);
            if (projected is null)
            {
                continue;
            }

            float px = projected.Value.X;
            float py = projected.Value.Y;

            if (px < -margin || px > camera.Width + margin ||
                py < -margin || py > camera.Height + margin)
            {
                continue;
            }

            visibleStars.Add(new DrawableStar(
                px,
                py,
                horiz.AltitudeDeg,
                star.Magnitude,
                StarColorMapper.FromBvIndex(star.BvColorIndex)));
        }

        // 暗い星から先に描画し、明るい星・ハローの加算が破綻しにくい順序にする
        visibleStars.Sort((a, b) => b.Magnitude.CompareTo(a.Magnitude));

        using var haloPaint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.Plus
        };

        using var corePaint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.Plus
        };

        using var spikePaint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.Plus,
            StrokeCap = SKStrokeCap.Round
        };

        double brightness = Math.Clamp(options.StarBrightness, 0.5, 1.8);

        foreach (DrawableStar star in visibleStars)
        {
            // 地平線に近い星は大気減光により自然に暗くする
            double extinction = 0.20 + 0.80 * SmoothStep(0.0, 6.0, star.AltitudeDeg);

            // 等級から視覚的な強さ（0..1以上）を算出する（暗い星も視認でき、1等星〜マイナス等級は豊かなハローを持つ）
            double normalizedBright = Math.Clamp((6.4 - star.Magnitude) / 7.8, 0.06, 1.28);
            double intensity = Math.Pow(normalizedBright, 1.18) * brightness * extinction;

            float coreRadius = (float)((0.65 + Math.Pow(normalizedBright, 1.55) * 2.05) * scale);
            float haloRadius = (float)((2.2 + Math.Pow(normalizedBright, 1.90) * 14.5) * scale);

            byte haloAlpha = (byte)Math.Clamp((int)Math.Round(155.0 * intensity), 10, 215);
            byte midAlpha = (byte)Math.Clamp((int)Math.Round(50.0 * intensity), 3, 120);

            var centerHaloColor = new SKColor(star.Color.Red, star.Color.Green, star.Color.Blue, haloAlpha);
            var midHaloColor = new SKColor(star.Color.Red, star.Color.Green, star.Color.Blue, midAlpha);
            var edgeHaloColor = new SKColor(star.Color.Red, star.Color.Green, star.Color.Blue, 0);

            using (var shader = SKShader.CreateRadialGradient(
                       new SKPoint(star.X, star.Y),
                       haloRadius,
                       [centerHaloColor, midHaloColor, edgeHaloColor],
                       [0.0f, 0.35f, 1.0f],
                       SKShaderTileMode.Clamp))
            {
                haloPaint.Shader = shader;
                canvas.DrawCircle(star.X, star.Y, haloRadius, haloPaint);
            }

            // 明るい星ほど中心コアを白く輝かせる
            double coreWhiteMix = Math.Clamp(normalizedBright * 0.85, 0.15, 0.92);
            byte coreAlpha = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Min(1.0, intensity * 1.35 + 0.18)), 30, 255);
            SKColor coreColor = LerpColor(star.Color, SKColors.White, coreWhiteMix).WithAlpha(coreAlpha);

            corePaint.Color = coreColor;
            canvas.DrawCircle(star.X, star.Y, coreRadius, corePaint);

            // 特に明るい1等星のみにごく控えめな十字光条（回折スパイク）を添える
            if (star.Magnitude <= 1.35)
            {
                double spikeFactor = Math.Clamp((1.4 - star.Magnitude) / 2.8, 0.15, 1.0) * extinction * brightness;
                float spikeLen = (float)((6.5 + spikeFactor * 14.0) * scale);
                byte spikeAlpha = (byte)Math.Clamp((int)Math.Round(70.0 * spikeFactor), 10, 95);

                spikePaint.StrokeWidth = Math.Max(0.8f, 0.95f * scale);
                using var hShader = SKShader.CreateLinearGradient(
                    new SKPoint(star.X - spikeLen, star.Y),
                    new SKPoint(star.X + spikeLen, star.Y),
                    [coreColor.WithAlpha(0), coreColor.WithAlpha(spikeAlpha), coreColor.WithAlpha(0)],
                    [0.0f, 0.5f, 1.0f],
                    SKShaderTileMode.Clamp);
                spikePaint.Shader = hShader;
                canvas.DrawLine(star.X - spikeLen, star.Y, star.X + spikeLen, star.Y, spikePaint);

                using var vShader = SKShader.CreateLinearGradient(
                    new SKPoint(star.X, star.Y - spikeLen),
                    new SKPoint(star.X, star.Y + spikeLen),
                    [coreColor.WithAlpha(0), coreColor.WithAlpha(spikeAlpha), coreColor.WithAlpha(0)],
                    [0.0f, 0.5f, 1.0f],
                    SKShaderTileMode.Clamp);
                spikePaint.Shader = vShader;
                canvas.DrawLine(star.X, star.Y - spikeLen, star.X, star.Y + spikeLen, spikePaint);
            }
        }

        return visibleStars.Count;
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        if (edge1 <= edge0)
        {
            return x >= edge1 ? 1.0 : 0.0;
        }

        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static SKColor LerpColor(SKColor a, SKColor b, double t)
    {
        double clamped = Math.Clamp(t, 0.0, 1.0);
        byte r = (byte)Math.Round(a.Red + (b.Red - a.Red) * clamped);
        byte g = (byte)Math.Round(a.Green + (b.Green - a.Green) * clamped);
        byte bl = (byte)Math.Round(a.Blue + (b.Blue - a.Blue) * clamped);
        byte al = (byte)Math.Round(a.Alpha + (b.Alpha - a.Alpha) * clamped);
        return new SKColor(r, g, bl, al);
    }
}
