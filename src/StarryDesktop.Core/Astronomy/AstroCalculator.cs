#nullable enable

namespace StarryDesktop.Core.Astronomy;

/// <summary>
/// 天球上の赤道座標（赤経と赤緯）を表します。
/// </summary>
/// <param name="RightAscensionDeg">赤経（度、0以上360未満）。</param>
/// <param name="DeclinationDeg">赤緯（度、-90から+90）。</param>
public readonly record struct EquatorialCoordinate(double RightAscensionDeg, double DeclinationDeg);

/// <summary>
/// 天の川銀河基準の銀河座標（銀経と銀緯）を表します。
/// </summary>
/// <param name="LongitudeDeg">銀経 l（度、0以上360未満）。</param>
/// <param name="LatitudeDeg">銀緯 b（度、-90から+90）。</param>
public readonly record struct GalacticCoordinate(double LongitudeDeg, double LatitudeDeg);

/// <summary>
/// 観測地における天体の地平座標（方位角と高度）を表します。
/// </summary>
/// <param name="AzimuthDeg">方位角（度、北=0, 東=90, 南=180, 西=270）。</param>
/// <param name="AltitudeDeg">地平高度（度、地平線=0, 天頂=+90, 地平線下は負）。</param>
public readonly record struct HorizontalCoordinate(double AzimuthDeg, double AltitudeDeg);

/// <summary>
/// 透視投影によってスクリーン座標へ変換された点を表します。
/// </summary>
/// <param name="X">画像左端を0とするX座標（ピクセル）。</param>
/// <param name="Y">画像上端を0とするY座標（ピクセル）。</param>
/// <param name="AltitudeDeg">元の地平高度（度）。減光や地平線クリップ判定に使用します。</param>
public readonly record struct ProjectedPoint(float X, float Y, double AltitudeDeg);

