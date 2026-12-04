#nullable enable

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Models;

namespace StarryDesktop.Core.Data;

/// <summary>
/// 読み込み済みの恒星データおよび星座線データをまとめた不変カタログです。
/// </summary>
/// <param name="Stars">恒星レコードの一覧。</param>
/// <param name="Constellations">星座線セットの一覧。</param>
public sealed record StarCatalog(
    IReadOnlyList<StarRecord> Stars,
    IReadOnlyList<ConstellationLineSet> Constellations);

/// <summary>
/// アセンブリに埋め込まれた天文データ（d3-celestial由来のGeoJSON）を読み込むローダーです。
/// </summary>
public static class StarCatalogLoader
{
    private const string StarsResourceSuffix = "stars.6.json";
    private const string ConstellationsResourceSuffix = "constellations.lines.json";
    private const string MilkyWayResourceSuffix = "milkyway_gal.jpg";

    /// <summary>
    /// 埋め込みリソースから既定の恒星・星座カタログを読み込みます。
    /// </summary>
    public static StarCatalog LoadDefault()
    {
        Assembly assembly = typeof(StarCatalogLoader).Assembly;
        IReadOnlyList<StarRecord> stars = LoadStars(assembly);
        IReadOnlyList<ConstellationLineSet> constellations = LoadConstellations(assembly);
        return new StarCatalog(stars, constellations);
    }

    /// <summary>
    /// 埋め込みリソースから銀河座標系（Plate Carrée投影）の天の川拡散光テクスチャストリームを開きます。
    /// 待機時メモリを抑えるため、レンダリング時にのみデコードして呼び出し側で破棄する設計です。
    /// </summary>
    public static Stream OpenMilkyWayTextureStream()
    {
        Assembly assembly = typeof(StarCatalogLoader).Assembly;
        return OpenEmbeddedResource(assembly, MilkyWayResourceSuffix);
    }

