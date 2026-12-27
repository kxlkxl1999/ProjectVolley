using UnityEngine;

namespace ProjectVolley
{
    // The click records intent. Choose the start once, then advance the pose on the
    // simulation clock. No phase waits for a collision and no ball is moved to fit.
    internal static class ActionTiming
    {
        internal static float Start(float pressed, float predicted, float lead, bool easy)
        {
            float delay = easy ? .125f : .050f;
            float advance = easy ? .040f : .018f;
            return Mathf.Clamp(predicted - lead, pressed - advance, pressed + delay);
        }
    }
}
