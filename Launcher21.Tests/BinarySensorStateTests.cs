namespace Launcher21.Tests;

public class BinarySensorStateTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("0")]
    [InlineData("0,0")]
    [InlineData("false")]
    [InlineData("OFF")]
    [InlineData("closed")]
    [InlineData("dry")]
    [InlineData("clear")]
    [InlineData("quiet")]
    [InlineData(" aus ")]
    [InlineData("Geschlossen")]
    [InlineData("Trocken")]
    [InlineData("Klar")]
    [InlineData("Ruhig")]
    [InlineData(" uit ")]
    [InlineData("Gesloten")]
    [InlineData("Droog")]
    [InlineData("Geen rook")]
    [InlineData("Rustig")]
    [InlineData("Éteint")]
    [InlineData("Fermé")]
    [InlineData("Sec")]
    [InlineData("Sans fumée")]
    [InlineData("Calme")]
    [InlineData("unknown")]
    [InlineData("unavailable")]
    public void KnownInactiveValuesAreRecognizedRegardlessOfLanguage(string? value)
    {
        Assert.True(BinarySensorState.TryGetKnownState(value, out bool active));
        Assert.False(active);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0,5")]
    [InlineData("2.0")]
    public void PositiveNumericValuesAreActive(string value)
    {
        Assert.True(BinarySensorState.TryGetKnownState(value, out bool active));
        Assert.True(active);
    }

    [Theory]
    [InlineData("Bewegung")]
    [InlineData("Motion")]
    [InlineData("Offen")]
    [InlineData("Open")]
    [InlineData("Nass")]
    [InlineData("Wet")]
    [InlineData("Rauch")]
    [InlineData("Smoke")]
    [InlineData("Aan")]
    [InlineData("Nat")]
    [InlineData("Rook")]
    [InlineData("Beweging")]
    [InlineData("Allumé")]
    [InlineData("Ouvert")]
    [InlineData("Humide")]
    [InlineData("Fumée")]
    [InlineData("Mouvement")]
    public void OtherValuesContinueToLocalizedEvaluation(string value)
    {
        Assert.False(BinarySensorState.TryGetKnownState(value, out _));
    }
}
