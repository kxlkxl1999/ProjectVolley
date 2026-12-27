using System;
using ProjectVolley;

internal static class Program
{
    private static int checks;

    private static int Main()
    {
        try
        {
            CheckJump();
            CheckInputWindow();
            CheckDispersion();
            CheckFeed();
            Console.WriteLine($"PASS: {checks} checks (jump, adjustment window, D90, DEF-001).");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL after {checks} checks: {error.Message}");
            return 1;
        }
    }

    private static void CheckJump()
    {
        static float Rise(float held, float approach) =>
            CalibrationMath.JumpHeight(held, approach, 0.07f, 0.147f, 0.29f, 0.58f, 0.84f);

        Near("quick tap", Rise(0f, 0f), 0.29);
        Near("tap while sprinting", Rise(0.07f, 1f), 0.42);
        Near("quarter charge smoothstep", Rise(0.08925f, 0f), 0.3353125);
        Near("half charge standing", Rise(0.1085f, 0f), 0.435);
        Near("half charge running", Rise(0.1085f, 1f), 0.63);
        Near("partial approach", Rise(0.147f, 0.5f), 0.71);
        Near("standing", Rise(0.147f, 0f), 0.58);
        Near("running", Rise(0.147f, 1f), 0.84);
        Near("hold cap", Rise(2f, 1f), 0.84);
        Near("negative approach", Rise(1f, -1f), 0.58);
        Near("approach cap", Rise(1f, 2f), 0.84);
        Reject<ArgumentException>("equal thresholds", () =>
            CalibrationMath.JumpHeight(0.1f, 0f, 0.1f, 0.1f, 0.25f, 0.52f, 0.67f));
    }

    private static void CheckInputWindow()
    {
        Near("last third", CalibrationMath.AdjustmentStart(5.0, 5.9), 5.6);
        Near("setter: last ninth of original flight", CalibrationMath.AdjustmentStart(0.6, 0.9), 0.8);
        Near("instant contact", CalibrationMath.AdjustmentStart(3, 3), 3);
        Near("already missed", CalibrationMath.AdjustmentStart(4, 3), 4);
    }

    private static void CheckDispersion()
    {
        Near("zero scatter", CalibrationMath.SigmaFromD90(0), 0);
        Reject<ArgumentOutOfRangeException>("negative diameter", () => CalibrationMath.SigmaFromD90(-1));
        foreach (double d in new[] { 0.25, 0.55, 1.00 })
        {
            double sigma = CalibrationMath.SigmaFromD90(d);
            double r = 0.5 * d;
            Near($"D90 coverage, d={d}", 1.0 - Math.Exp(-0.5 * r * r / (sigma * sigma)), 0.90, 1e-12);
        }
    }

    private static void CheckFeed()
    {
        // DEF-001 uses local axes (right, up, forward) and no air forces.
        static double Height(double t) => CalibrationMath.Position(3.0, 0.30525, -9.81, t);
        static double Forward(double t) => CalibrationMath.Position(6.0, -4.375, 0, t);

        Near("release height", Height(0), 3.0);
        Near("net crossing", Forward(1.0 / 4.375), 5.0);
        Near("height at net", Height(1.0 / 4.375), 2.8135102040816324);
        Near("step 96 first floor contact", Height(96.0 / 120), 0.105);
        Near("step 96 forward position", Forward(96.0 / 120), 2.50);
        if (Height(95.0 / 120) <= 0.105)
            throw new InvalidOperationException("DEF-001 touched the floor too soon.");
        checks++;
    }

    private static void Near(string name, double actual, double expected, double tolerance = 1e-6)
    {
        if (!(Math.Abs(actual - expected) <= tolerance))
            throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
        checks++;
    }

    private static void Reject<T>(string name, Action attempt) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T)
        {
            checks++;
            return;
        }
        throw new InvalidOperationException($"{name}: missing {typeof(T).Name}.");
    }
}
