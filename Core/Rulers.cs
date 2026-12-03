namespace Raint.Core;

public enum RulerMode { Off, Parallel, OnePoint, TwoPoint }

public sealed record RulerSettings(RulerMode Mode = RulerMode.Off, double Angle = 0, double Horizon = .43,
    double Left = -.30, double Right = 1.30)
{
    public IEnumerable<Dot> Directions(Dot origin, int width, int height)
    {
        switch (Mode)
        {
            case RulerMode.Parallel:
                double theta = Angle * Math.PI / 180;
                yield return new Dot(Math.Cos(theta), Math.Sin(theta));
                break;
            case RulerMode.OnePoint:
                yield return new Dot(width / 2.0 - origin.X, height * Horizon - origin.Y);
                yield return new Dot(1, 0);
                yield return new Dot(0, 1);
                break;
            case RulerMode.TwoPoint:
                yield return new Dot(width * Left - origin.X, height * Horizon - origin.Y);
                yield return new Dot(width * Right - origin.X, height * Horizon - origin.Y);
                yield return new Dot(0, 1);
                break;
        }
    }

    public Dot? Choose(Dot origin, Dot current, int width, int height)
    {
        Dot? chosen = null;
        double best = -1;
        foreach (Dot axis in Directions(origin, width, height))
        {
            double length = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
            if (length < .0001) continue;
            var unit = new Dot(axis.X / length, axis.Y / length);
            double score = Math.Abs((current.X - origin.X) * unit.X + (current.Y - origin.Y) * unit.Y);
            if (score <= best) continue;
            chosen = unit;
            best = score;
        }
        return chosen;
    }

    public static Dot Project(Dot origin, Dot current, Dot axis)
    {
        double projection = (current.X - origin.X) * axis.X + (current.Y - origin.Y) * axis.Y;
        return new Dot(origin.X + axis.X * projection, origin.Y + axis.Y * projection);
    }
}
