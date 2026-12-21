using System.Drawing;

namespace Launcher21;

public class ColorInterpolator
{
    public Color InterpolateBetween(Color endPoint1, Color endPoint2, double lambda)
    {
        lambda = Math.Clamp(lambda, 0.0, 1.0);

        return Color.FromArgb(
            InterpolateComponent(endPoint1.R, endPoint2.R, lambda),
            InterpolateComponent(endPoint1.G, endPoint2.G, lambda),
            InterpolateComponent(endPoint1.B, endPoint2.B, lambda)
        );
    }

    private static byte InterpolateComponent(byte start, byte end, double lambda)
    {
        return (byte)(start + (end - start) * lambda);
    }
}
