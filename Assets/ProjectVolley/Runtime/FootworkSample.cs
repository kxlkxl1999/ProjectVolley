using UnityEngine;

namespace ProjectVolley
{
    // The ball replay stops shortly after landing. Keep a separate bounded
    // movement trace for notes made while walking around between attempts.
    [System.Serializable]
    internal struct FootworkSample
    {
        public float clock, yaw, bodyYaw, stride;
        public Vector2 move, mouse, firstMove, firstMouse;
        public int firstButtons, buttons;
        public bool sprint, grounded, charging;
        public Vector3 feet, velocity, leftShoe, rightShoe, leftKnee, rightKnee, leftHand, rightHand;
        public Quaternion hips, chest;
        public Millimetres pelvisMm, centreMm, leftElbowMm, rightElbowMm, leftShoulderMm, rightShoulderMm;
        public SignedRotation leftFootQ, rightFootQ, leftWristQ, rightWristQ;
    }

    // Quantise only the additional late-pose channels. This keeps the JSON
    // window bounded without shortening it or losing a movement sample.
    [System.Serializable]
    internal struct Millimetres
    {
        public int x, y, z;
        public Millimetres(Vector3 v)
        {
            x=Mathf.RoundToInt(v.x*1000);
            y=Mathf.RoundToInt(v.y*1000);
            z=Mathf.RoundToInt(v.z*1000);
        }
    }

    [System.Serializable]
    internal struct SignedRotation
    {
        public int x, y, z, w;
        public SignedRotation(Quaternion q)
        {
            x=Mathf.RoundToInt(q.x*32767);
            y=Mathf.RoundToInt(q.y*32767);
            z=Mathf.RoundToInt(q.z*32767);
            w=Mathf.RoundToInt(q.w*32767);
        }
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
            sample.pelvisMm = new Millimetres(hips.localPosition);
            sample.centreMm = new Millimetres(BodyCentre());
            sample.leftShoulderMm = new Millimetres(limbs[0].upper.localPosition);
            sample.rightShoulderMm = new Millimetres(limbs[1].upper.localPosition);
            sample.leftElbowMm = new Millimetres(limbs[0].fore.localPosition);
            sample.rightElbowMm = new Millimetres(limbs[1].fore.localPosition);
            sample.leftFootQ = new SignedRotation(limbs[0].shoe.localRotation);
            sample.rightFootQ = new SignedRotation(limbs[1].shoe.localRotation);
            sample.leftWristQ = new SignedRotation(limbs[0].hand.localRotation);
            sample.rightWristQ = new SignedRotation(limbs[1].hand.localRotation);
        }
    }

    internal sealed partial class TrainingTrial
    {
        private readonly FootworkSample[] footwork = new FootworkSample[6 * 60];
        private int footworkCount, footworkTick;
        private float settleUntil;
        private MotionInput firstHalf;

        // The pose trace is sampled at 60 Hz. Preserve button edges and
        // steering for both physics steps, even for a one-tick space tap.
        private static int Buttons(MotionInput m) =>
            (m.Sprint?1:0) | (m.JumpDown?2:0) | (m.JumpUp?4:0) |
            (m.Pass?8:0) | (m.Held?16:0) | (m.RightClick?32:0);

        private void CaptureFootwork(MotionInput input)
        {
            if (Ball.FlightTime-Ball.LandTime <= 1.5f) return;
            if (Player.Speed>.01f || !Player.Grounded || Player.Charging || input.Move.sqrMagnitude>.001f ||
                input.Mouse.sqrMagnitude>.001f || input.Pass || input.RightClick)
                settleUntil=Clock+.48f;
            if (++footworkTick%2 != 0) { firstHalf = input; return; }
            if (Clock>settleUntil) return;
            ref var frame = ref footwork[footworkCount++ % footwork.Length];
            frame = new FootworkSample {
                clock=Clock, feet=Player.Feet, velocity=Player.Velocity, yaw=Player.Yaw,
                bodyYaw=bodyYaw, firstMove=firstHalf.Move, firstMouse=firstHalf.Mouse,
                firstButtons=Buttons(firstHalf), buttons=Buttons(input), mouse=input.Mouse,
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