/// <summary>
/// 天文座標変換（赤道座標→地平座標）および恒星時計算を提供します。
/// 太陽や昼光の影響を無視し、指定日時の星配置のみを純粋に算出します。
/// </summary>
public static class AstroCalculator
{
    private static readonly DateTimeOffset J2000Utc = new(2000, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 角度を 0 以上 360 未満の範囲に正規化します。
    /// </summary>
    public static double NormalizeDegrees(double degrees)
    {
        double normalized = degrees % 360.0;
        return normalized < 0.0 ? normalized + 360.0 : normalized;
    }

    /// <summary>
    /// 度をラジアンへ変換します。
    /// </summary>
    public static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    /// <summary>
    /// ラジアンを度へ変換します。
    /// </summary>
    public static double RadiansToDegrees(double radians) => radians * (180.0 / Math.PI);

    /// <summary>
    /// 指定されたUTC日時におけるグリニッジ平均恒星時（GMST）を度単位で算出します（IAU 1982/J2000近似式）。
    /// </summary>
    public static double CalculateGreenwichMeanSiderealTimeDeg(DateTimeOffset utcTime)
    {
        double daysSinceJ2000 = (utcTime.ToUniversalTime() - J2000Utc).TotalDays;
        double julianCenturies = daysSinceJ2000 / 36525.0;

        double gmst = 280.46061837
                      + 360.98564736629 * daysSinceJ2000
                      + 0.000387933 * julianCenturies * julianCenturies
                      - (julianCenturies * julianCenturies * julianCenturies) / 38710000.0;

        return NormalizeDegrees(gmst);
    }

    /// <summary>
    /// 指定されたUTC日時と観測地経度から地方恒星時（LST）を度単位で算出します。
    /// </summary>
    /// <param name="utcTime">観測日時（UTCまたはオフセット付き日時）。</param>
    /// <param name="longitudeDeg">観測地の経度（度、東経が正）。</param>
    public static double CalculateLocalSiderealTimeDeg(DateTimeOffset utcTime, double longitudeDeg)
    {
        double gmst = CalculateGreenwichMeanSiderealTimeDeg(utcTime);
        return NormalizeDegrees(gmst + longitudeDeg);
    }

    /// <summary>
    /// 赤道座標（赤経・赤緯）を観測地の地平座標（方位角・高度）へ変換します。
    /// </summary>
    /// <param name="raDeg">赤経（度）。</param>
    /// <param name="decDeg">赤緯（度）。</param>
    /// <param name="latitudeDeg">観測地の緯度（度、北緯が正）。</param>
    /// <param name="localSiderealTimeDeg">地方恒星時（度）。</param>
    public static HorizontalCoordinate EquatorialToHorizontal(
        double raDeg,
        double decDeg,
        double latitudeDeg,
        double localSiderealTimeDeg)
    {
        double hourAngleRad = DegreesToRadians(NormalizeDegrees(localSiderealTimeDeg - raDeg));
        double decRad = DegreesToRadians(decDeg);
        double latRad = DegreesToRadians(latitudeDeg);

        double sinDec = Math.Sin(decRad);
        double cosDec = Math.Cos(decRad);
        double sinLat = Math.Sin(latRad);
        double cosLat = Math.Cos(latRad);
        double cosHa = Math.Cos(hourAngleRad);
        double sinHa = Math.Sin(hourAngleRad);

        double sinAlt = sinDec * sinLat + cosDec * cosLat * cosHa;
        double altDeg = RadiansToDegrees(Math.Asin(Math.Clamp(sinAlt, -1.0, 1.0)));

        // 北=0度、東=90度、南=180度、西=270度の時計回り方位角を求める
        double y = -sinHa * cosDec;
        double x = sinDec * cosLat - cosDec * sinLat * cosHa;
        double azDeg = NormalizeDegrees(RadiansToDegrees(Math.Atan2(y, x)));

        return new HorizontalCoordinate(azDeg, altDeg);
    }

    /// <summary>
    /// 地平座標（方位角・高度）を観測地の地方恒星時における赤道座標（赤経・赤緯）へ逆変換します。
    /// </summary>
    public static EquatorialCoordinate HorizontalToEquatorial(
        double azimuthDeg,
        double altitudeDeg,
        double latitudeDeg,
        double localSiderealTimeDeg)
    {
        double azRad = DegreesToRadians(azimuthDeg);
        double altRad = DegreesToRadians(altitudeDeg);
        double latRad = DegreesToRadians(latitudeDeg);

        double sinAlt = Math.Sin(altRad);
        double cosAlt = Math.Cos(altRad);
        double sinLat = Math.Sin(latRad);
        double cosLat = Math.Cos(latRad);
        double sinAz = Math.Sin(azRad);
        double cosAz = Math.Cos(azRad);

        double sinDec = sinAlt * sinLat + cosAlt * cosLat * cosAz;
        double decDeg = RadiansToDegrees(Math.Asin(Math.Clamp(sinDec, -1.0, 1.0)));

        double y = -sinAz * cosAlt;
        double x = sinAlt * cosLat - cosAlt * sinLat * cosAz;
        double haDeg = RadiansToDegrees(Math.Atan2(y, x));
        double raDeg = NormalizeDegrees(localSiderealTimeDeg - haDeg);

        return new EquatorialCoordinate(raDeg, decDeg);
    }

    /// <summary>
    /// J2000赤道座標（赤経・赤緯）をIAU標準の銀河座標（銀経・銀緯）へ変換します。
    /// </summary>
    public static GalacticCoordinate EquatorialToGalactic(double raDeg, double decDeg)
    {
        // IAU 1958 / J2000.0 銀河北極（α_G=192.85948°, δ_G=27.12825°）および昇交点銀経定数
        const double raNorthGalacticPoleDeg = 192.85948;
        const double decNorthGalacticPoleDeg = 27.12825;
        const double lNcpDeg = 122.93192;

        double dRaRad = DegreesToRadians(raDeg - raNorthGalacticPoleDeg);
        double decRad = DegreesToRadians(decDeg);
        double decGRad = DegreesToRadians(decNorthGalacticPoleDeg);

        double sinDec = Math.Sin(decRad);
        double cosDec = Math.Cos(decRad);
        double sinDecG = Math.Sin(decGRad);
        double cosDecG = Math.Cos(decGRad);

        double sinB = sinDec * sinDecG + cosDec * cosDecG * Math.Cos(dRaRad);
        double bDeg = RadiansToDegrees(Math.Asin(Math.Clamp(sinB, -1.0, 1.0)));

        double y = cosDec * Math.Sin(dRaRad);
        double x = sinDec * cosDecG - cosDec * sinDecG * Math.Cos(dRaRad);
        double lDeg = NormalizeDegrees(lNcpDeg - RadiansToDegrees(Math.Atan2(y, x)));

        return new GalacticCoordinate(lDeg, bDeg);
    }

    /// <summary>
    /// 地平座標からENU（East=+X, North=+Y, Up=+Z）単位ベクトルへ変換します。
    /// </summary>
    public static (double East, double North, double Up) HorizontalToEnu(double azimuthDeg, double altitudeDeg)
    {
        double azRad = DegreesToRadians(azimuthDeg);
        double altRad = DegreesToRadians(altitudeDeg);
        double cosAlt = Math.Cos(altRad);

        return (
            East: cosAlt * Math.Sin(azRad),
            North: cosAlt * Math.Cos(azRad),
            Up: Math.Sin(altRad));
    }
}

/// <summary>
/// 地平座標系における透視投影カメラを表します。
/// 基底ベクトルと焦点距離を事前計算し、多数の恒星を高速にスクリーン座標へ投影します。
/// </summary>
public sealed class SkyCamera
{
    private readonly (double X, double Y, double Z) _forward;
    private readonly (double X, double Y, double Z) _right;
    private readonly (double X, double Y, double Z) _up;

