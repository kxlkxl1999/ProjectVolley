using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Palm targets are in the server's frame, independent of the tracking
        // camera. The rendered hand and the swept collision point are identical.
        internal void ServeMotion(float lift, float load, float age, float impact,
            bool under, bool floating, bool carrying)
        {
            float release = carrying ? 0 : Mathf.SmoothStep(0,1,(load-.40f)/.60f);
            float swing = Mathf.SmoothStep(0,1,age/.16f);
            float follow = floating
                ? Mathf.SmoothStep(0,1,(impact >= 0 ? impact-.115f : age-.245f)/.16f)
                : Mathf.SmoothStep(0,1,(age-.171f)/.19f);
            float coil = load*(1-swing);
            trunk.localRotation *= Quaternion.Euler(under ? 4*coil : -9*coil,
                (under ? 9 : 20)*coil-11*follow,0);
            head.localPosition = trunk.localPosition+trunk.localRotation*Vector3.up*.533f+
                new Vector3(0,.185f,.058f);

            var left = new Vector3(0,1.015f+lift*(under ? .18f : .34f),.43f+.06f*lift);
            Vector3 guide = under ? new Vector3(-.30f,1.2f,.42f) : new Vector3(-.18f,1.82f,.47f);
            left = Vector3.Lerp(left,guide,release);
            left = Vector3.Lerp(left,new Vector3(-.32f,.98f,.23f),swing);
            ServeArm(0,left,Quaternion.Slerp(Quaternion.Euler(-9,12,173),Quaternion.Euler(-44,7,68),release),
                Vector3.left+Vector3.down,HandShape.Toss,0);

            var right = new Vector3(.26f,1.13f,.34f);
            Quaternion ready = Quaternion.Euler(-28,-7,-41);
            if (under)
            {
                // The hitting arm swings as a pendulum from behind the hip.
                float theta = Mathf.Lerp(-42,52,swing)+37*follow;
                Vector3 arc = Quaternion.Euler(-theta,0,0)*Vector3.down;
                var anchor = trunk.localPosition+trunk.localRotation*new Vector3(.201f,.483f,0);
                var direction = (arc + Vector3.right*Mathf.Lerp(.18f,-.244f,swing)).normalized;
                right = Vector3.Lerp(right,anchor+direction*.716f,load);
                var rotation = Quaternion.Slerp(ready,Quaternion.LookRotation(direction,Vector3.right)*
                    Quaternion.Euler(0,0,90),load);
                ServeArm(1,right,rotation,Vector3.right+Vector3.down,HandShape.Dig,0);
                return;
            }

            // Draw the elbow back, lead the hand past the ear, then accelerate
            // the wrist. Float contact keeps a firm flat hand before recovery.
            float lead = Mathf.SmoothStep(0,1,age/.096f);
            float whip = Mathf.SmoothStep(0,1,(age-.073f)/.081f);
            var wound = Vector3.Lerp(new Vector3(.23f,1.73f,-.205f),new Vector3(.245f,1.93f,-.11f),lead);
            right = Vector3.Lerp(right,wound,load);
            right = Vector3.Lerp(right,new Vector3(.026f,2.05f,.322f),whip);
            right = Vector3.Lerp(right,new Vector3(floating ? .16f : -.10f,1.12f,.425f),follow);
            float snap = floating ? 0 : Mathf.SmoothStep(0,1,(age-.139f)/.088f);
            var windup = Quaternion.Euler(-109,34,-24);
            var strike = Quaternion.Euler(-83+snap*59,-5,-6);
            var turn = Quaternion.Slerp(Quaternion.Slerp(ready,windup,load),strike,whip);
            turn = Quaternion.Slerp(turn,Quaternion.Euler(29,-15,-35),follow);
            var pole = Vector3.Lerp(new Vector3(1,-.4f,-.18f),new Vector3(.74f,.23f,-1),lead);
            ServeArm(1,right,turn,pole,floating ? HandShape.Float : HandShape.Spike,snap);
        }

        private void ServeArm(int index, Vector3 palm, Quaternion rotation, Vector3 pole, HandShape shape,float pulse)
        {
            var limb = limbs[index];
            int side = index*2-1;
            float lift = Mathf.InverseLerp(1.35f,2.02f,palm.y);
            var shoulder = MoveShoulder(limb,side,.063f*lift,.041f*palm.z,.02f*lift);
            var offset = rotation*Vector3.forward*.065f;
            var wrist = shoulder+Vector3.ClampMagnitude(palm-offset-shoulder,.657f);
            var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,pole,1);
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.SetLocalPositionAndRotation(wrist,rotation);
            limb.grip.Pose(shape,1,pulse);
            palmOffset[index] = root.TransformDirection(offset);
        }
    }
}
