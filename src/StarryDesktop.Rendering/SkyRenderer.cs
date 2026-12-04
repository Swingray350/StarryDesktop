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
/// <param name="DrawnConstellationNamesCount">画面内に描画された星座名ラベルの数。</param>
/// <param name="MoonDrawn">月が画面内に描画されたかどうか。</param>
/// <param name="DrawnPlanetsCount">画面内に描画された惑星の数。</param>
/// <param name="DrawnPlanetNamesCount">画面内に描画された惑星名ラベルの数。</param>
public sealed record SkyRenderResult(
    byte[] PngBytes,
    int VisibleStarsCount,
    int DrawnConstellationSegmentsCount,
    int DrawnConstellationNamesCount = 0,
    bool MoonDrawn = false,
    int DrawnPlanetsCount = 0,
    int DrawnPlanetNamesCount = 0);

/// <summary>
/// 天文カタログと観測条件から、リアルな疑似星空（天の川・恒星・惑星・月・星座線・名称）のPNG画像を生成するレンダラーです。
/// 昼間であっても太陽による昼光は描画せず、常にその時刻の星配置を深い夜空として再現します。
/// </summary>
public sealed class SkyRenderer
{
    private readonly record struct DrawableCelestialPoint(
        float X,
        float Y,
        double AltitudeDeg,
        double Magnitude,
        SKColor Color);

    private readonly record struct DrawablePlanetLabel(
        float X,
        float Y,
        double AltitudeDeg,
        string JapaneseName);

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

        SkyCamera camera = options.FocalLengthPxOverride is { } focalOverride && focalOverride > 0.0
            ? new SkyCamera(
                options.ViewAzimuthDeg,
                options.ViewAltitudeDeg,
                focalOverride,
                width,
                height,
                options.PrincipalXOverride ?? width * 0.5,
                options.PrincipalYOverride ?? height * 0.5)
            : new SkyCamera(
                options.ViewAzimuthDeg,
                options.ViewAltitudeDeg,
                options.FieldOfViewDeg,
                width,
                height);