    /// <summary>
    /// 出力画像の幅（ピクセル）。
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// 出力画像の高さ（ピクセル）。
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// 水平視野角から算出された焦点距離（ピクセル単位）。
    /// </summary>
    public double FocalLengthPx { get; }

    /// <summary>
    /// 出力画像左端を原点とする投影中心（主点）のX座標（ピクセル）。
    /// </summary>
    public double PrincipalX { get; }

    /// <summary>
    /// 出力画像上端を原点とする投影中心（主点）のY座標（ピクセル）。
    /// </summary>
    public double PrincipalY { get; }

    /// <summary>
    /// 基準幅と水平視野角から透視投影の焦点距離（ピクセル単位）を算出します。
    /// </summary>
    public static double CalculateFocalLengthPx(int referenceWidth, double fieldOfViewDeg)
    {
        if (referenceWidth <= 0) throw new ArgumentOutOfRangeException(nameof(referenceWidth));

        double clampedFov = Math.Clamp(fieldOfViewDeg, 10.0, 150.0);
        return (referenceWidth * 0.5) / Math.Tan(AstroCalculator.DegreesToRadians(clampedFov) * 0.5);
    }

    /// <summary>
    /// カメラの向き・視野角・画像サイズを指定して投影カメラを構築します（投影中心は画像中央）。
    /// </summary>
    public SkyCamera(
        double viewAzimuthDeg,
        double viewAltitudeDeg,
        double fieldOfViewDeg,
        int width,
        int height)
        : this(
            viewAzimuthDeg,
            viewAltitudeDeg,
            CalculateFocalLengthPx(width, fieldOfViewDeg),
            width,
            height,
            width * 0.5,
            height * 0.5)
    {
    }

    /// <summary>
    /// カメラの向き・焦点距離・画像サイズ・投影中心を指定してオフアクシス投影カメラを構築します。
    /// マルチモニター環境で全画面を1つの仮想カメラから切り出す際に使用します。
    /// </summary>
    public SkyCamera(
        double viewAzimuthDeg,
        double viewAltitudeDeg,
        double focalLengthPx,
        int width,
        int height,
        double principalX,
        double principalY)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (focalLengthPx <= 0.0 || double.IsNaN(focalLengthPx) || double.IsInfinity(focalLengthPx))
        {
            throw new ArgumentOutOfRangeException(nameof(focalLengthPx));
        }

        Width = width;
        Height = height;
        FocalLengthPx = focalLengthPx;
        PrincipalX = principalX;
        PrincipalY = principalY;

        _forward = AstroCalculator.HorizontalToEnu(viewAzimuthDeg, viewAltitudeDeg);

