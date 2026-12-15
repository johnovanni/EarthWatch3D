using EarthWatch3D.Core.Temperature;

namespace EarthWatch3D.Tests;

public class TemperatureTextTests
{
    [Fact]
    public void ReadingGivesFahrenheitThenCelsius()
    {
        Assert.Equal("41 °F (5 °C)", TemperatureText.Reading(5));
        Assert.Equal("−40 °F (−40 °C)", TemperatureText.Reading(-40));
        Assert.Equal("32 °F (0 °C)", TemperatureText.Reading(-0.2));
        Assert.Equal("32 °F (0 °C)", TemperatureText.Reading(0));
    }

    [Fact]
    public void ReadingNeverShowsNegativeZero()
    {
        // -17.9 C is -0.22 F: the Fahrenheit part rounds to zero.
        Assert.Equal("0 °F (−18 °C)", TemperatureText.Reading(-17.9));
    }

    [Fact]
    public void DifferenceScalesByOnePointEightOnly()
    {
        Assert.Equal("+1.8 °F (+1.0 °C)", TemperatureText.Difference(1.0));
        Assert.Equal("−0.9 °F (−0.5 °C)", TemperatureText.Difference(-0.5));
        Assert.Equal("0.0 °F (0.0 °C)", TemperatureText.Difference(0));
        Assert.Equal("0.0 °F (0.0 °C)", TemperatureText.Difference(-0.01));
    }
}
