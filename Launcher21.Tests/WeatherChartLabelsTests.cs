using System.Globalization;

namespace Launcher21.Tests;

public class WeatherChartLabelsTests
{
    [Theory]
    [InlineData("en-US", "1:35 PM")]
    [InlineData("de-DE", "13:35")]
    [InlineData("en-GB", "13:35")]
    public void TimeLabelsPreserveMinutesAndCulture(string cultureName, string expected) =>
        Assert.Equal(expected, WeatherChartLabels.FormatTime(new DateTime(2026, 12, 23, 13, 35, 0), "unused", CultureInfo.GetCultureInfo(cultureName)));

    [Fact]
    public void MissingTimeUsesProvidedLabel() =>
        Assert.Equal("Forecast", WeatherChartLabels.FormatTime(null, "Forecast", CultureInfo.GetCultureInfo("en-US")));

    [Fact]
    public void EightForecastPointsUseRegularTimeIntervals()
    {
        var labels = WeatherChartLabels.SelectPositions(Enumerable.Repeat(40f, 8).ToArray(), 800f, 10f);
        Assert.Equal([0, 2, 4, 6], labels.Select(label => label.Index));
    }

    [Theory]
    [InlineData(2, 300f, 60f, 2)]
    [InlineData(3, 300f, 60f, 3)]
    [InlineData(8, 300f, 60f, 3)]
    [InlineData(8, 800f, 60f, 4)]
    [InlineData(8, 80f, 60f, 1)]
    [InlineData(8, 40f, 60f, 0)]
    public void LabelsFitWithoutOverlap(int dataCount, float chartWidth, float labelWidth, int expectedCount)
    {
        const float gap = 10f;
        var widths = Enumerable.Repeat(labelWidth, dataCount).ToArray();
        var labels = WeatherChartLabels.SelectPositions(widths, chartWidth, gap);
        Assert.Equal(expectedCount, labels.Length);
        Assert.Equal(labels.Length, labels.Select(label => label.Index).Distinct().Count());
        float right = -gap;
        foreach (var label in labels)
        {
            float left = label.Center - widths[label.Index] / 2;
            Assert.True(left >= right + gap - 0.001f);
            right = label.Center + widths[label.Index] / 2;
            Assert.InRange(right, 0, chartWidth);
        }
    }
}
