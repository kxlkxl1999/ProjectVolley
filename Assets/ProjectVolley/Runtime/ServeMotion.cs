using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // The free arm leads high, then drives its elbow down and folds across
        // the stomach. Rotate the upper arm before the forearm so the hand
        // follows an arc. The two bone lengths stay fixed throughout the pull.
        private void GuideArm(bool hittingLeft,float age,float lead,float weight)
        {
            if (weight <= 0) return;
            int index = hittingLeft ? 1 : 0;
            int side = index*2-1;
            var arm = limbs[index];
            float phase = age/lead;
            float draw = Mathf.SmoothStep(0,1,(phase-.18f)/.83f);
            float fold = Mathf.SmoothStep(0,1,(phase-.35f)/.78f);
            var rest = arm.upper.localPosition;
            var shoulder = Vector3.Lerp(rest,MoveShoulder(arm,side,.052f*(1-draw),.047f,.015f),weight);
            arm.shoulder.localPosition = shoulder;
            float angle = Mathf.Lerp(43,-83,draw)*Mathf.Deg2Rad;
            var upper = new Vector3(side*(.12f+.10f*draw),Mathf.Sin(angle),Mathf.Cos(angle)).normalized;
            var lower = Vector3.Slerp(new Vector3(-side*.10f,.82f,.56f),
                new Vector3(-side*.76f,-.025f,.65f),fold).normalized;
            var wrist = Vector3.Lerp(arm.hand.localPosition,shoulder+.315f*(upper+lower),weight);
            var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,upper,weight);
            var orientation = Quaternion.LookRotation(lower,Vector3.up)*Quaternion.Euler(4,0,-side*27);
            PlaceArm(arm,shoulder,elbow,wrist);
            arm.hand.SetLocalPositionAndRotation(wrist,Quaternion.Slerp(arm.hand.localRotation,orientation,weight));
            arm.grip.Pose(HandShape.Reach,weight);
            palmOffset[index] *= 1-weight;
        }

        // Palm targets are in the server's frame, independent of the tracking
        // camera. The rendered hand and the swept collision point are identical.
        internal void ServeMotion(float lift, float load, float age, float impact,
            bool under, bool floating, bool carrying, float planted, float airborne, PowerStroke stroke, float weight)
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
                trunk.localRotation *= Quaternion.Euler(4*coil*weight,torsoYaw*weight,0);
                UnderhandStance(planted*weight,swing,follow);
            }
            else
            {
                trunk.localRotation *= Quaternion.Euler((-(9+15*airborne)*coil+13*airborne*follow)*weight,
                    (20*coil-11*follow)*weight,0);
                if (airborne > 0) AttackLegs(.23f*airborne,age,airborne,false);
            }
            head.localPosition = trunk.localPosition+trunk.localRotation*Vector3.up*.533f+
                new Vector3(0,.185f,.058f);

            var left = new Vector3(under ? .24f : 0,1.015f+lift*(under ? .18f : .34f),.43f+.06f*lift);
            float retract = Mathf.SmoothStep(0,1,(age-.02f)/.225f);
            if (under)
            {
                // Lift with the palm, sweep out of the hitting lane, then let
                // the elbow settle behind the hand as weight goes forwards.
                left = Vector3.Lerp(left,new Vector3(-.25f,1.24f,.49f),release);
                left.y += .075f*Mathf.Sin(release*Mathf.PI);
                left = Vector3.Lerp(left,new Vector3(-.35f,.98f,.29f),retract);
            }
            var toss = Quaternion.Slerp(Quaternion.Euler(-9,12,173),Quaternion.Euler(-22,7,88),release);
            if (under || release < 1)
                ServeArm(0,left,Quaternion.Slerp(toss,Quaternion.Euler(36,9,57),retract),
                    new Vector3(-.67f,-.65f,-1),HandShape.Toss,0,weight);
            if (!under) GuideArm(false,age,TrainingTrial.ServeLead,release*weight);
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
                float theta = Mathf.Lerp(1,-46,load) + 102*phase*phase*(2-phase) + 29*(1-Mathf.Pow(1-tail,3));
                float yaw = Mathf.Lerp(-24,4,swing)-37*follow;
                var plane = Quaternion.Euler(-theta,yaw,0);
                var direction = plane*Vector3.down;
                var anchor = trunk.localPosition+trunk.localRotation*new Vector3(.201f,.483f,0);
                right = anchor+direction*.692f;
                var rotation = Quaternion.LookRotation(direction,plane*Vector3.right)*Quaternion.Euler(0,0,90);
                // Carry the hinge plane through the bottom of the pendulum.
                // A fixed downwards pole flips as the arm passes vertical.
                ServeArm(1,right,rotation,plane*Vector3.back,HandShape.Dig,0,weight);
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
            ServeArm(1,right,turn,pole,floating ? HandShape.Float : HandShape.Spike,snap,weight);
        }

        private void UnderhandStance(float weight, float swing, float follow)
        {
            if (weight <= 0) return;
            hips.localRotation *= Quaternion.Euler(0,(52-21*swing-9*follow)*weight,0);
            hips.localPosition += Vector3.forward*((-.035f+.084f*swing+.03f*follow)*weight);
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

        private void ServeArm(int index, Vector3 palm, Quaternion rotation, Vector3 pole, HandShape shape,float pulse,float weight)
        {
            var limb = limbs[index];
            int side = index*2-1;
            float lift = Mathf.InverseLerp(1.35f,2.02f,palm.y);
            var shoulder = MoveShoulder(limb,side,.063f*lift*weight,.041f*palm.z*weight,.02f*lift*weight);
            rotation = Quaternion.Slerp(limb.hand.localRotation,rotation,weight);
            palm = Vector3.Lerp(limb.hand.localPosition,palm,weight);
            var offset = rotation*Vector3.forward*(.065f*weight);
            var wrist = shoulder+Vector3.ClampMagnitude(palm-offset-shoulder,.657f);
            var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,pole,weight);
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.SetLocalPositionAndRotation(wrist,rotation);
            limb.grip.Pose(shape,weight,pulse);
            palmOffset[index] = root.TransformDirection(offset);
        }
    }
}
