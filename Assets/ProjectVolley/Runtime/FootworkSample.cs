using UnityEngine;

namespace ProjectVolley
{
    // The ball replay stops shortly after landing. Keep a separate bounded
    // movement trace for notes made while walking around between attempts.
    [System.Serializable]
    internal struct FootworkSample
    {
        public float clock, yaw, stride;
        public Vector2 move;
        public bool sprint, grounded, charging;
        public Vector3 feet, velocity, leftShoe, rightShoe, leftKnee, rightKnee, leftHand, rightHand;
        public Quaternion hips, chest;
    }

    public sealed partial class AthleteView
    {
        internal void ReadFootwork(ref FootworkSample sample)
        {
            sample.hips = hips.localRotation;
            sample.chest = trunk.localRotation;
            sample.leftShoe = limbs[0].shoe.localPosition;
            sample.rightShoe = limbs[1].shoe.localPosition;
            sample.leftKnee = limbs[0].calf.localPosition;
            sample.rightKnee = limbs[1].calf.localPosition;
            sample.leftHand = limbs[0].hand.localPosition;
            sample.rightHand = limbs[1].hand.localPosition;
        }
    }

    internal sealed partial class TrainingTrial
    {
        private readonly FootworkSample[] footwork = new FootworkSample[6 * 60];
        private int footworkCount, footworkTick;
        private float settleUntil;

        private void CaptureFootwork(MotionInput input)
        {
            if (Ball.FlightTime-Ball.LandTime <= 1.5f || ++footworkTick%2 != 0) return;
            if (Player.Speed>.01f || !Player.Grounded || Player.Charging || input.Move.sqrMagnitude>.001f)
                settleUntil=Clock+.48f;
            if (Clock>settleUntil) return;
            ref var frame = ref footwork[footworkCount++ % footwork.Length];
            frame = new FootworkSample {
                clock=Clock, feet=Player.Feet, velocity=Player.Velocity, yaw=Player.Yaw,
                stride=Player.Stride, move=input.Move, sprint=input.Sprint,
                grounded=Player.Grounded, charging=Player.Charging
            };
            Body.ReadFootwork(ref frame);
        }

        private FootworkSample[] RecentFootwork()
        {
            int count = Mathf.Min(footworkCount,footwork.Length);
            var result = new FootworkSample[count];
            for (int i=0;i<count;i++)
                result[i]=footwork[(footworkCount-count+i)%footwork.Length];
            return result;
        }
    }
}
