#nullable enable

using StarryDesktop.Core.Models;

namespace StarryDesktop.Core.Astronomy;

/// <summary>
/// 太陽・月（位置・満ち欠け・視差補正）および肉眼5惑星（水星・金星・火星・木星・土星）の位置を算出します。
/// 太陽の位置は昼光を描画するためではなく、月の満ち欠け・光る向き・惑星位相の算出のみに使用します。
/// </summary>
public static class SolarSystemCalculator
{
    private const double EarthRadiusKm = 6378.137;
    private const double AuInKm = 149597870.7;
    private const double SynodicMonthDays = 29.530588;

    private static readonly DateTimeOffset J2000Utc = new(2000, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly record struct OrbitalElements(
        string Id,
        string JapaneseName,
        double A0, double ADot,
        double E0, double EDot,
        double I0, double IDot,
        double L0, double LDot,
        double LongPeri0, double LongPeriDot,
        double LongNode0, double LongNodeDot);

    // JPL Standish (1992) J2000 軌道要素（1800〜2050年向け高精度近似）
    private static readonly OrbitalElements EarthElements = new(
        "Earth", "地球",
        1.00000261, 0.00000562,
        0.01671123, -0.00004392,
        -0.00001531, -0.01294668,
        100.46457166, 35999.37244981,
        102.93768193, 0.32327364,
        0.0, 0.0);

    private static readonly OrbitalElements[] VisiblePlanetElements =
    [
        new("Mercury", "水星",
            0.38709927, 0.00000037,
            0.20563593, 0.00001906,
            7.00497902, -0.00594749,
            252.25032350, 149472.67411175,
            77.45779628, 0.16047689,
            48.33076593, -0.12534081),
        new("Venus", "金星",
            0.72333566, 0.00000390,
            0.00677672, -0.00004107,
            3.39467605, -0.00078890,
            181.97909950, 58517.81538729,
            131.60246718, 0.00268329,
            76.67984255, -0.27769418),
        new("Mars", "火星",
            1.52371034, 0.00001847,
            0.09339410, 0.00007882,
            1.84969142, -0.00813131,
            -4.55343205, 19140.30268499,
            -23.94362959, 0.44441088,
            49.55953891, -0.29257343),
        new("Jupiter", "木星",
            5.20288700, -0.00011607,
            0.04838624, -0.00013253,
            1.30439695, -0.00183714,
            34.39644051, 3034.74612775,
            14.72847983, 0.21252668,
            100.47390909, 0.20469106),
        new("Saturn", "土星",
            9.53667594, -0.00125060,
            0.05386179, -0.00050991,
            2.48599187, 0.00193609,
            49.95424423, 1222.49362201,
            92.59887831, -0.41897216,
            113.66242448, -0.28867794)
    ];

    /// <summary>
    /// 指定UTC日時における太陽の地心赤道座標・真黄経・地球太陽距離（AU）を算出します。
    /// </summary>
    public static (EquatorialCoordinate Equatorial, double TrueLongitudeDeg, double DistanceAu) CalculateSunState(DateTimeOffset utcTime)
    {
        double t = GetJulianCenturiesSinceJ2000(utcTime);
        double epsRad = AstroCalculator.DegreesToRadians(GetMeanObliquityDeg(t));

        double l0 = 280.46646 + 36000.76983 * t + 0.0003032 * t * t;
        double mDeg = 357.52911 + 35999.05029 * t - 0.0001537 * t * t;
        double mRad = AstroCalculator.DegreesToRadians(mDeg);
        double e = 0.016708634 - 0.000042037 * t - 0.0000001267 * t * t;

        double cDeg = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(mRad)
                    + (0.019993 - 0.000101 * t) * Math.Sin(2.0 * mRad)
                    + 0.000289 * Math.Sin(3.0 * mRad);

        double trueLonDeg = AstroCalculator.NormalizeDegrees(l0 + cDeg);
        double trueLonRad = AstroCalculator.DegreesToRadians(trueLonDeg);
        double vRad = AstroCalculator.DegreesToRadians(mDeg + cDeg);

        double distanceAu = (1.000001018 * (1.0 - e * e)) / (1.0 + e * Math.Cos(vRad));

        double sinLon = Math.Sin(trueLonRad);
        double cosLon = Math.Cos(trueLonRad);
        double raDeg = AstroCalculator.NormalizeDegrees(
            AstroCalculator.RadiansToDegrees(Math.Atan2(Math.Cos(epsRad) * sinLon, cosLon)));
        double decDeg = AstroCalculator.RadiansToDegrees(Math.Asin(Math.Clamp(Math.Sin(epsRad) * sinLon, -1.0, 1.0)));

        return (new EquatorialCoordinate(raDeg, decDeg), trueLonDeg, distanceAu);
    }

    /// <summary>
    /// 指定UTC日時における月の地心位置および満ち欠け（位相角・輝面比・月齢・太陽位置）を算出します。
    /// </summary>
    public static MoonState CalculateMoon(DateTimeOffset utcTime)
    {
        double t = GetJulianCenturiesSinceJ2000(utcTime);
        double t2 = t * t;
        double t3 = t2 * t;
        double t4 = t3 * t;

        // Meeus Chapter 47 基本引数（度）
        double lp = 218.3164477 + 481267.88123421 * t - 0.0015786 * t2 + t3 / 538841.0 - t4 / 65194000.0;
        double d = 297.8501921 + 445267.1114034 * t - 0.0018819 * t2 + t3 / 545868.0 - t4 / 113065000.0;
        double m = 357.5291092 + 35999.0502909 * t - 0.0001536 * t2 + t3 / 24490000.0;
        double mp = 134.9633964 + 477198.8675055 * t + 0.0087414 * t2 + t3 / 69699.0 - t4 / 14712000.0;
        double f = 93.2720950 + 483202.0175233 * t - 0.0036539 * t2 - t3 / 3526000.0 + t4 / 863310000.0;

        double dRad = AstroCalculator.DegreesToRadians(d);
        double mRad = AstroCalculator.DegreesToRadians(m);
        double mpRad = AstroCalculator.DegreesToRadians(mp);
        double fRad = AstroCalculator.DegreesToRadians(f);

        double eccFactor = 1.0 - 0.002516 * t - 0.0000074 * t2;

        // 黄経の主要摂動項（単位: 1e-6 度）
        double sigmaL =
            6288774.0 * Math.Sin(mpRad)
            + 1274027.0 * Math.Sin(2.0 * dRad - mpRad)
            + 658314.0 * Math.Sin(2.0 * dRad)
            + 213618.0 * Math.Sin(2.0 * mpRad)
            - 185116.0 * eccFactor * Math.Sin(mRad)
            - 114332.0 * Math.Sin(2.0 * fRad)
            + 58793.0 * Math.Sin(2.0 * dRad - 2.0 * mpRad)
            + 57066.0 * eccFactor * Math.Sin(2.0 * dRad - mRad - mpRad)
            + 53322.0 * Math.Sin(2.0 * dRad + mpRad)
            + 45758.0 * eccFactor * Math.Sin(2.0 * dRad - mRad)
            - 40923.0 * eccFactor * Math.Sin(mRad - mpRad)
            - 34720.0 * Math.Sin(dRad)
            - 30383.0 * eccFactor * Math.Sin(mRad + mpRad)
            + 15327.0 * Math.Sin(2.0 * dRad - 2.0 * fRad)
            - 12528.0 * Math.Sin(mpRad + 2.0 * fRad)
            + 10980.0 * Math.Sin(mpRad - 2.0 * fRad)
            + 10675.0 * Math.Sin(4.0 * dRad - mpRad)
            + 10034.0 * Math.Sin(3.0 * mpRad);

        // 距離の主要摂動項（単位: 1e-3 km）
        double sigmaR =
            -20905355.0 * Math.Cos(mpRad)
            - 3699111.0 * Math.Cos(2.0 * dRad - mpRad)
            - 2955968.0 * Math.Cos(2.0 * dRad)
            - 569925.0 * Math.Cos(2.0 * mpRad)
            + 48888.0 * eccFactor * Math.Cos(mRad)
            - 3149.0 * Math.Cos(2.0 * fRad)
            + 246158.0 * Math.Cos(2.0 * dRad - 2.0 * mpRad)
            - 152138.0 * eccFactor * Math.Cos(2.0 * dRad - mRad - mpRad)
            - 170733.0 * Math.Cos(2.0 * dRad + mpRad)
            - 204586.0 * eccFactor * Math.Cos(2.0 * dRad - mRad);

        // 黄緯の主要摂動項（単位: 1e-6 度）
        double sigmaB =
            5128122.0 * Math.Sin(fRad)
            + 280602.0 * Math.Sin(mpRad + fRad)
            + 277693.0 * Math.Sin(mpRad - fRad)
            + 173237.0 * Math.Sin(2.0 * dRad - fRad)
            + 55413.0 * Math.Sin(2.0 * dRad - mpRad + fRad)
            + 46271.0 * Math.Sin(2.0 * dRad - mpRad - fRad)
            + 32573.0 * Math.Sin(2.0 * dRad + fRad)
            + 17198.0 * Math.Sin(2.0 * mpRad + fRad);

        double moonLonDeg = AstroCalculator.NormalizeDegrees(lp + sigmaL / 1_000_000.0);
        double moonLatDeg = sigmaB / 1_000_000.0;
        double distanceKm = 385000.56 + sigmaR / 1_000.0;

        double epsRad = AstroCalculator.DegreesToRadians(GetMeanObliquityDeg(t));
        double lonRad = AstroCalculator.DegreesToRadians(moonLonDeg);
        double latRad = AstroCalculator.DegreesToRadians(moonLatDeg);

        double sinLat = Math.Sin(latRad);
        double cosLat = Math.Cos(latRad);
        double sinLon = Math.Sin(lonRad);
        double cosLon = Math.Cos(lonRad);
        double sinEps = Math.Sin(epsRad);
        double cosEps = Math.Cos(epsRad);

        double moonRaDeg = AstroCalculator.NormalizeDegrees(
            AstroCalculator.RadiansToDegrees(Math.Atan2(sinLon * cosEps - Math.Tan(latRad) * sinEps, cosLon)));
        double moonDecDeg = AstroCalculator.RadiansToDegrees(
            Math.Asin(Math.Clamp(sinLat * cosEps + cosLat * sinEps * sinLon, -1.0, 1.0)));

        (EquatorialCoordinate sunEq, double sunLonDeg, double sunDistanceAu) = CalculateSunState(utcTime);

        // 太陽と月の地心離角 ψ から、太陽-月-地球角 i および輝面比を求める
        double sunRaRad = AstroCalculator.DegreesToRadians(sunEq.RightAscensionDeg);
        double sunDecRad = AstroCalculator.DegreesToRadians(sunEq.DeclinationDeg);
        double moonRaRad = AstroCalculator.DegreesToRadians(moonRaDeg);
        double moonDecRad = AstroCalculator.DegreesToRadians(moonDecDeg);

        double cosPsi = Math.Sin(sunDecRad) * Math.Sin(moonDecRad)
                      + Math.Cos(sunDecRad) * Math.Cos(moonDecRad) * Math.Cos(sunRaRad - moonRaRad);
        double psiRad = Math.Acos(Math.Clamp(cosPsi, -1.0, 1.0));

        double moonDistanceAu = distanceKm / AuInKm;
        double phaseAngleSolarRad = Math.Atan2(
            sunDistanceAu * Math.Sin(psiRad),
            moonDistanceAu - sunDistanceAu * Math.Cos(psiRad));

        double illumination = Math.Clamp((1.0 + Math.Cos(phaseAngleSolarRad)) * 0.5, 0.0, 1.0);
        // 満ち欠け描画では 0°=新月, 180°=満月 となる離角を使うため (π - i) として表現する
        double effectiveElongationDeg = AstroCalculator.RadiansToDegrees(Math.PI - phaseAngleSolarRad);

        double deltaLonDeg = AstroCalculator.NormalizeDegrees(moonLonDeg - sunLonDeg);
        bool isWaxing = deltaLonDeg < 180.0;
        double moonAgeDays = SynodicMonthDays * (deltaLonDeg / 360.0);

        return new MoonState(
            moonRaDeg,
            moonDecDeg,
            distanceKm,
            effectiveElongationDeg,
            illumination,
            moonAgeDays,
            isWaxing,
            sunEq.RightAscensionDeg,
            sunEq.DeclinationDeg);
    }

    /// <summary>
    /// 月の地心高度に対して地平視差補正（約0.95度）を適用し、地表からの見かけの高度へ補正します。
    /// </summary>
    public static HorizontalCoordinate ApplyLunarParallax(HorizontalCoordinate geocentricHorizontal, double distanceKm)
    {
        if (distanceKm <= EarthRadiusKm)
        {
            return geocentricHorizontal;
        }

        double horizontalParallaxDeg = AstroCalculator.RadiansToDegrees(
            Math.Asin(Math.Clamp(EarthRadiusKm / distanceKm, -1.0, 1.0)));
        double altRad = AstroCalculator.DegreesToRadians(geocentricHorizontal.AltitudeDeg);
        double topocentricAlt = geocentricHorizontal.AltitudeDeg - horizontalParallaxDeg * Math.Cos(altRad);

        return new HorizontalCoordinate(geocentricHorizontal.AzimuthDeg, topocentricAlt);
    }

    /// <summary>
    /// 指定UTC日時における水星・金星・火星・木星・土星の地心位置と見かけの等級を算出します。
    /// </summary>
    public static IReadOnlyList<PlanetPosition> CalculatePlanets(DateTimeOffset utcTime)
    {
        double t = GetJulianCenturiesSinceJ2000(utcTime);
        double epsRad = AstroCalculator.DegreesToRadians(GetMeanObliquityDeg(t));
        double sinEps = Math.Sin(epsRad);
        double cosEps = Math.Cos(epsRad);

        (double ex, double ey, double ez) = ComputeHeliocentricEcliptic(EarthElements, t);
        double earthR = Math.Sqrt(ex * ex + ey * ey + ez * ez);

        var result = new List<PlanetPosition>(VisiblePlanetElements.Length);

        foreach (OrbitalElements planet in VisiblePlanetElements)
        {
            (double px, double py, double pz) = ComputeHeliocentricEcliptic(planet, t);
            double planetR = Math.Sqrt(px * px + py * py + pz * pz);

            double dx = px - ex;
            double dy = py - ey;
            double dz = pz - ez;
            double distAu = Math.Sqrt(dx * dx + dy * dy + dz * dz);

            // 黄道直交座標から赤道直交座標へ変換して地心赤経・赤緯を求める
            double xEq = dx;
            double yEq = dy * cosEps - dz * sinEps;
            double zEq = dy * sinEps + dz * cosEps;

            double raDeg = AstroCalculator.NormalizeDegrees(AstroCalculator.RadiansToDegrees(Math.Atan2(yEq, xEq)));
            double decDeg = AstroCalculator.RadiansToDegrees(Math.Atan2(zEq, Math.Sqrt(xEq * xEq + yEq * yEq)));

            double cosPhase = Math.Clamp(
                (planetR * planetR + distAu * distAu - earthR * earthR) / Math.Max(1e-9, 2.0 * planetR * distAu),
                -1.0,
                1.0);
            double phaseDeg = AstroCalculator.RadiansToDegrees(Math.Acos(cosPhase));
            double magnitude = EstimateVisualMagnitude(planet.Id, planetR, distAu, phaseDeg);

            result.Add(new PlanetPosition(planet.Id, planet.JapaneseName, raDeg, decDeg, magnitude, distAu));
        }

        return result;
    }

    private static (double X, double Y, double Z) ComputeHeliocentricEcliptic(OrbitalElements el, double t)
    {
        double a = el.A0 + el.ADot * t;
        double e = el.E0 + el.EDot * t;
        double iDeg = el.I0 + el.IDot * t;
        double lDeg = el.L0 + el.LDot * t;
        double longPeriDeg = el.LongPeri0 + el.LongPeriDot * t;
        double longNodeDeg = el.LongNode0 + el.LongNodeDot * t;

        double omegaDeg = longPeriDeg - longNodeDeg;
        double mDeg = AstroCalculator.NormalizeDegrees(lDeg - longPeriDeg);
        if (mDeg > 180.0)
        {
            mDeg -= 360.0;
        }

        double mRad = AstroCalculator.DegreesToRadians(mDeg);
        double eccAnomalyRad = SolveKeplerEquation(mRad, e);

        double xOrb = a * (Math.Cos(eccAnomalyRad) - e);
        double yOrb = a * Math.Sqrt(Math.Max(0.0, 1.0 - e * e)) * Math.Sin(eccAnomalyRad);

        double omegaRad = AstroCalculator.DegreesToRadians(omegaDeg);
        double nodeRad = AstroCalculator.DegreesToRadians(longNodeDeg);
        double incRad = AstroCalculator.DegreesToRadians(iDeg);

        double cosW = Math.Cos(omegaRad);
        double sinW = Math.Sin(omegaRad);
        double cosO = Math.Cos(nodeRad);
        double sinO = Math.Sin(nodeRad);
        double cosI = Math.Cos(incRad);
        double sinI = Math.Sin(incRad);

        double xEcl = (cosO * cosW - sinO * sinW * cosI) * xOrb + (-cosO * sinW - sinO * cosW * cosI) * yOrb;
        double yEcl = (sinO * cosW + cosO * sinW * cosI) * xOrb + (-sinO * sinW + cosO * cosW * cosI) * yOrb;
        double zEcl = (sinW * sinI) * xOrb + (cosW * sinI) * yOrb;

        return (xEcl, yEcl, zEcl);
    }

    private static double SolveKeplerEquation(double meanAnomalyRad, double eccentricity)
    {
        double eAnomaly = meanAnomalyRad + eccentricity * Math.Sin(meanAnomalyRad);
        for (int iter = 0; iter < 8; iter++)
        {
            double delta = (eAnomaly - eccentricity * Math.Sin(eAnomaly) - meanAnomalyRad)
                         / (1.0 - eccentricity * Math.Cos(eAnomaly));
            eAnomaly -= delta;
            if (Math.Abs(delta) < 1e-10)
            {
                break;
            }
        }

        return eAnomaly;
    }

    private static double EstimateVisualMagnitude(string id, double rAu, double deltaAu, double phaseDeg)
    {
        double distanceTerm = 5.0 * Math.Log10(Math.Max(1e-6, rAu * deltaAu));
        double phi2 = phaseDeg * phaseDeg;
        double phi3 = phi2 * phaseDeg;

        return id switch
        {
            "Mercury" => -0.36 + distanceTerm + 0.0380 * phaseDeg - 0.000273 * phi2 + 0.000002 * phi3,
            "Venus" => -4.40 + distanceTerm + 0.0009 * phaseDeg + 0.000239 * phi2 - 0.00000065 * phi3,
            "Mars" => -1.52 + distanceTerm + 0.016 * phaseDeg,
            "Jupiter" => -9.40 + distanceTerm + 0.005 * phaseDeg,
            "Saturn" => -8.88 + distanceTerm + 0.044 * phaseDeg,
            _ => 0.0
        };
    }

    private static double GetJulianCenturiesSinceJ2000(DateTimeOffset utcTime)
        => (utcTime.ToUniversalTime() - J2000Utc).TotalDays / 36525.0;

    private static double GetMeanObliquityDeg(double julianCenturies)
        => 23.439291 - 0.0130042 * julianCenturies;
}