        // 1080pを基準としたスケール係数。物理サイズ補正値があれば実寸基準の統一スケールを優先する
        float scale;
        if (options.RenderScaleOverride is { } scaleOverride && float.IsFinite(scaleOverride) && scaleOverride > 0f)
        {
            scale = Math.Clamp(scaleOverride, 0.45f, 3.5f);
        }
        else
        {
            int shortEdge = options.ReferenceShortEdgePxOverride is { } refShortEdge && refShortEdge > 0
                ? refShortEdge
                : Math.Min(width, height);
            scale = Math.Clamp(shortEdge / 1080f, 0.45f, 2.5f);
        }

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null)
        {
            throw new InvalidOperationException("Failed to create SkiaSharp drawing surface.");
        }

        SKCanvas canvas = surface.Canvas;
        canvas.Clear(new SKColor(3, 6, 15));

        DrawNightSkyBackground(canvas, camera, width, height);

        if (options.ShowMilkyWay)
        {
            DrawMilkyWay(canvas, options, camera, lstDeg, width, height);
        }

        int drawnSegments = 0;
        if (options.ShowConstellationLines)
        {
            drawnSegments = DrawConstellationLines(canvas, catalog, options, camera, lstDeg, scale);
        }

        int visibleStars = DrawStars(canvas, catalog, options, camera, lstDeg, scale);

        List<DrawablePlanetLabel> drawnPlanets = options.ShowPlanets
            ? DrawPlanets(canvas, options, camera, lstDeg, scale)
            : [];

        SKRect? moonLabelExclusion = options.ShowMoon
            ? DrawMoon(canvas, options, camera, lstDeg, scale)
            : null;

        int drawnConstellationNames = 0;
        int drawnPlanetNames = 0;
        if (options.ShowConstellationNames)
        {
            (drawnConstellationNames, drawnPlanetNames) = DrawLabels(
                canvas,
                catalog,
                drawnPlanets,
                moonLabelExclusion,
                options,
                camera,
                lstDeg,
                scale);
        }

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new SkyRenderResult(
            data.ToArray(),
            visibleStars,
            drawnSegments,
            drawnConstellationNames,
            moonLabelExclusion.HasValue,
            drawnPlanets.Count,
            drawnPlanetNames);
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

    private static void DrawMilkyWay(
        SKCanvas canvas,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        int width,
        int height)
    {
        using Stream textureStream = StarCatalogLoader.OpenMilkyWayTextureStream();
        using SKBitmap? decoded = SKBitmap.Decode(textureStream);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
        {
            return;
        }

        // OS環境によりデコード後のカラータイプ（BGRA/RGBA）が異なるため、RGBA8888へ統一して高速スパン参照を行う
        using var srcRgba = new SKBitmap(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        if (!decoded.CopyTo(srcRgba, SKColorType.Rgba8888))
        {
            return;
        }

        int texW = srcRgba.Width;
        int texH = srcRgba.Height;
        ReadOnlySpan<byte> srcPixels = srcRgba.GetPixelSpan();

        // 4K解像度でも数ミリ秒で投影できるよう、長辺420px程度の低解像度バッファへ投影してから滑らかに拡大する
        const int maxBufferDim = 420;
        int bufW;
        int bufH;
        if (width >= height)
        {
            bufW = Math.Min(width, maxBufferDim);
            bufH = Math.Max(1, (int)Math.Round(bufW * (double)height / width));
        }
        else
        {
            bufH = Math.Min(height, maxBufferDim);
            bufW = Math.Max(1, (int)Math.Round(bufH * (double)width / height));
        }

        using var milkyBitmap = new SKBitmap(bufW, bufH, SKColorType.Rgba8888, SKAlphaType.Premul);
        Span<byte> dstPixels = milkyBitmap.GetPixelSpan();

        double intensity = Math.Clamp(options.MilkyWayIntensity, 0.10, 1.50);

        for (int gy = 0; gy < bufH; gy++)
        {
            float sy = bufH > 1 ? gy * (height - 1f) / (bufH - 1f) : 0f;
            int rowOffset = gy * bufW * 4;

            for (int gx = 0; gx < bufW; gx++)
            {
                int dstIdx = rowOffset + gx * 4;
                float sx = bufW > 1 ? gx * (width - 1f) / (bufW - 1f) : 0f;

                HorizontalCoordinate horiz = camera.UnprojectHorizontal(sx, sy);
                if (horiz.AltitudeDeg <= 0.0)
                {
                    dstPixels[dstIdx] = 0;
                    dstPixels[dstIdx + 1] = 0;
                    dstPixels[dstIdx + 2] = 0;
                    dstPixels[dstIdx + 3] = 0;
                    continue;
                }

                EquatorialCoordinate eq = AstroCalculator.HorizontalToEquatorial(
                    horiz.AzimuthDeg,
                    horiz.AltitudeDeg,
                    options.LatitudeDeg,
                    lstDeg);

                GalacticCoordinate gal = AstroCalculator.EquatorialToGalactic(
                    eq.RightAscensionDeg,
                    eq.DeclinationDeg);

                // NASA Deep Star Maps (Galactic Plate Carree) は中央 l=0°, 左方向へ銀経増加
                double u = ((0.5 - gal.LongitudeDeg / 360.0) % 1.0 + 1.0) % 1.0;
                double v = Math.Clamp((90.0 - gal.LatitudeDeg) / 180.0, 0.0, 1.0);

                (double r, double g, double b) = SampleBilinearRgb(srcPixels, texW, texH, u, v);

                // 暗部ノイズを抑えて銀河帯と暗黒帯のメリハリを出し、地平線付近は大気減光で自然に溶け込ませる
                r = Math.Pow(Math.Max(0.0, r - 0.025) / 0.975, 1.25);
                g = Math.Pow(Math.Max(0.0, g - 0.025) / 0.975, 1.25);
                b = Math.Pow(Math.Max(0.0, b - 0.020) / 0.980, 1.20);

                double horizonFade = SmoothStep(0.0, 12.0, horiz.AltitudeDeg);
                double gain = horizonFade * intensity * 0.68;

                byte outR = (byte)Math.Clamp((int)Math.Round(r * gain * 255.0), 0, 255);
                byte outG = (byte)Math.Clamp((int)Math.Round(g * gain * 255.0), 0, 255);
                byte outB = (byte)Math.Clamp((int)Math.Round(b * gain * 255.0), 0, 255);
                byte outA = Math.Max(outR, Math.Max(outG, outB));

                dstPixels[dstIdx] = outR;
                dstPixels[dstIdx + 1] = outG;
                dstPixels[dstIdx + 2] = outB;
                dstPixels[dstIdx + 3] = outA;
            }
        }

        using var milkyImage = SKImage.FromBitmap(milkyBitmap);
        using var milkyPaint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.Plus
        };

        var destRect = new SKRect(0, 0, width, height);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        canvas.DrawImage(milkyImage, destRect, sampling, milkyPaint);
    }

    private static (double R, double G, double B) SampleBilinearRgb(
        ReadOnlySpan<byte> rgbaPixels,
        int width,
        int height,
        double u,
        double v)
    {
        double fx = u * width - 0.5;
        double fy = v * height - 0.5;

        int x0 = (int)Math.Floor(fx);
        int y0 = (int)Math.Floor(fy);
        double tx = fx - x0;
        double ty = fy - y0;

        int ix0 = ((x0 % width) + width) % width;
        int ix1 = (ix0 + 1) % width;
        int iy0 = Math.Clamp(y0, 0, height - 1);
        int iy1 = Math.Clamp(y0 + 1, 0, height - 1);

        int idx00 = (iy0 * width + ix0) * 4;
        int idx10 = (iy0 * width + ix1) * 4;
        int idx01 = (iy1 * width + ix0) * 4;
        int idx11 = (iy1 * width + ix1) * 4;

        double w00 = (1.0 - tx) * (1.0 - ty);
        double w10 = tx * (1.0 - ty);
        double w01 = (1.0 - tx) * ty;
        double w11 = tx * ty;

        double r = (rgbaPixels[idx00] * w00 + rgbaPixels[idx10] * w10 + rgbaPixels[idx01] * w01 + rgbaPixels[idx11] * w11) / 255.0;
        double g = (rgbaPixels[idx00 + 1] * w00 + rgbaPixels[idx10 + 1] * w10 + rgbaPixels[idx01 + 1] * w01 + rgbaPixels[idx11 + 1] * w11) / 255.0;
        double b = (rgbaPixels[idx00 + 2] * w00 + rgbaPixels[idx10 + 2] * w10 + rgbaPixels[idx01 + 2] * w01 + rgbaPixels[idx11 + 2] * w11) / 255.0;

        return (r, g, b);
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
        // モニター境界のすぐ外側に中心がある明るい星のハローや光条も隣画面へ途切れず繋がるよう広めに残す
        float margin = 48f * scale;
        var visibleStars = new List<DrawableCelestialPoint>(2500);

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

            visibleStars.Add(new DrawableCelestialPoint(
                px,
                py,
                horiz.AltitudeDeg,
                star.Magnitude,
                StarColorMapper.FromBvIndex(star.BvColorIndex)));
        }

        // 暗い星から先に描画し、明るい星・ハローの加算が破綻しにくい順序にする
        visibleStars.Sort((a, b) => b.Magnitude.CompareTo(a.Magnitude));

        DrawPointSources(canvas, visibleStars, options.StarBrightness, scale);
        return visibleStars.Count;
    }

    private static List<DrawablePlanetLabel> DrawPlanets(
        SKCanvas canvas,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        float scale)
    {
        IReadOnlyList<PlanetPosition> planets = SolarSystemCalculator.CalculatePlanets(options.ObservationTimeUtc);
        float margin = 48f * scale;

        var drawablePoints = new List<DrawableCelestialPoint>(planets.Count);
        var labels = new List<DrawablePlanetLabel>(planets.Count);

        foreach (PlanetPosition planet in planets)
        {
            HorizontalCoordinate horiz = AstroCalculator.EquatorialToHorizontal(
                planet.RightAscensionDeg,
                planet.DeclinationDeg,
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

            SKColor color = GetPlanetColor(planet.Id);
            drawablePoints.Add(new DrawableCelestialPoint(
                px,
                py,
                horiz.AltitudeDeg,
                planet.Magnitude,
                color));

            labels.Add(new DrawablePlanetLabel(px, py, horiz.AltitudeDeg, planet.JapaneseName));
        }

        if (drawablePoints.Count > 0)
        {
            DrawPointSources(canvas, drawablePoints, options.StarBrightness, scale);
        }

        return labels;
    }

    private static SKColor GetPlanetColor(string planetId) => planetId switch
    {
        "Mercury" => new SKColor(220, 214, 204),
        "Venus" => new SKColor(255, 248, 232),
        "Mars" => new SKColor(255, 154, 104),
        "Jupiter" => new SKColor(255, 238, 208),
        "Saturn" => new SKColor(244, 221, 168),
        _ => new SKColor(245, 245, 245)
    };

    private static void DrawPointSources(
        SKCanvas canvas,
        IReadOnlyList<DrawableCelestialPoint> points,
        double starBrightness,
        float scale)
    {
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

        double brightness = Math.Clamp(starBrightness, 0.5, 1.8);

        foreach (DrawableCelestialPoint point in points)
        {
            // 地平線に近い天体は大気減光により自然に暗くする
            double extinction = 0.20 + 0.80 * SmoothStep(0.0, 6.0, point.AltitudeDeg);

            // 等級から視覚的な強さを算出する（暗い6等星からマイナス等級の金星・木星・シリウスまで表現）
            double normalizedBright = Math.Clamp((6.4 - point.Magnitude) / 7.8, 0.06, 1.48);
            double intensity = Math.Pow(normalizedBright, 1.18) * brightness * extinction;

            float coreRadius = (float)((0.65 + Math.Pow(normalizedBright, 1.55) * 2.05) * scale);
            float haloRadius = (float)((2.2 + Math.Pow(normalizedBright, 1.90) * 14.5) * scale);

            byte haloAlpha = (byte)Math.Clamp((int)Math.Round(155.0 * intensity), 10, 225);
            byte midAlpha = (byte)Math.Clamp((int)Math.Round(50.0 * intensity), 3, 130);

            var centerHaloColor = new SKColor(point.Color.Red, point.Color.Green, point.Color.Blue, haloAlpha);
            var midHaloColor = new SKColor(point.Color.Red, point.Color.Green, point.Color.Blue, midAlpha);
            var edgeHaloColor = new SKColor(point.Color.Red, point.Color.Green, point.Color.Blue, 0);

            using (var shader = SKShader.CreateRadialGradient(
                       new SKPoint(point.X, point.Y),
                       haloRadius,
                       [centerHaloColor, midHaloColor, edgeHaloColor],
                       [0.0f, 0.35f, 1.0f],
                       SKShaderTileMode.Clamp))
            {
                haloPaint.Shader = shader;
                canvas.DrawCircle(point.X, point.Y, haloRadius, haloPaint);
            }

            // 明るい天体ほど中心コアを白く輝かせる
            double coreWhiteMix = Math.Clamp(normalizedBright * 0.85, 0.15, 0.92);
            byte coreAlpha = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Min(1.0, intensity * 1.35 + 0.18)), 30, 255);
            SKColor coreColor = LerpColor(point.Color, SKColors.White, coreWhiteMix).WithAlpha(coreAlpha);

            corePaint.Color = coreColor;
            canvas.DrawCircle(point.X, point.Y, coreRadius, corePaint);

            // 特に明るい1等星および明るい惑星にごく控えめな十字光条（回折スパイク）を添える
            if (point.Magnitude <= 1.35)
            {
                double spikeFactor = Math.Clamp((1.4 - point.Magnitude) / 2.8, 0.15, 1.15) * extinction * brightness;
                float spikeLen = (float)((6.5 + spikeFactor * 14.0) * scale);
                byte spikeAlpha = (byte)Math.Clamp((int)Math.Round(70.0 * spikeFactor), 10, 105);

                spikePaint.StrokeWidth = Math.Max(0.8f, 0.95f * scale);
                using var hShader = SKShader.CreateLinearGradient(
                    new SKPoint(point.X - spikeLen, point.Y),
                    new SKPoint(point.X + spikeLen, point.Y),
                    [coreColor.WithAlpha(0), coreColor.WithAlpha(spikeAlpha), coreColor.WithAlpha(0)],
                    [0.0f, 0.5f, 1.0f],
                    SKShaderTileMode.Clamp);
                spikePaint.Shader = hShader;
                canvas.DrawLine(point.X - spikeLen, point.Y, point.X + spikeLen, point.Y, spikePaint);

                using var vShader = SKShader.CreateLinearGradient(
                    new SKPoint(point.X, point.Y - spikeLen),
                    new SKPoint(point.X, point.Y + spikeLen),
                    [coreColor.WithAlpha(0), coreColor.WithAlpha(spikeAlpha), coreColor.WithAlpha(0)],
                    [0.0f, 0.5f, 1.0f],
                    SKShaderTileMode.Clamp);
                spikePaint.Shader = vShader;
                canvas.DrawLine(point.X, point.Y - spikeLen, point.X, point.Y + spikeLen, spikePaint);
            }
        }
    }

    private static SKRect? DrawMoon(
        SKCanvas canvas,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        float scale)
    {
        MoonState moon = SolarSystemCalculator.CalculateMoon(options.ObservationTimeUtc);

        HorizontalCoordinate geocentricMoon = AstroCalculator.EquatorialToHorizontal(
            moon.RightAscensionDeg,
            moon.DeclinationDeg,
            options.LatitudeDeg,
            lstDeg);

        HorizontalCoordinate topocentricMoon = SolarSystemCalculator.ApplyLunarParallax(
            geocentricMoon,
            moon.DistanceKm);

        if (topocentricMoon.AltitudeDeg < -0.5)
        {
            return null;
        }

        ProjectedPoint? projected = camera.Project(topocentricMoon);
        if (projected is null)
        {
            return null;
        }

        float px = projected.Value.X;
        float py = projected.Value.Y;
        float moonRadiusPx = 13.5f * scale;
        // 満月時の最大ハロー半径（5.6 * moonRadiusPx）までモニター境界を越えて描画されるようにする
        float margin = moonRadiusPx * 6.0f + 16f * scale;

        if (px < -margin || px > camera.Width + margin ||
            py < -margin || py > camera.Height + margin)
        {
            return null;
        }

        double horizonFade = SmoothStep(-0.5, 4.0, topocentricMoon.AltitudeDeg);
        double brightness = Math.Clamp(options.StarBrightness, 0.5, 1.8);

        // 地平線付近では大気散乱により月色をわずかに温かみのある淡琥珀色へ寄せる
        double warmth = 1.0 - SmoothStep(0.0, 12.0, topocentricMoon.AltitudeDeg);
        SKColor litTint = LerpColor(new SKColor(246, 242, 232), new SKColor(248, 212, 165), warmth);

        // 1. 背後の柔らかな月光ハロー（4ストップで境目のない自然な指数減衰を作る）
        if (moon.IlluminationFraction > 0.02)
        {
            float glowRadius = moonRadiusPx * (float)(2.8 + 2.8 * moon.IlluminationFraction);
            double glowFactor = moon.IlluminationFraction * horizonFade * Math.Min(1.25, brightness);
            byte innerAlpha = (byte)Math.Clamp((int)Math.Round(72.0 * glowFactor), 0, 130);
            byte mid1Alpha = (byte)Math.Clamp((int)Math.Round(30.0 * glowFactor), 0, 70);
            byte mid2Alpha = (byte)Math.Clamp((int)Math.Round(9.0 * glowFactor), 0, 28);

            using var glowPaint = new SKPaint
            {
                IsAntialias = true,
                BlendMode = SKBlendMode.Plus
            };
            using var glowShader = SKShader.CreateRadialGradient(
                new SKPoint(px, py),
                glowRadius,
                [litTint.WithAlpha(innerAlpha), litTint.WithAlpha(mid1Alpha), litTint.WithAlpha(mid2Alpha), litTint.WithAlpha(0)],
                [0.10f, 0.34f, 0.65f, 1.0f],
                SKShaderTileMode.Clamp);
            glowPaint.Shader = glowShader;
            canvas.DrawCircle(px, py, glowRadius, glowPaint);
        }

        // 2. 64x64 オフスクリーン円盤に 3D 球面法線・月面の海・地球照・ターミネーターを計算する
        const int texSize = 64;
        const float texRadiusPx = 29.5f;
        const float aaNorm = 1.4f / texRadiusPx;

        double psiRad = AstroCalculator.DegreesToRadians(moon.PhaseAngleDeg);
        double lx = Math.Sin(psiRad);
        double lz = -Math.Cos(psiRad);

        using var moonBitmap = new SKBitmap(texSize, texSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        Span<byte> pixels = moonBitmap.GetPixelSpan();

        for (int y = 0; y < texSize; y++)
        {
            double v = (y + 0.5 - texSize * 0.5) / texRadiusPx;
            int rowOffset = y * texSize * 4;

            for (int x = 0; x < texSize; x++)
            {
                int idx = rowOffset + x * 4;
                double u = (x + 0.5 - texSize * 0.5) / texRadiusPx;
                double r = Math.Sqrt(u * u + v * v);

                if (r >= 1.0 + aaNorm)
                {
                    pixels[idx] = 0;
                    pixels[idx + 1] = 0;
                    pixels[idx + 2] = 0;
                    pixels[idx + 3] = 0;
                    continue;
                }

                double edgeAlpha = 1.0 - SmoothStep(1.0 - aaNorm, 1.0 + aaNorm, r);
                double alpha = edgeAlpha * horizonFade;

                double nz = Math.Sqrt(Math.Max(0.0, 1.0 - Math.Min(1.0, r * r)));
                double ndotl = u * lx + nz * lz;

                double albedo = ComputeLunarMareAlbedo(u, v);

                // 太陽に照らされた側の輝度（月面の回帰反射を模して0.55乗で縁まで自然に明るくする）
                double terminatorSoft = SmoothStep(-0.02, 0.05, ndotl);
                double sunlit = terminatorSoft * Math.Pow(Math.Max(0.0, ndotl), 0.55);

                // 影側が夜空より黒く沈んで穴のように見えないよう、夜空に溶け込む淡い青灰色の地球照を最低輝度として与える
                double earthR = (14.0 + 16.0 * albedo) * (1.0 - sunlit * 0.6);
                double earthG = (24.0 + 20.0 * albedo) * (1.0 - sunlit * 0.6);
                double earthB = (46.0 + 26.0 * albedo) * (1.0 - sunlit * 0.6);

                double cr = Math.Min(255.0, litTint.Red * sunlit * albedo + earthR);
                double cg = Math.Min(255.0, litTint.Green * sunlit * albedo + earthG);
                double cb = Math.Min(255.0, litTint.Blue * sunlit * albedo + earthB);

                // Premultiplied Alpha 形式で格納する
                byte outA = (byte)Math.Clamp((int)Math.Round(alpha * 255.0), 0, 255);
                byte outR = (byte)Math.Clamp((int)Math.Round(cr * alpha), 0, 255);
                byte outG = (byte)Math.Clamp((int)Math.Round(cg * alpha), 0, 255);
                byte outB = (byte)Math.Clamp((int)Math.Round(cb * alpha), 0, 255);

                pixels[idx] = outR;
                pixels[idx + 1] = outG;
                pixels[idx + 2] = outB;
                pixels[idx + 3] = outA;
            }
        }

        // 3. 太陽の方向角に合わせて月円盤を回転してキャンバスへ描画する
        HorizontalCoordinate sunHoriz = AstroCalculator.EquatorialToHorizontal(
            moon.SunRightAscensionDeg,
            moon.SunDeclinationDeg,
            options.LatitudeDeg,
            lstDeg);
        double sunAngleRad = camera.ProjectTangentDirectionAngleRad(topocentricMoon, sunHoriz);

        float drawHalfSize = moonRadiusPx * (texSize * 0.5f / texRadiusPx);
        var destRect = new SKRect(-drawHalfSize, -drawHalfSize, drawHalfSize, drawHalfSize);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);

        using var moonImage = SKImage.FromBitmap(moonBitmap);
        using var moonPaint = new SKPaint
        {
            IsAntialias = true
        };

        canvas.Save();
        canvas.Translate(px, py);
        canvas.RotateRadians((float)sunAngleRad);
        canvas.DrawImage(moonImage, destRect, sampling, moonPaint);
        canvas.Restore();

        float pad = moonRadiusPx + 6f * scale;
        return new SKRect(px - pad, py - pad, px + pad, py + pad);
    }

    private static double ComputeLunarMareAlbedo(double u, double v)
    {
        // 本物の月の「海」に近い落ち着いた濃淡パターンを決定論的な低周波合成で生成する
        double w1 = Math.Sin(u * 3.1 + v * 1.4 + 0.6) * Math.Cos(v * 2.7 - u * 1.1);
        double w2 = Math.Sin(u * 5.8 - v * 4.3 + 1.9) * Math.Cos(u * 3.9 + v * 5.1);
        double combined = 0.65 * w1 + 0.35 * w2;
        return Math.Clamp(0.86 + 0.14 * combined, 0.70, 1.0);
    }

    private static (int ConstellationNames, int PlanetNames) DrawLabels(
        SKCanvas canvas,
        StarCatalog catalog,
        IReadOnlyList<DrawablePlanetLabel> drawnPlanets,
        SKRect? moonExclusionRect,
        SkyRenderOptions options,
        SkyCamera camera,
        double lstDeg,
        float scale)
    {
        using SKTypeface typeface = ResolveLabelTypeface();
        using var constellationFont = new SKFont(typeface, 13.5f * scale);
        using var planetFont = new SKFont(typeface, 12.5f * scale);
        using var shadowPaint = new SKPaint { IsAntialias = true };
        using var textPaint = new SKPaint { IsAntialias = true };

        float marginX = 56f * scale;
        float marginY = 24f * scale;
        float shadowOffset = 1.0f * scale;
        float padX = 6f * scale;
        float padY = 4f * scale;

        var placedRects = new List<SKRect>(40);
        if (moonExclusionRect is { } moonRect)
        {
            placedRects.Add(moonRect);
        }

        int planetNamesCount = 0;

        // 惑星名を先に配置して矩形登録し、近接する星座名と重ならないようにする
        foreach (DrawablePlanetLabel planet in drawnPlanets)
        {
            float labelX = planet.X;
            float labelY = planet.Y + 17f * scale;

            if (labelX < marginX || labelX > camera.Width - marginX ||
                labelY < marginY || labelY > camera.Height - marginY)
            {
                continue;
            }

            planetFont.MeasureText(planet.JapaneseName, out SKRect bounds);
            var candidateRect = new SKRect(
                labelX - bounds.Width * 0.5f - padX,
                labelY + bounds.Top - padY,
                labelX + bounds.Width * 0.5f + padX,
                labelY + bounds.Bottom + padY);

            if (IntersectsAny(placedRects, candidateRect))
            {
                continue;
            }

            double horizonFade = SmoothStep(0.0, 8.0, planet.AltitudeDeg);
            byte textAlpha = (byte)Math.Clamp((int)Math.Round(185.0 * (0.45 + 0.55 * horizonFade)), 25, 220);
            byte shadowAlpha = (byte)Math.Clamp((int)Math.Round(185.0 * (0.45 + 0.55 * horizonFade)), 25, 220);

            shadowPaint.Color = new SKColor(2, 6, 18, shadowAlpha);
            textPaint.Color = new SKColor(255, 232, 186, textAlpha);

            canvas.DrawText(planet.JapaneseName, labelX + shadowOffset, labelY + shadowOffset, SKTextAlign.Center, planetFont, shadowPaint);
            canvas.DrawText(planet.JapaneseName, labelX, labelY, SKTextAlign.Center, planetFont, textPaint);

            placedRects.Add(candidateRect);
            planetNamesCount++;
        }

        var drawnIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int constellationNamesCount = 0;

        foreach (ConstellationLineSet constellation in catalog.Constellations)
        {
            if (options.FamousConstellationsOnly && !constellation.IsFamous)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(constellation.JapaneseName))
            {
                continue;
            }

            // へび座（Ser）など複数パーツに分かれている星座の名前が二重に表示されるのを防ぐ
            if (drawnIds.Contains(constellation.Id))
            {
                continue;
            }

            HorizontalCoordinate horiz = AstroCalculator.EquatorialToHorizontal(
                constellation.LabelRaDeg,
                constellation.LabelDecDeg,
                options.LatitudeDeg,
                lstDeg);

            if (horiz.AltitudeDeg < 2.0)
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

            if (px < marginX || px > camera.Width - marginX ||
                py < marginY || py > camera.Height - marginY)
            {
                continue;
            }

            constellationFont.MeasureText(constellation.JapaneseName, out SKRect bounds);
            var candidateRect = new SKRect(
                px - bounds.Width * 0.5f - padX,
                py + bounds.Top - padY,
                px + bounds.Width * 0.5f + padX,
                py + bounds.Bottom + padY);

            if (IntersectsAny(placedRects, candidateRect))
            {
                continue;
            }

            double horizonFade = SmoothStep(2.0, 10.0, horiz.AltitudeDeg);
            byte textAlpha = (byte)Math.Clamp((int)Math.Round(160.0 * (0.40 + 0.60 * horizonFade)), 20, 200);
            byte shadowAlpha = (byte)Math.Clamp((int)Math.Round(175.0 * (0.40 + 0.60 * horizonFade)), 20, 210);

            shadowPaint.Color = new SKColor(2, 6, 18, shadowAlpha);
            textPaint.Color = new SKColor(200, 223, 255, textAlpha);

            canvas.DrawText(constellation.JapaneseName, px + shadowOffset, py + shadowOffset, SKTextAlign.Center, constellationFont, shadowPaint);
            canvas.DrawText(constellation.JapaneseName, px, py, SKTextAlign.Center, constellationFont, textPaint);

            placedRects.Add(candidateRect);
            drawnIds.Add(constellation.Id);
            constellationNamesCount++;
        }

        return (constellationNamesCount, planetNamesCount);
    }

    private static bool IntersectsAny(List<SKRect> placedRects, SKRect candidate)
    {
        foreach (SKRect existing in placedRects)
        {
            if (existing.IntersectsWith(candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static SKTypeface ResolveLabelTypeface()
    {
        // 日本語環境で見やすいゴシック体フォントを優先的に解決する
        string[] candidates = ["Yu Gothic UI", "Meiryo", "MS Gothic"];
        foreach (string family in candidates)
        {
            SKTypeface? tf = SKTypeface.FromFamilyName(family);
            if (tf is not null)
            {
                return tf;
            }
        }

        return SKTypeface.Default;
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
