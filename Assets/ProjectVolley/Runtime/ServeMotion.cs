using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Palm targets are in the server's frame, independent of the tracking
        // camera. The rendered hand and the swept collision point are identical.
        internal void ServeMotion(float lift, float load, float age, float impact,
            bool under, bool floating, bool carrying, float planted, float airborne, PowerStroke stroke)
        {
            // Ball.Step advances the toss in the tick that releases it. Pass
            // through the strike pose on that same clock, one tick before ETA.
            const float strikeAge = TrainingTrial.ServeLead - TrainingTrial.Dt;
            float release = carrying ? 0 : Mathf.SmoothStep(0,1,(load-.40f)/.60f);
            float swing = Mathf.SmoothStep(0,1,age/TrainingTrial.ServeLead);
            float follow = floating
                ? Mathf.SmoothStep(0,1,(impact >= 0 ? impact-.115f : age-.245f)/.16f)
                : Mathf.SmoothStep(0,1,(age-strikeAge)/.19f);
            float coil = load*(1-swing);
            if (under)
            {
                // Keep serve heading independent of the side-on stance. Transfer
                // the weight to the forward (left) foot as the hips unwind.
                float torsoYaw = 54+10*coil-29*swing-14*follow;
                trunk.localRotation *= Quaternion.Euler(4*coil,torsoYaw,0);
                UnderhandStance(planted,swing,follow);
            }
            else
            {
                trunk.localRotation *= Quaternion.Euler(-(9+15*airborne)*coil+13*airborne*follow,
                    20*coil-11*follow,0);
                if (airborne > 0) AttackLegs(.23f*airborne,age,airborne,false);
            }
            head.localPosition = trunk.localPosition+trunk.localRotation*Vector3.up*.533f+
                new Vector3(0,.185f,.058f);

            var left = new Vector3(under ? .24f : 0,1.015f+lift*(under ? .18f : .34f),.43f+.06f*lift);
            Vector3 guide = under ? new Vector3(-.30f,1.2f,.42f) : new Vector3(-.18f,1.82f,.47f);
            left = Vector3.Lerp(left,guide,release);
            left = Vector3.Lerp(left,new Vector3(-.32f,.98f,.23f),swing);
            ServeArm(0,left,Quaternion.Slerp(Quaternion.Euler(-9,12,173),Quaternion.Euler(-44,7,68),release),
                Vector3.left+Vector3.down,HandShape.Toss,0);
            if (stroke.Active)
            {
                FinishPower(stroke,impact);
                return;
            }

            var right = new Vector3(.26f,1.13f,.34f);
            Quaternion ready = Quaternion.Euler(-28,-7,-41);
            if (under)
            {
                // A straight-arm sweep from the right hip, through the bottom
                // of the arc and across to the left after striking the ball.
                // Match the angular velocity across contact. The outgoing
                // cubic eases to rest only at the far end of the swing.
                float phase = Mathf.Clamp01(age/strikeAge);
                float tail = Mathf.Clamp01((age-strikeAge)/(3*29*strikeAge/102));
                float theta = -46 + 102*phase*phase*(2-phase) + 29*(1-Mathf.Pow(1-tail,3));
                float yaw = Mathf.Lerp(-47,4,swing)-37*follow;
                var direction = Quaternion.Euler(-theta,yaw,0)*Vector3.down;
                var anchor = trunk.localPosition+trunk.localRotation*new Vector3(.201f,.483f,0);
                right = Vector3.Lerp(new Vector3(.41f,1.10f,-.04f),anchor+direction*.706f,load);
                var rotation = Quaternion.Slerp(ready,Quaternion.LookRotation(direction,Vector3.right)*
                    Quaternion.Euler(0,0,90),load);
                ServeArm(1,right,rotation,Vector3.right+Vector3.down,HandShape.Dig,0);
                return;
            }

            // Draw the elbow back, lead the hand past the ear, then accelerate
            // the wrist. Float contact keeps a firm flat hand before recovery.
            float lead = Mathf.SmoothStep(0,1,age/.082f);
            const float whipTime = strikeAge-.073f;
            float u = Mathf.Clamp01((age-.073f)/whipTime);
            // The last part of the whip passes the ball at speed. Its final
            // tangent continues into the sweep, even if the player misses.
            const float endSlope = .83f;
            float whip = u*u*((3-endSlope)+(endSlope-2)*u);
            var wound = Vector3.Lerp(new Vector3(.205f,1.75f,-.25f),new Vector3(.165f,1.67f,-.31f),lead);
            right = Vector3.Lerp(right,wound,load);
            var contact = new Vector3(.026f,2.05f,.322f);
            right = Vector3.Lerp(right,contact,whip);
            // The wrist clears the crown instead of cutting through the head.
            right.y += .185f * Mathf.Sin(whip*Mathf.PI);
            float elapsed = Mathf.Max(0,age-strikeAge);
            var tangent = (contact-wound-Vector3.up*(.185f*Mathf.PI))*(endSlope/whipTime);
            // A float brakes the hand promptly and holds the flat wrist.
            // A normal overhand stroke keeps travelling forward and down.
            float coast = floating ? .016f : .19f;
            float decay = Mathf.Clamp01(1-elapsed/coast);
            right = Vector3.Lerp(right,new Vector3(floating ? .16f : -.10f,1.12f,.425f),follow);
            right += tangent * (floating ? .5f*coast*(1-decay*decay)*(1-follow) : elapsed*decay*decay);
            float snap = floating ? 0 : Mathf.SmoothStep(0,1,(age-.139f)/.088f);
            var windup = Quaternion.Euler(-109-35*lead,18,-24);
            var strike = Quaternion.Euler(-83+snap*59,-5,-6);
            var turn = Quaternion.Slerp(Quaternion.Slerp(ready,windup,load),strike,whip);
            turn = Quaternion.Slerp(turn,Quaternion.Euler(29,-15,-35),follow);
            var pole = Vector3.Lerp(new Vector3(1,-.4f,-.18f),new Vector3(1,.72f,.24f),load);
            pole = Vector3.Lerp(pole,new Vector3(.26f,.6f,.9f),lead);
            pole = Vector3.Lerp(pole,new Vector3(1,-.27f,-.25f),whip);
            ServeArm(1,right,turn,pole,floating ? HandShape.Float : HandShape.Spike,snap);
        }

        private void UnderhandStance(float weight, float swing, float follow)
        {
            if (weight <= 0) return;
            hips.localRotation *= Quaternion.Euler(0,(52-21*swing-9*follow)*weight,0);
            hips.localPosition += Vector3.forward*((-.035f+.084f*swing)*weight);
            trunk.localPosition = hips.localPosition;
            for (int i=0; i<2; i++)
            {
                var leg = limbs[i];
                int side = i*2-1;
                var hip = hips.localPosition+hips.localRotation*new Vector3(side*.094f,0,0);
                var foot = Vector3.Lerp(leg.shoe.localPosition,new Vector3(side*.13f,0,-side*.22f),weight);
                var ankle = foot+Vector3.up*.097f;
                var axis = ankle-hip;
                var bend = Vector3.ProjectOnPlane(hips.localRotation*new Vector3(side*.2f,0,1),axis).normalized;
                var knee = hip+axis*.5f+bend*Mathf.Sqrt(Mathf.Max(.0001f,.427f*.427f-.25f*axis.sqrMagnitude));
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,ankle);
                leg.shoe.localPosition = foot;
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,Quaternion.Euler(0,42+side*18,0),weight);
            }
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
