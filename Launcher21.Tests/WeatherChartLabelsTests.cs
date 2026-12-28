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
    public void LabelsStayCenteredOnTheirEvenlySpacedDataPoints()
    {
        const float chartWidth = 800f;
        const int dataCount = 8;
        var labels = WeatherChartLabels.SelectPositions(Enumerable.Repeat(40f, dataCount).ToArray(), chartWidth, 10f);

        Assert.Equal([0, 2, 4, 6], labels.Select(label => label.Index));
        foreach (var label in labels)
            Assert.Equal(label.Index * chartWidth / (dataCount - 1), label.Center, precision: 3);
    }

    [Theory]
    [InlineData(2, 300f, 60f, 2)]
    [InlineData(3, 300f, 60f, 3)]
    [InlineData(8, 300f, 60f, 4)]
    [InlineData(8, 800f, 60f, 4)]
    [InlineData(8, 80f, 60f, 2)]
    [InlineData(8, 40f, 60f, 0)]
    public void LabelsFitWithoutOverlap(int dataCount, float chartWidth, float labelWidth, int expectedCount)
    {
        const float gap = 10f;
        var widths = Enumerable.Repeat(labelWidth, dataCount).ToArray();
        var labels = WeatherChartLabels.SelectPositions(widths, chartWidth, gap);
        Assert.Equal(expectedCount, labels.Length);
        Assert.Equal(labels.Length, labels.Select(label => label.Index).Distinct().Count());
        for (int i = 1; i < labels.Length; i++)
        {
            float previousRight = labels[i - 1].Center + widths[labels[i - 1].Index] / 2;
            float currentLeft = labels[i].Center - widths[labels[i].Index] / 2;
            Assert.True(currentLeft >= previousRight + gap - 0.001f);
        }
    }
}