    private static IReadOnlyList<StarRecord> LoadStars(Assembly assembly)
    {
        using Stream stream = OpenEmbeddedResource(assembly, StarsResourceSuffix);
        using JsonDocument doc = JsonDocument.Parse(stream);

        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) ||
            features.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Invalid stars GeoJSON format: missing features array.");
        }

        var result = new List<StarRecord>(features.GetArrayLength());

        foreach (JsonElement feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("geometry", out JsonElement geometry) ||
                !geometry.TryGetProperty("coordinates", out JsonElement coords) ||
                coords.ValueKind != JsonValueKind.Array ||
                coords.GetArrayLength() < 2)
            {
                continue;
            }

            if (!feature.TryGetProperty("properties", out JsonElement props) ||
                !props.TryGetProperty("mag", out JsonElement magEl) ||
                !TryReadDouble(magEl, out double mag))
            {
                continue;
            }

            int id = 0;
            if (feature.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.Number)
            {
                idEl.TryGetInt32(out id);
            }

            double rawLon = coords[0].GetDouble();
            double dec = coords[1].GetDouble();
            double ra = AstroCalculator.NormalizeDegrees(rawLon);

            double? bv = null;
            if (props.TryGetProperty("bv", out JsonElement bvEl) && TryReadDouble(bvEl, out double parsedBv))
            {
                bv = parsedBv;
            }

            result.Add(new StarRecord(id, ra, dec, mag, bv));
        }

        return result;
    }

    private static IReadOnlyList<ConstellationLineSet> LoadConstellations(Assembly assembly)
    {
        using Stream stream = OpenEmbeddedResource(assembly, ConstellationsResourceSuffix);
        using JsonDocument doc = JsonDocument.Parse(stream);

        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) ||
            features.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Invalid constellations GeoJSON format: missing features array.");
        }

        var result = new List<ConstellationLineSet>(features.GetArrayLength());

        foreach (JsonElement feature in features.EnumerateArray())
        {
            string id = string.Empty;
            if (feature.TryGetProperty("id", out JsonElement idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                id = idEl.GetString() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (!feature.TryGetProperty("geometry", out JsonElement geometry) ||
                !geometry.TryGetProperty("type", out JsonElement typeEl) ||
                !geometry.TryGetProperty("coordinates", out JsonElement coords))
            {
                continue;
            }

            string? geomType = typeEl.GetString();
            var segments = new List<ConstellationSegment>();

            if (string.Equals(geomType, "MultiLineString", StringComparison.OrdinalIgnoreCase) &&
                coords.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement line in coords.EnumerateArray())
                {
                    AppendPolylineSegments(line, segments);
                }
            }
            else if (string.Equals(geomType, "LineString", StringComparison.OrdinalIgnoreCase) &&
                     coords.ValueKind == JsonValueKind.Array)
            {
                AppendPolylineSegments(coords, segments);
            }

            if (segments.Count > 0)
            {
                bool isFamous = FamousConstellations.Ids.Contains(id);
                string japaneseName = ConstellationNames.GetJapaneseName(id);
                (double labelRaDeg, double labelDecDeg) = ComputeCentroidEquatorial(segments);
                result.Add(new ConstellationLineSet(id, japaneseName, isFamous, labelRaDeg, labelDecDeg, segments));
            }
        }

        return result;
    }

    private static (double RaDeg, double DecDeg) ComputeCentroidEquatorial(IReadOnlyList<ConstellationSegment> segments)
    {
        // 赤経0度/360度の境界を跨ぐ星座でも正しく中心が求まるよう、3次元単位ベクトル上で平均化する
        double sumX = 0.0;
        double sumY = 0.0;
        double sumZ = 0.0;

        foreach (ConstellationSegment seg in segments)
        {
            AccumulateUnitVector(seg.Ra1Deg, seg.Dec1Deg, ref sumX, ref sumY, ref sumZ);
            AccumulateUnitVector(seg.Ra2Deg, seg.Dec2Deg, ref sumX, ref sumY, ref sumZ);
        }

        double len = Math.Sqrt(sumX * sumX + sumY * sumY + sumZ * sumZ);
        if (len <= 1e-9)
        {
            return (segments[0].Ra1Deg, segments[0].Dec1Deg);
        }

        double nx = sumX / len;
        double ny = sumY / len;
        double nz = sumZ / len;

        double decDeg = AstroCalculator.RadiansToDegrees(Math.Asin(Math.Clamp(nz, -1.0, 1.0)));
        double raDeg = AstroCalculator.NormalizeDegrees(AstroCalculator.RadiansToDegrees(Math.Atan2(ny, nx)));
        return (raDeg, decDeg);
    }

    private static void AccumulateUnitVector(
        double raDeg,
        double decDeg,
        ref double sumX,
        ref double sumY,
        ref double sumZ)
    {
        double raRad = AstroCalculator.DegreesToRadians(raDeg);
        double decRad = AstroCalculator.DegreesToRadians(decDeg);
        double cosDec = Math.Cos(decRad);

        sumX += cosDec * Math.Cos(raRad);
        sumY += cosDec * Math.Sin(raRad);
        sumZ += Math.Sin(decRad);
    }

    private static void AppendPolylineSegments(JsonElement polyline, List<ConstellationSegment> target)
    {
        if (polyline.ValueKind != JsonValueKind.Array || polyline.GetArrayLength() < 2)
        {
            return;
        }

        (double Ra, double Dec)? previous = null;

        foreach (JsonElement point in polyline.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() < 2)
            {
                previous = null;
                continue;
            }

            double ra = AstroCalculator.NormalizeDegrees(point[0].GetDouble());
            double dec = point[1].GetDouble();

            if (previous is { } prev)
            {
                target.Add(new ConstellationSegment(prev.Ra, prev.Dec, ra, dec));
            }

            previous = (ra, dec);
        }
    }

    private static bool TryReadDouble(JsonElement element, out double value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetDouble(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            string? text = element.GetString();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        value = 0.0;
        return false;
    }

    private static Stream OpenEmbeddedResource(Assembly assembly, string suffix)
    {
        string? resourceName = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new FileNotFoundException($"Embedded resource ending with '{suffix}' was not found.");
        }

        return assembly.GetManifestResourceStream(resourceName)
               ?? throw new InvalidOperationException($"Failed to open embedded resource '{resourceName}'.");
    }
}
