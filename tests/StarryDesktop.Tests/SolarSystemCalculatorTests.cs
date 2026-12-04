#nullable enable

using StarryDesktop.Core.Astronomy;
using StarryDesktop.Core.Models;

namespace StarryDesktop.Tests;

/// <summary>
/// 月の満ち欠け（輝面比・月齢）および5大惑星位置計算の単体テストです。
/// </summary>
public sealed class SolarSystemCalculatorTests
{
    [Fact]
    public void CalculateMoon_KnownPhasesIn2026Jan_MatchIlluminationAndWaxingState()
    {
        // 2026年1月3日 10:03 UTC: 満月
        MoonState fullMoon = SolarSystemCalculator.CalculateMoon(new DateTimeOffset(2026, 1, 3, 10, 3, 0, TimeSpan.Zero));
        Assert.True(fullMoon.IlluminationFraction > 0.98, $"Expected full moon >0.98, got {fullMoon.IlluminationFraction}");

        // 2026年1月10日 15:48 UTC: 下弦の月
        MoonState lastQuarter = SolarSystemCalculator.CalculateMoon(new DateTimeOffset(2026, 1, 10, 15, 48, 0, TimeSpan.Zero));
        Assert.InRange(lastQuarter.IlluminationFraction, 0.45, 0.55);
        Assert.False(lastQuarter.IsWaxing);

        // 2026年1月18日 19:52 UTC: 新月
        MoonState newMoon = SolarSystemCalculator.CalculateMoon(new DateTimeOffset(2026, 1, 18, 19, 52, 0, TimeSpan.Zero));
        Assert.True(newMoon.IlluminationFraction < 0.02, $"Expected new moon <0.02, got {newMoon.IlluminationFraction}");

        // 2026年1月26日 04:47 UTC: 上弦の月
        MoonState firstQuarter = SolarSystemCalculator.CalculateMoon(new DateTimeOffset(2026, 1, 26, 4, 47, 0, TimeSpan.Zero));
        Assert.InRange(firstQuarter.IlluminationFraction, 0.45, 0.55);
        Assert.True(firstQuarter.IsWaxing);
    }

    [Fact]
    public void CalculatePlanets_ReturnsAllFiveNakedEyePlanets_AndJupiterOpposition2026JanIsAccurate()
    {
        // 2026年1月10日 00:00 UTC: 木星がふたご座（衝付近）に位置する時期
        IReadOnlyList<PlanetPosition> planets = SolarSystemCalculator.CalculatePlanets(
            new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(5, planets.Count);
        Assert.Contains(planets, p => p.Id == "Mercury" && p.JapaneseName == "水星");
        Assert.Contains(planets, p => p.Id == "Venus" && p.JapaneseName == "金星");
        Assert.Contains(planets, p => p.Id == "Mars" && p.JapaneseName == "火星");
        Assert.Contains(planets, p => p.Id == "Jupiter" && p.JapaneseName == "木星");
        Assert.Contains(planets, p => p.Id == "Saturn" && p.JapaneseName == "土星");

        foreach (PlanetPosition planet in planets)
        {
            Assert.InRange(planet.RightAscensionDeg, 0.0, 360.0);
            Assert.InRange(planet.DeclinationDeg, -30.0, 30.0);
        }

        PlanetPosition jupiter = planets.Single(p => p.Id == "Jupiter");
        Assert.InRange(jupiter.RightAscensionDeg, 109.0, 113.5);
        Assert.InRange(jupiter.DeclinationDeg, 20.5, 24.0);
        Assert.True(jupiter.Magnitude < -2.0, $"Expected bright Jupiter <-2.0 mag, got {jupiter.Magnitude}");
    }
}
