using System;

namespace ProjectVolley
{
    /// <summary>Training reference calculations in metres and seconds. See Docs/Physics.md.</summary>
    public static class CalibrationMath
    {
        /// <summary>Vertical rise above standing reach, evaluated on Space release.</summary>
        public static float JumpHeight(float holdSeconds, float approachQuality,
            float tapSeconds, float fullSeconds, float quickRise, float standingRise, float runningRise)
        {
            if (!(tapSeconds >= 0f && fullSeconds > tapSeconds))
                throw new ArgumentException("Jump thresholds must satisfy 0 <= tapSeconds < fullSeconds.");

            float t = ClampUnit((holdSeconds - tapSeconds) / (fullSeconds - tapSeconds));
            float smooth = t * t * (3f - 2f * t);
            float fullRise = standingRise + ClampUnit(approachQuality) * (runningRise - standingRise);
            float minimum = Math.Max(quickRise, fullRise * 0.5f);
            return minimum + smooth * (fullRise - minimum);
        }

        /// <summary>The last third of the lock-to-contact interval. A late lock has no window.</summary>
        public static double AdjustmentStart(double lockTime, double contactTime)
        {
            return lockTime + Math.Max(0.0, contactTime - lockTime) * (2.0 / 3.0);
        }

        /// <summary>Per-axis standard deviation of an untruncated isotropic 2D Gaussian.</summary>
        public static double SigmaFromD90(double diameter)
        {
            if (diameter < 0.0 || double.IsNaN(diameter) || double.IsInfinity(diameter))
                throw new ArgumentOutOfRangeException(nameof(diameter));

            // P(radius <= D90 / 2) = 1 - exp(-D90² / (8 sigma²)) = 0.90.
            return diameter / (2.0 * Math.Sqrt(2.0 * Math.Log(10.0)));
        }

        /// <summary>One position component under constant acceleration, before any collision.</summary>
        public static double Position(double p, double v, double a, double seconds)
        {
            return p + seconds * (v + 0.5 * a * seconds);
        }

        private static float ClampUnit(float value)
        {
            return Math.Max(0f, Math.Min(1f, value));
        }
    }
}