        // 地平線に対して常に水平な右方向ベクトルを方位角から直接構築し、天頂付近のジンバルロックを回避する
        double azRad = AstroCalculator.DegreesToRadians(viewAzimuthDeg);
        _right = (Math.Cos(azRad), -Math.Sin(azRad), 0.0);

        // 右手系（right × forward）で画面上方向の基底ベクトルを求める
        _up = Normalize((
            _right.Y * _forward.Z - _right.Z * _forward.Y,
            _right.Z * _forward.X - _right.X * _forward.Z,
            _right.X * _forward.Y - _right.Y * _forward.X));
    }

    /// <summary>
    /// 地平座標をスクリーン座標へ透視投影します。カメラの背面にある場合は null を返します。
    /// </summary>
    public ProjectedPoint? Project(HorizontalCoordinate coord)
    {
        (double X, double Y, double Z) dir = AstroCalculator.HorizontalToEnu(coord.AzimuthDeg, coord.AltitudeDeg);
        double z = Dot(dir, _forward);

        // カメラ背面および極端な端の歪みを防ぐため前方しきい値でクリップする
        if (z <= 0.05)
        {
            return null;
        }

        double x = PrincipalX + (Dot(dir, _right) / z) * FocalLengthPx;
        double y = PrincipalY - (Dot(dir, _up) / z) * FocalLengthPx;

        return new ProjectedPoint((float)x, (float)y, coord.AltitudeDeg);
    }

    /// <summary>
    /// 任意のスクリーン座標に対応する視線方向の地平座標（方位角・高度）を逆算します。
    /// 天の川テクスチャのサンプリングおよび背景グラデーション計算に使用します。
    /// </summary>
    public HorizontalCoordinate UnprojectHorizontal(float screenX, float screenY)
    {
        double nx = (screenX - PrincipalX) / FocalLengthPx;
        double ny = (PrincipalY - screenY) / FocalLengthPx;

        var raw = (
            X: _forward.X + nx * _right.X + ny * _up.X,
            Y: _forward.Y + nx * _right.Y + ny * _up.Y,
            Z: _forward.Z + nx * _right.Z + ny * _up.Z);

        var dir = Normalize(raw);
        double altDeg = AstroCalculator.RadiansToDegrees(Math.Asin(Math.Clamp(dir.Z, -1.0, 1.0)));
        double azDeg = AstroCalculator.NormalizeDegrees(AstroCalculator.RadiansToDegrees(Math.Atan2(dir.X, dir.Y)));
        return new HorizontalCoordinate(azDeg, altDeg);
    }

    /// <summary>
    /// 任意のスクリーン座標に対応する視線方向の地平高度（度）を逆算します。
    /// 背景の夜空グラデーションと地平線境界を正確に描画するために使用します。
    /// </summary>
    public double UnprojectAltitudeDeg(float screenX, float screenY)
    {
        return UnprojectHorizontal(screenX, screenY).AltitudeDeg;
    }

    /// <summary>
    /// 天球上の基準点から目標点へ向かう接ベクトルをスクリーン座標系に投影し、その方向角（ラジアン、右=+X, 下=+Y）を返します。
    /// 月の明るい側（太陽側）が画面上でどの角度を向くかを求めるために使用します。
    /// </summary>
    public double ProjectTangentDirectionAngleRad(HorizontalCoordinate origin, HorizontalCoordinate target)
    {
        (double X, double Y, double Z) o = AstroCalculator.HorizontalToEnu(origin.AzimuthDeg, origin.AltitudeDeg);
        (double X, double Y, double Z) t = AstroCalculator.HorizontalToEnu(target.AzimuthDeg, target.AltitudeDeg);

        double dot = Dot(t, o);
        var tangent = Normalize((t.X - dot * o.X, t.Y - dot * o.Y, t.Z - dot * o.Z));

        double dirX = Dot(tangent, _right);
        double dirY = -Dot(tangent, _up);
        return Math.Atan2(dirY, dirX);
    }

    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static (double X, double Y, double Z) Normalize((double X, double Y, double Z) v)
    {
        double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        if (len <= 1e-12)
        {
            return (0.0, 0.0, 1.0);
        }

        return (v.X / len, v.Y / len, v.Z / len);
    }
}
