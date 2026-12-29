using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // The free arm leads high, then drives its elbow down and folds across
        // the stomach. Rotate the upper arm before the forearm so the hand
        // follows an arc. The two bone lengths stay fixed throughout the pull.
        private void GuideArm(bool hittingLeft,float age,float lead,float weight,float reach = 0,
            float toss = -1, float toStrike = 0,float release = 0)
        {
            if (weight <= 0) return;
            int index = hittingLeft ? 1 : 0;
            int side = index*2-1;
            var arm = limbs[index];
            float phase = age/lead;
            float draw = Mathf.SmoothStep(0,1,(phase-.18f)/.83f);
            float fold = Mathf.SmoothStep(0,1,(phase-.35f)/.78f);
            if (toss>=0)
            {
                // Keep indicating the ball while it rises. Begin the pull
                // before the hitting elbow opens, not in the final few ticks.
                draw = Mathf.Max(draw,Mathf.SmoothStep(0,.92f,(.295f-toStrike)/.28f));
                fold = Mathf.Max(fold,Mathf.SmoothStep(0,.79f,(.23f-toStrike)/.235f));
            }
            var rest = arm.upper.localPosition;
            var shoulder = Vector3.Lerp(rest,MoveShoulder(arm,side,.052f*(1-draw),.047f,.015f),weight);
            arm.shoulder.localPosition = shoulder;
            float aim = toss<0 ? 43+13*reach :
                9+43*Mathf.SmoothStep(0,1,toss/.65f)+7*reach;
            // Fold the guide hand against its own ribs before the striking
            // forearm passes in front. The fingers trail on the same side.
            float tuck = Mathf.SmoothStep(0,toss<0 ? .84f : 1,(age-.105f)/.153f);
            float angle = Mathf.Lerp(aim,-83-14*tuck,draw)*Mathf.Deg2Rad;
            var upper = new Vector3(side*(.12f+.10f*draw+.145f*tuck),Mathf.Sin(angle),Mathf.Cos(angle)-.115f*tuck).normalized;
            var lower = Vector3.Slerp(new Vector3(-side*.10f,.82f,.56f+(toss<0?0:.28f-.46f*toss)),
                new Vector3(-side*(.76f-.36f*tuck),-.025f-.33f*tuck,.65f+.16f*tuck),fold).normalized;
            // A missed toss is still falling in front of the server. Let the
            // guide forearm open to its own side rather than cradling it with
            // the returning strike arm. Keep both contact surfaces live.
            if (release>0)
                lower=Vector3.Slerp(lower,new Vector3(.13f*side,-.48f,.87f).normalized,release);
            var wrist = Vector3.Lerp(arm.hand.localPosition,shoulder+.315f*(upper+lower),weight);
            // The intended elbow plane comes from the complete two-link
            // pose. Projecting the upper arm against an interpolated wrist
            // can cross zero and flip the elbow while the hand still rises.
            var axis=(upper+lower).normalized;
            var plane=Vector3.ProjectOnPlane(upper,axis);
            var carried=Quaternion.FromToRotation(axis,wrist-shoulder)*plane;
            var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,carried,weight);
            var orientation = Quaternion.LookRotation(lower,Vector3.up)*Quaternion.Euler(4,0,-side*27);
            PlaceArm(arm,shoulder,elbow,wrist);
            arm.hand.SetLocalPositionAndRotation(wrist,Quaternion.Slerp(arm.hand.localRotation,orientation,weight));
            arm.grip.Pose(HandShape.Reach,weight);
            palmOffset[index] *= 1-weight;
        }

        // Palm targets are in the server's frame, independent of the tracking
        // camera. The rendered hand and the swept collision point are identical.
        internal void ServeMotion(float lift, float load, float age, float impact,
            bool under, bool floating, bool carrying, float planted, float airborne, PowerStroke stroke, float weight,
            float flight,float toss,float toStrike,float sinceRelease,float liftSpeed,bool standing,float reach,float advance)
        {
            // Ball.Step advances the toss in the tick that releases it. Pass
            // through the strike pose on that same clock, one tick before ETA.
            const float strikeAge = TrainingTrial.ServeLead - TrainingTrial.Dt;
            float release = carrying ? 0 : Mathf.SmoothStep(0,1,(load-.40f)/.60f);
            float swing = Mathf.SmoothStep(0,1,age/TrainingTrial.ServeLead);
            float follow = floating
                ? Mathf.SmoothStep(0,1,(impact >= 0 ? impact-.052f : age-strikeAge-.052f)/.235f)
                : Mathf.SmoothStep(0,1,(age-strikeAge)/.19f);
            float late = Mathf.SmoothStep(0,1,toss/.84f);
            float coil = load*(1-swing)*(under ? 1 : .54f+.46f*late);
            float draw = Mathf.Sin(Mathf.PI*flight)*(1-swing);
            if (under)
            {
                // Keep serve heading independent of the side-on stance. Transfer
                // the weight to the forward (left) foot as the hips unwind.
                float torsoYaw = 54+10*coil-29*swing-14*follow;
                trunk.localRotation *= Quaternion.Euler(4*coil*weight,torsoYaw*weight,0);
                UnderhandStance(planted,weight,toStrike,age,swing,follow);
            }
            else
            {
                float wind=floating && !standing ? .63f : 1;
                trunk.localRotation *= Quaternion.Euler((-(9+wind*(7*airborne+8*draw))*coil+13*airborne*follow+
                    59*reach*swing*(1-follow))*weight,
                    (wind*(20*coil+9*draw)-11*follow)*weight,-4*wind*draw*weight);
                if (standing) StandingTransfer(load,swing,follow,planted,weight,toStrike);
            }
            head.localPosition = trunk.localPosition+trunk.localRotation*Vector3.up*.533f+
                new Vector3(0,.185f,.058f);

            var left = new Vector3(under ? .24f : 0,
                (under ? 1.195f : 1.355f)-(1-lift)*(under ? .18f : .44f),.43f+.06f*lift);
            // A high approach toss turns the wrist farther than a short
            // underhand lift. Start opening during the lift, before release.
            float openToss=(under ? .14f : (standing ? .73f : 1)*Ramp(lift,.05f,.93f))*
                (1-Ramp(sinceRelease,.019f,.12f));
            left.y+=under ? .0015f : standing ? .0015f*openToss : -.0015f*openToss;
            // The palm still travels upwards after the ball leaves it.
            // Ease into the guide position without reversing at release.
            float brakeTime = under ? .057f : .074f;
            float coastUp = Mathf.Clamp01(sinceRelease/brakeTime);
            left.y += liftSpeed*brakeTime*coastUp*(1-.5f*coastUp);
            float retract = Mathf.SmoothStep(0,1,(age-.02f)/.225f);
            if (under)
            {
                // Lift with the palm, sweep out of the hitting lane, then let
                // the elbow settle behind the hand as weight goes forwards.
                left = Vector3.Lerp(left,new Vector3(-.25f,1.24f,.49f),release);
                left = Vector3.Lerp(left,new Vector3(-.35f,.98f,.29f),retract);
            }
            var tossPalm = Quaternion.Slerp(Quaternion.Euler(-9,12,173),Quaternion.Euler(-22,7,88),release);
            if (under || release < 1)
                // The elbow follows the lifting palm from the outside.
                // A backward pole becomes anti-parallel to the arm as the
                // hand rises past the face and flips it across the head.
                ServeArm(0,left,Quaternion.Slerp(tossPalm,Quaternion.Euler(36,9,57),retract),
                    under ? new Vector3(-.67f,-.65f,-1) : new Vector3(-1,-.93f,.09f),
                    HandShape.Toss,openToss,weight);
            if (!under) GuideArm(false,age,TrainingTrial.ServeLead,release*weight,draw,toss,toStrike,
                impact<0 ? Ramp(age-strikeAge,.086f,.304f) : 0);
            float snap = floating ? 0 : Mathf.SmoothStep(0,1,(age-.139f)/.088f);
            if (stroke.Active)
            {
                FinishPower(stroke,impact,standing ? (float?)snap : null);
                return;
            }

            Vector3 right;
            if (under)
            {
                // A straight-arm sweep from the right hip, through the bottom
                // of the arc, then up the serving lane as the shoulder opens.
                // Match the angular velocity across contact. The outgoing
                // cubic eases to rest only at the far end of the swing.
                float phase = Mathf.Clamp01(age/strikeAge);
                // Carry the last third of the backswing through the toss.
                // Match angular velocity at the bottom of the pendulum,
                // then coast into recovery without a second held pose.
                float backswing=.61f*load+.39f*Ramp(toss,0,.77f);
                const float finish=52;
                float tail = Mathf.Clamp01((age-strikeAge)/(5*finish*strikeAge/102));
                float theta = Mathf.Lerp(1,-46,backswing) + 102*phase*phase*(2-phase) + finish*(1-Mathf.Pow(1-tail,5));
                // Travel with the ball. Hip rotation already brings the
                // shoulder forward, so do not pull the fist across the navel.
                float yaw = Mathf.Lerp(-24,4,swing)-5*Ramp(age-strikeAge,0,.24f);
                var plane = Quaternion.Euler(-theta,yaw,0);
                var outside = hips.localRotation*Vector3.right;
                float open = .271f*(1-Ramp(phase,.57f,1));
                var direction = (plane*Vector3.down+outside*open).normalized;
                var anchor = trunk.localPosition+trunk.localRotation*new Vector3(.201f,.483f,0);
                right = anchor+direction*.697f;
                // Meet the ball with the heel of the closed hand. In this
                // rig -Y is the palm, the opposite side is the knuckles.
                var rotation = Quaternion.LookRotation(direction,plane*Vector3.right)*Quaternion.Euler(0,0,-90);
                // Carry the hinge plane through the bottom of the pendulum.
                // A fixed downwards pole flips as the arm passes vertical.
                ServeArm(1,right,rotation,plane*Vector3.back,HandShape.Dig,0,weight);
                return;
            }

            // Draw the elbow back, lead the hand past the ear, then accelerate
            // the wrist. Float contact keeps a firm flat hand before recovery.
            // Shorten the layback of a hurried jump serve. The elbow
            // rejoins the normal path before the hand accelerates past it.
            float shortDraw=Mathf.InverseLerp(.010f,.050f,advance)*Ramp(age,.119f,.028f);
            float lead = Mathf.SmoothStep(0,1,age/.079f)*(1-.94f*shortDraw);
            const float whipTime = strikeAge-.024f;
            float u = Mathf.Clamp01((age-.024f)/whipTime);
            // The last part of the whip passes the ball at speed. Its final
            // tangent continues into the sweep, even if the player misses.
            // A power serve from a short approach has less running speed
            // to carry into the ball. Keep the elbow leading longer so the
            // forearm delivers its speed at contact, not on the draw.
            float endSlope = !floating && !standing ? 2.93f : 2.54f;
            float whip = Mathf.Pow(u,endSlope);
            // A single progression from the loaded links to the contact.
            // Two overlapping eases would spend the peak hand speed early.
            right = new Vector3(.026f,2.087f-(standing || root.position.y<=0 ? 0 : extraLift*.51f),.322f);
            right+=reach*new Vector3(0,-.34f,1);
            float elapsed = Mathf.Max(0,age-strikeAge);
            var tangent = new Vector3(-.31f,.042f,.70f)*(endSlope/whipTime);
            // A float brakes the hand promptly and holds the flat wrist.
            // A normal overhand stroke keeps travelling forward and down.
            float coast = floating ? .080f : .19f;
            float decay = Mathf.Clamp01(1-elapsed/coast);
            var strike = Quaternion.Euler(-93+snap*69,-5,-6);
            var turn = Quaternion.Slerp(strike,Quaternion.Euler(29,-15,-35),follow);
            if (floating)
            {
                // Preserve the short, firm float contact. The upper arm
                // lowers first, with the wrist and the elbow trailing it.
                float travel = 1-Mathf.Pow(decay,5);
                right += (tangent*(coast/5f)-Vector3.up*(.10f*travel))*travel;
                if (elapsed>.029f)
                {
                    float lower=Ramp(elapsed,.029f,.472f);
                    float fold=Ramp(elapsed,.141f,.488f);
                    turn=Quaternion.Slerp(strike,Quaternion.Euler(20,-15,-44),Ramp(elapsed,.042f,.473f));
                    // Work around the serving shoulder, including its translation
                    // as the jumper lands. Blend direction and length separately
                    // so the wrist never cuts a chord back through the chest.
                    var socket=trunk.localPosition+trunk.localRotation*new Vector3(.181f,.546f,.041f*right.z);
                    var arm=right-socket-strike*Vector3.forward*.065f;
                    var ready=new Vector3(-.01f,-.399f,.307f);
                    var span=Vector3.Slerp(arm,ready,lower).normalized*Mathf.Lerp(arm.magnitude,ready.magnitude,fold);
                    right=socket+trunk.localRotation*new Vector3(.02f,-.063f,0)*lower+span+turn*Vector3.forward*.065f;
                }
            }
            else
            {
                right=Vector3.Lerp(right,new Vector3(-.10f,1.12f,.425f),follow);
                right += tangent * (elapsed*decay*decay);
            }
            var pole = Vector3.Lerp(new Vector3(1,-.4f,-.18f),new Vector3(1,.72f,.24f),load);
            pole = Vector3.Lerp(pole,new Vector3(.26f,.6f,.9f),lead);
            pole = Vector3.Lerp(pole,new Vector3(1,-.27f,-.25f),whip);
            if (floating)
                pole=Vector3.Slerp(pole,new Vector3(.23f,-1,.08f),Ramp(elapsed,.037f,.409f));
            // Keep the striking arm low during the chase. The elbow rises
            // on the closing step, with the hand lagging the shoulder.
            float gather=.16f*load+.20f*late+.64f*Mathf.SmoothStep(0,1,(.91f-toStrike)/.665f);
            var shape = floating ? HandShape.Float : standing ? HandShape.OverServe : HandShape.Spike;
            ServeArm(1,right,turn,pole,shape,snap,weight,gather,lead,whip);
            if (!standing)
            {
                // After releasing the toss use both arms to load the last
                // step. A jump float keeps a shorter pull and the guide hand
                // higher. The power serve opens the chest for a deeper draw.
                float pull=Ramp(toStrike,1.027f,.685f)*Ramp(sinceRelease,.087f,.36f);
                // Reverse the draw on the braking foot. By the time the
                // knees extend, both hands are already sweeping forward.
                float up=Ramp(toStrike,.619f,.245f);
                float transfer=pull*Ramp(toStrike,.19f,.348f)*weight*(1-Ramp(age,0,.091f));
                float counter=Mathf.Lerp(floating ? -39 : -68,124,up);
                float indication=counter+(floating ? 28 : 9)*(1-up);
                CounterSwing(0,indication,20,11,transfer,.242f);
                CounterSwing(1,counter,17,11,transfer,.235f);
            }
        }

        private readonly Vector3[] lastPlant = new Vector3[2];
        private readonly Quaternion[] lastSole = new Quaternion[2];
        private bool servicePlanted;
        private readonly Support.Side[] returnArms = new Support.Side[2];
        private float lastServiceLanding;
        internal void ResetServiceSteps()
        {
            servicePlanted=false;
            lastServiceLanding=-1;
            ServeVelocity=serveDrift=serveStepSpeed[0]=serveStepSpeed[1]=Vector3.zero;
            serveArrivalSpeed=0;
            serveGap[0]=serveGap[1]=serveGapSpeed[0]=serveGapSpeed[1]=0;
        }

        // The player may release forward while running back into court.
        // Let the base arm swing trail the change of pace for a few ticks.
        // This precedes the follow-through overlay and never runs on a miss.
        private void SettleServiceRun(float landed)
        {
            float dt=landed-lastServiceLanding;
            bool first=lastServiceLanding<0 || dt<0;
            float socket=first ? 1 : 1-Mathf.Exp(-dt/.017f);
            float swing=first ? 1 : 1-Mathf.Exp(-dt/.032f);
            for (int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var old=returnArms[i];
                var current=new Support.Side {
                    shoulder=arm.upper.localPosition-trunk.localPosition,
                    upper=arm.fore.localPosition-arm.upper.localPosition,
                    fore=arm.hand.localPosition-arm.fore.localPosition,
                    hand=arm.hand.localRotation
                };
                if (!first)
                {
                    current.shoulder=Vector3.Lerp(old.shoulder,current.shoulder,socket);
                    current.upper=Vector3.Slerp(old.upper,current.upper,swing);
                    current.fore=Vector3.Slerp(old.fore,current.fore,swing);
                    current.hand=Quaternion.Slerp(old.hand,current.hand,swing);
                }
                // Drawing another view of the same tick must not advance it.
                if (first || dt>0) returnArms[i]=current;
                else current=old;
                var shoulder=trunk.localPosition+current.shoulder;
                var elbow=shoulder+current.upper;
                var wrist=elbow+current.fore;
                arm.shoulder.localPosition=shoulder;
                PlaceArm(arm,shoulder,elbow,wrist);
                arm.hand.SetLocalPositionAndRotation(wrist,current.hand);
            }
            lastServiceLanding=landed;
        }

        // Start from the actual last stride, which may be either foot. Fold
        // the heels around the hips with a short lag on the hitting side.
        internal void ServiceSteps(float phase,bool grounded,float landed,bool floating,bool served)
        {
            if (landed<0) lastServiceLanding=-1;
            else if (grounded && served) SettleServiceRun(landed);
            if (grounded && landed < 0)
            {
                for (int i=0;i<2;i++)
                {
                    lastPlant[i] = limbs[i].shoe.localPosition;
                    lastSole[i] = limbs[i].shoe.localRotation;
                }
                servicePlanted = true;
                return;
            }
            if (landed >= .16f) return;
            for (int i=0;i<2;i++)
            {
                var leg = limbs[i];
                int side = i*2-1;
                var hip = leg.thigh.localPosition;
                var landing = new Vector3(side*.182f,0,side*.026f);
                Vector3 foot;
                Quaternion turn;
                if (grounded)
                {
                    float blend = Mathf.SmoothStep(0,1,landed/.16f);
                    foot = Vector3.Lerp(landing,leg.shoe.localPosition,blend);
                    turn = Quaternion.Slerp(Quaternion.Euler(0,side*9,0),leg.shoe.localRotation,blend);
                }
                else
                {
                    float drive = Mathf.SmoothStep(0,1,phase/.22f);
                    // The heels finish drawing back before the shoulder
                    // uncoils. Bring the knees through as the chest turns.
                    // A float stays more compact than a topspin serve.
                    float lag=phase-side*.016f;
                    float wind=floating ? .49f : 1;
                    float flex = Ramp(lag,.008f,.34f)*Ramp(lag,.843f,.352f);
                    float kick = Ramp(lag,.287f,.68f);
                    float reach = Mathf.SmoothStep(0,1,(phase-.77f)/.23f);
                    float sweep=(.267f+side*.044f)*wind*flex;
                    var offset = new Vector3(side*.068f,-.837f+(.032f+(.099f+side*.019f)*wind)*flex,
                        -.074f-sweep+(.105f+.102f*wind)*kick);
                    var target = hip+Vector3.ClampMagnitude(offset,.849f)-Vector3.up*.097f;
                    foot = Vector3.Lerp(servicePlanted ? lastPlant[i] : landing,target,drive);
                    foot = Vector3.Lerp(foot,landing,reach);
                    var ready = Quaternion.Euler(0,side*9,0);
                    turn = Quaternion.Slerp(servicePlanted ? lastSole[i] : ready,
                        Quaternion.Euler((19+(11+17*wind)*flex)*(1-reach),side*8,0),drive);
                }
                var axis = foot + Vector3.up*.097f - hip;
                var bend = Vector3.ProjectOnPlane(new Vector3(.17f*side,0,1),axis).normalized;
                var knee = hip+.5f*axis+bend*Mathf.Sqrt(Mathf.Max(.0002f,.427f*.427f-.25f*axis.sqrMagnitude));
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,hip+axis);
                leg.shoe.SetLocalPositionAndRotation(foot,turn);
            }
        }

        private void ServeArm(int index, Vector3 palm, Quaternion rotation, Vector3 pole, HandShape shape,
            float pulse,float weight,float gather=-1,float lead=0,float whip=1)
        {
            var limb = limbs[index];
            int side = index*2-1;
            float lift = Mathf.InverseLerp(1.35f,2.02f,palm.y);
            if (gather>=0) lift*=Mathf.SmoothStep(0,1,gather);
            bool pendulum = index == 1 && shape == HandShape.Dig;
            var rest=limb.upper.localPosition;
            var shoulder = pendulum ? MoveShoulder(limb,side,0,0,0) :
                MoveShoulder(limb,side,.063f*lift,.041f*palm.z,.02f*lift);
            // On a missed serve the running shoulder is already moving.
            // Return to that socket with the arm instead of dropping its
            // stride offset on the first frame after the overlay ends.
            if (weight<1) limb.shoulder.localPosition=shoulder=Vector3.Lerp(rest,shoulder,weight);
            if (gather>=0)
            {
                // Wind the two links, not the wrist. The elbow opens out
                // behind the shirt, then leads the palm up past the ear.
                float carry = 1-whip;
                float wind = Mathf.SmoothStep(0,1,gather);
                var upper = Vector3.Slerp(new Vector3(.18f,-.98f,.13f),
                    new Vector3(.76f,.47f+.14f*lead,-.60f),wind).normalized;
                var fore = Quaternion.Euler(-Mathf.Lerp(13,112+24*lead,wind),
                    Mathf.Lerp(0,21,wind),Mathf.Lerp(-46,-14,wind));
                var carried = shoulder+upper*.315f+fore*Vector3.forward*.378f;
                pole = Vector3.Slerp(pole,upper,carry);
                palm = Vector3.Lerp(palm,carried,carry);
                palm.y+=.049f*Mathf.Sin(whip*Mathf.PI);
                rotation = Quaternion.Slerp(rotation,fore,carry);
            }
            rotation = Quaternion.Slerp(limb.hand.localRotation,rotation,weight);
            palm = Vector3.Lerp(limb.hand.localPosition,palm,weight);
            var offset = rotation*Vector3.forward*(.065f*weight);
            var wrist = shoulder+Vector3.ClampMagnitude(palm-offset-shoulder,.657f);
            if (gather>=0)
            {
                // Carry the last centimetres through the shoulder. Avoid
                // hitting the straight-elbow singularity in one sample.
                Vector3 extension=palm-offset-shoulder;
                float end=Mathf.Max(0,extension.magnitude-.550f);
                float extra=end-.077f*(1-Mathf.Exp(-end/.077f));
                // Let the clavicle give progressively. Clipping the reach
                // at a fixed arm length used to arrest the elbow in a
                // single tick when a swing missed the descending toss.
                float late=Mathf.Max(0,extra-.018f);
                float slide=extra-late+.018f*(1-Mathf.Exp(-late/.018f));
                limb.shoulder.localPosition=shoulder+=slide*extension.normalized;
                wrist=palm-offset-(extra-slide)*extension.normalized;
            }
            var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,pole,weight);
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.SetLocalPositionAndRotation(wrist,rotation);
            limb.grip.Pose(shape,weight,pulse);
            palmOffset[index] = root.TransformDirection(offset);
        }
    }
}
