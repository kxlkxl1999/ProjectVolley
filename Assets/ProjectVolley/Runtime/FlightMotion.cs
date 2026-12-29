using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        internal int PoseStep => poseStep;
        internal float ForecastLift => Mathf.Sqrt(19.62f*Mathf.Max(.1f,
            profile.JumpRise(profile.fullSeconds,Mathf.InverseLerp(1.5f,Mathf.Min(profile.sprintSpeed,4.6f),
                Mathf.Max(Player.Speed,IsAttack ? approachPeak : 0)))));
        // Remaining support samples before the planned toe-off.
        internal int GatherTicks => IsAttack && plantTicks>0 ? plantTicks-1 :
            ServeJump && !WaitingServe && !Report.jumpLanded ? Mathf.RoundToInt(PlantETA/Dt) : int.MaxValue;

        // Anticipate only the crouch. A real command starts the extension
        // from the current posture. Never accelerate upwards just because a
        // ball is nearby, nor tack a second push onto a mistimed first one.
        internal const int ExtensionTicks = 12;
        internal const int NetRelease = 39 + ExtensionTicks;
        internal float ServeCommandLead => jumpLead+ExtensionTicks*Dt;
    }

    public sealed partial class AthleteView
    {
        // Save the actual final support pose, including the selected leg in
        // a moving approach. No camera or interpolation tick owns this state.
        private sealed class Support
        {
            internal Vector3 centre, pelvis, origin, headFromCollar;
            internal Quaternion facing;
            internal Quaternion trunk, hips;
            internal struct Side
            {
                internal Vector3 foot, shoulder, upper, fore, pad, priorUpper, priorFore;
                internal Quaternion sole, hand;
                internal float opening, priorOpening;
            }
            internal readonly Side[] links = new Side[2];

            internal void Read(AthleteView body,bool advance=false)
            {
                origin=body.root.position;
                facing=body.root.rotation;
                pelvis = body.hips.localPosition;
                centre = body.root.TransformDirection(body.BodyCentre());
                trunk = body.trunk.localRotation;
                headFromCollar=body.head.localPosition-pelvis-trunk*(Vector3.up*.533f);
                hips = body.hips.localRotation;
                for (int i=0;i<2;i++)
                {
                    var l=body.limbs[i];
                    var before=links[i];
                    links[i]=new Side {
                        foot=l.shoe.localPosition, sole=l.shoe.localRotation,
                        shoulder=l.upper.localPosition-pelvis,
                        upper=l.fore.localPosition-l.upper.localPosition,
                        fore=l.hand.localPosition-l.fore.localPosition,
                        priorUpper=advance ? before.upper : before.priorUpper,
                        priorFore=advance ? before.fore : before.priorFore,
                        opening=KneeOpening(l.shoe.localPosition+l.shoe.localRotation*Vector3.up*.097f-
                            l.thigh.localPosition),
                        priorOpening=advance ? before.opening : before.priorOpening,
                        hand=l.hand.localRotation, pad=body.root.InverseTransformDirection(body.palmOffset[i])
                    };
                }
            }
        }

        private readonly Support launchPose = new Support(), preload = new Support();
        private Support descentPose = new Support(), priorDescent = new Support();
        private int descentStamp;
        private bool lowerBlock, lowerSet;
        private const float BlockReturn=.35f;
        private bool haveSupport, haveDescent;

        private Vector3 stepBrake;
        private float loadVelocity;
        private int pressureStart, pressureStep;
        private float receiveHeight, arrival, startRise, plantHeight, plantSpeed;
        private float extraLift;
        private int supportStamp, brakeStamp;
        private int freeBrakeStamp;
        private Vector3 freeBrake;

        internal void ResetFlight()
        {
            freeBrakeStamp=-1;
            freeBrake=Vector3.zero;
            haveSupport=haveDescent=false;
            lowerBlock=lowerSet=false;
            stepBrake=Vector3.zero;
            loadVelocity=0;
            pressureStart=pressureStep=-1;
            extraLift=0;
            supportStamp=brakeStamp=flightStamp=descentStamp=-1;
        }

        internal void RecordSupport(TrainingTrial t)
        {
            if (t.Player.Grounded)
            {
                bool advance=t.PoseStep!=supportStamp;
                if (advance && !t.Player.Pushing)
                {
                    if (t.ServeJump && haveSupport) ReadServeStride();
                    float dy=root.position.y+BodyCentre().y-launchPose.origin.y-launchPose.centre.y;
                    loadVelocity=haveSupport ? Mathf.Clamp(dy/TrainingTrial.Dt,-1.65f,1.65f) : 0;
                }
                supportStamp=t.PoseStep;
                launchPose.Read(this,advance);
                currentFlight.Read(this,BodyCentre(),Quaternion.identity);
                currentFlight.accumulated=Vector3.zero;
                jumpRecoil=jumpOffset=jumpMoment=Vector3.zero;
                if (!t.Player.Pushing) preload.Read(this,advance);
                haveSupport=true;
                if (!t.Report.jumpLanded) haveDescent=false;
            }
            else
            {
                // Final arm articulation redistributes mass after JumpMotion.
                if (flightStamp==t.PoseStep) SettleFlightCentre();
                // Multiple presentations of one simulation step must all
                // measure incoming angular velocity against the same frame.
                if (descentStamp!=t.PoseStep)
                {
                    lowerBlock=lowerSet=false;
                    var previous=priorDescent;
                    priorDescent=descentPose;
                    descentPose=previous;
                    if (!haveDescent || t.PoseStep!=descentStamp+1) priorDescent.Read(this);
                    descentStamp=t.PoseStep;
                }
                descentPose.Read(this);
                haveDescent=true;
            }
        }

        private static float Ramp(float t,float a,float b) =>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        private static float KneeOpening(Vector3 hipToAnkle) =>
            2*Mathf.Rad2Deg*Mathf.Asin(Mathf.Clamp01(hipToAnkle.magnitude/.854f));

        private void LandShoe(int i,Vector3 foot,Quaternion turn,bool onCourt=true,bool keepKneePlane=false)
        {
            var leg=limbs[i];
            var hip=hips.localPosition+hips.localRotation*new Vector3((2*i-1)*.094f,0,0);
            var ankleLift=turn*Vector3.up*.097f;
            if (onCourt) foot.y=Mathf.Max(SoleHeight(i,turn)-root.position.y,foot.y);
            var delta=foot+ankleLift-hip;
            if (delta.sqrMagnitude>.853f*.853f)
            {
                delta=delta.normalized*.853f;
                foot=hip+delta-ankleLift;
            }
            var forward=hips.localRotation*new Vector3((2*i-1)*.17f,0,1);
            if (keepKneePlane)
            {
                var oldAnkle=leg.shoe.localPosition+leg.shoe.localRotation*Vector3.up*.097f;
                var prior=leg.calf.localPosition-.5f*(leg.thigh.localPosition+oldAnkle);
                if (prior.sqrMagnitude>1e-6f) forward=prior;
            }
            var bend=Vector3.ProjectOnPlane(forward,delta).normalized;
            var knee=hip+.5f*delta+bend*Mathf.Sqrt(Mathf.Max(.0001f,.427f*.427f-.25f*delta.sqrMagnitude));
            Segment(leg.thigh,hip,knee);
            Segment(leg.calf,knee,hip+delta);
            leg.shoe.SetLocalPositionAndRotation(foot,turn);
        }

        private void CounterSwing(int i,float angle,float curl,float open,float w,float outwards=0)
        {
            var l=limbs[i];
            int side=2*i-1;
            var a=Quaternion.Euler(-angle,side*open,side*10)*Vector3.down;
            var b=Quaternion.Euler(-angle-curl,side*(open-16),side*13)*Vector3.down;
            a=(a+Vector3.right*(side*outwards)).normalized;
            b=(b+Vector3.right*(side*outwards*.5f)).normalized;
            var shoulder=l.upper.localPosition;
            var elbow=shoulder+Vector3.Slerp(l.fore.localPosition-shoulder,a*.315f,w);
            var wrist=elbow+Vector3.Slerp(l.hand.localPosition-l.fore.localPosition,b*.315f,w);
            PlaceArm(l,shoulder,elbow,wrist);
            l.hand.SetLocalPositionAndRotation(wrist,Quaternion.Slerp(l.hand.localRotation,
                Quaternion.LookRotation(b,Quaternion.Euler(-angle-curl,side*(open-16),side*13)*Vector3.forward)*
                Quaternion.Euler(3,0,-side*41),w));
            palmOffset[i]*=1-w;
            l.grip.Pose(HandShape.Ready,w);
        }

        // Interpolate directions of both arm links. A straight line between
        // two wrist targets cuts through the chest when the player turns.
        private void BlendSupport(Support from,float weight,bool freeSwing=false,float momentumTime=0,
            float landing=0)
        {
            // The feet take the landing impulse. A moving arm keeps its
            // angular velocity, while a quiet arm leaves the flight pose
            // with zero initial velocity. The clavicle settles first.
            float easeOut=lowerBlock ? BlockReturn : lowerSet ? .27f : .229f;
            float swing=landing>0 ? Ramp(landing,0,easeOut) : freeSwing ? 1 : weight;
            if (weight>=1 && swing>=1) return;
            float socket=landing>0 ? Ramp(landing,0,.142f) : weight;
            float steps=landing>0 ? .033f/TrainingTrial.Dt*(1-Mathf.Exp(-landing/.033f)) :
                3.6f*(1-Mathf.Exp(-momentumTime/.03f));
            var before=hips.localPosition;
            var belt=Vector3.Lerp(from.pelvis,before,weight);
            var spine=Quaternion.Slerp(from.trunk,trunk.localRotation,weight);
            var skull=head.localPosition-before-trunk.localRotation*(Vector3.up*.533f);
            head.localPosition=belt+spine*(Vector3.up*.533f)+Vector3.Lerp(from.headFromCollar,skull,weight);
            hips.localPosition=trunk.localPosition=belt;
            trunk.localRotation=spine;
            hips.localRotation=Quaternion.Slerp(from.hips,hips.localRotation,weight);
            for (int i=0;i<2;i++)
            {
                var old=from.links[i];
                var l=limbs[i];
                var prior=priorDescent.links[i];
                var anchor=old.shoulder;
                var palm=old.hand;
                if (landing>0)
                {
                    anchor+=(old.shoulder-prior.shoulder)*steps;
                    palm=Quaternion.SlerpUnclamped(prior.hand,old.hand,1+steps);
                }
                var shoulder=belt+Vector3.Lerp(anchor,l.upper.localPosition-before,socket);
                // The jump-serve windup has its own continuous clock. The
                // shoulder follows the trunk, but the forearm keeps swinging.
                Vector3 Carry(Vector3 beforeLink,Vector3 link)
                {
                    if (steps<=0 || swing>=1 || beforeLink.sqrMagnitude<.01f) return link;
                    var delta=Quaternion.FromToRotation(beforeLink,link);
                    return Quaternion.SlerpUnclamped(Quaternion.identity,delta,steps)*link;
                }
                var upper=Carry(landing>0 ? prior.upper : old.priorUpper,old.upper);
                var fore=Carry(landing>0 ? prior.fore : old.priorFore,old.fore);
                var aimUpper=l.fore.localPosition-l.upper.localPosition;
                var aimFore=l.hand.localPosition-l.fore.localPosition;
                var aimHand=l.hand.localRotation;
                var aimPad=palmOffset[i];
                if (landing>0 && (lowerBlock || lowerSet))
                {
                    // Let the elbows travel outside the ribs when drawing
                    // both hands down. At the net keep this arc to the side,
                    // leaving room for the fingers in front of the tape.
                    int side=2*i-1;
                    if (lowerBlock)
                    {
                        float close=Ramp(-root.position.z,.61f,.47f);
                        float retreat=Ramp(landing,.042f,.168f)*Ramp(landing,.313f,.208f);
                        shoulder+=root.InverseTransformDirection(Vector3.back)*(.04f*close*retreat);
                    }
                    var outside=lowerBlock ? new Vector3(.66f*side,-1,-.356f) : new Vector3(.28f*side,-1,.23f);
                    var down=lowerBlock ? new Vector3(-.19f*side,-.42f,1) : new Vector3(-.23f*side,-.22f,1);
                    float release=Ramp(landing,lowerBlock ? .26f : .13f,easeOut);
                    // Carry the open hand with the returning forearm instead
                    // of pulling the wrist back against the bend of the elbow.
                    var roll=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(aimFore,down),
                        .8f*(1-release));
                    aimHand=roll*aimHand;
                    aimPad=root.TransformDirection(roll*root.InverseTransformDirection(aimPad));
                    aimUpper=Vector3.Slerp(outside.normalized*aimUpper.magnitude,aimUpper,release);
                    aimFore=Vector3.Slerp(down.normalized*aimFore.magnitude,aimFore,release);
                }
                // The shortest arc can switch sides when the upper arm
                // rises from a backswing to a ball behind the head. Pass
                // the elbow around the ribs and bring the hand up in front.
                Vector3 Arc(Vector3 a,Vector3 b,bool elbowArc)
                {
                    float bend=from==beachEntry ? Ramp(Vector3.Dot(a.normalized,b.normalized),-.08f,-.81f) : 0;
                    if(bend<=0 || swing>=1 || swing<=0)return Vector3.Slerp(a,b,swing);
                    int side=2*i-1;
                    var guide=elbowArc ? new Vector3(side,.34f,.38f) : new Vector3(.08f*side,.84f,1);
                    guide=guide.normalized*.315f;
                    var arc=Vector3.Slerp(Vector3.Slerp(a,guide,swing),Vector3.Slerp(guide,b,swing),swing);
                    return bend>=1 ? arc : Vector3.Slerp(Vector3.Slerp(a,b,swing),arc,bend);
                }
                var elbow=shoulder+Arc(upper,aimUpper,true);
                var wrist=elbow+Arc(fore,aimFore,false);
                l.shoulder.localPosition=shoulder;
                PlaceArm(l,shoulder,elbow,wrist);
                l.hand.SetLocalPositionAndRotation(wrist,Quaternion.Slerp(palm,aimHand,swing));
                var pad=landing>0 ? palm*Quaternion.Inverse(old.hand)*old.pad : old.pad;
                palmOffset[i]=Vector3.Lerp(root.TransformDirection(pad),aimPad,swing);
            }
        }

        // Before release the player can keep running, including the last
        // braking step. Lower the arriving foot over the load rather than
        // freezing a running pose with both soles above the floor.
        private void LoadJump(PlayerMotor p)
        {
            float lower=Ramp(p.PlantTime,.015f,.138f);
            float swing=Ramp(p.PlantTime,0,.157f);
            for (int i=0;i<2;i++)
            {
                var leg=limbs[i];
                // The hands pass outside the thighs and behind the hips
                // while the legs load. A quick tap has less time to draw.
                CounterSwing(i,-42,21,9,swing,.235f);
                // A moving take-off has already closed this shoe onto a
                // fixed court mark. Do not chase the body again on contact.
                if (jumpFoot==i && p.PlantTime<=.20f) continue;
                var foot=leg.shoe.localPosition;
                var turn=leg.shoe.localRotation;
                float clearance=Mathf.Max(0,foot.y-SoleHeight(i,turn));
                float lead=Vector3.Dot(root.InverseTransformDirection(p.Velocity).normalized,foot);
                float step = lower*Ramp(clearance,0,.10f);
                var plant = new Vector3((2*i-1)*.158f,0,0)+
                    Vector3.ClampMagnitude(root.InverseTransformDirection(p.Velocity)*.058f,.265f);
                // The trailing ankle rolls over the toes. Only a swinging
                // foot can move forward to become the last support.
                float advances=step*Ramp(lead,-.28f,.01f);
                foot=Vector3.Lerp(foot,plant,advances);
                turn=Quaternion.Slerp(turn,Quaternion.Euler(0,(i*2-1)*8,0),advances);
                float leaving=jumpFoot>=0 && jumpFoot!=i && jumpWait<=0 ? Ramp(-lead,.28f,.50f) : 0;
                foot.y=SoleHeight(i,turn)+clearance*(1-advances)*(1-.82f*lower*(1-leaving));
                LandShoe(i,foot,turn);
            }
        }

        private void ExtendJump(PlayerMotor p,TrainingTrial skill=null,int step=-1)
        {
            bool specific=skill!=null;
            float u=p.PushPhase;
            float drive=u*u*(2-u);
            float t=p.PlantDuration;
            // Lift the mass along a cubic with the takeoff speed as its
            // terminal slope. Both the thigh and the arm contribute.
            float y0=preload.centre.y;
            float v=Mathf.Sqrt(19.62f*p.LastRise);
            // A rushed jump can start with the arms still low. Set the
            // attainable height from the actual mass above the pelvis.
            float stride=Mathf.Abs(preload.links[0].foot.z-preload.links[1].foot.z);
            float end=specific ? (skill.ServeJump ? 1.077f : skill.IsSet ? 1.097f : 1.069f) :
                1.092f+.014f*Ramp(stride,.16f,.41f);
            bool serving=specific && skill.ServeJump;
            // An early serve leaves the plant higher. Use the remaining
            // ankle and knee extension instead of dipping again on command.
            if (serving) end+=.035f*Ramp(y0,.89f,.961f)*Ramp(skill.PlantETA-t*(1-u),.02f,.15f)*
                (1-.56f*Ramp(stride,.39f,.64f));
            // A very short tap begins high. Finish through the ball of
            // the foot rather than compressing the entire impulse into
            // the last few samples while the knees are still bent.
            if (!specific) end+=.012f*Ramp(y0,.87f,.961f);
            if (!specific && jumpFoot>=0)
            {
                // In a late running jump the hips can already be ahead
                // of the supporting toes. Keep a few degrees of knee
                // extension in reserve as that foot leaves the ground.
                var stance=preload.links[jumpFoot];
                var toe=stance.foot+stance.sole*Vector3.forward*.175f;
                var travel=p.PlantTravel;
                var over=Vector3.Dot(travel-preload.facing*toe,travel.normalized);
                end-=.023f*Ramp(over,.15f,.338f);
            }
            // A jump called mid-stride can be missing the closing step.
            // Begin by loading the ankle if the body is still high.
            float dy=Mathf.Max(specific ? .051f : .09f,end-y0);
            if (serving) extraLift=.031f*drive;
            float rise=u*u*((3-2*u)*dy+(u-1)*v*t)+u*(1-u)*(1-u)*loadVelocity*t;
            // Drive the arms past the waist before toe-off. End with
            // forward angular momentum for the first airborne samples.
            float armMix=specific ? u*u*(2.4f-1.4f*u) : u*u*(2.21f-1.21f*u);
            if (!specific)
                for (int i=0;i<2;i++) CounterSwing(i,64,36,12,1,.144f);
            if (serving)
            {
                // The arms already have a continuous swing on the planned
                // approach. A rushed command starts from the actual draw,
                // catching up without a second acceleration at toe-off.
                bool onTime=Mathf.Abs(Mathf.RoundToInt((skill.PlantETA-t*(1-u))/TrainingTrial.Dt))<=6;
                BlendSupport(preload,Ramp(u,0,1),onTime,u*t);
            }
            else BlendSupport(preload,armMix,momentumTime:u*t);
            var back=trunk.localRotation;
            trunk.localRotation=Quaternion.Slerp(preload.trunk,Quaternion.Euler(4,0,0),drive);
            // The extension rotates the whole upper body. A neck socket
            // left on the running pose jumps backward on the next tick.
            var collar=Vector3.up*.533f;
            head.localPosition+=trunk.localRotation*collar-back*collar;
            for (int i=0;i<2;i++)
            {
                var l=limbs[i];
                var arm=Quaternion.Inverse(back)*(l.upper.localPosition-hips.localPosition);
                var shift=trunk.localRotation*arm-back*arm;
                l.shoulder.localPosition+=shift;
                l.upper.localPosition+=shift;
                l.fore.localPosition+=shift;
                l.hand.localPosition+=shift;
            }
            hips.localRotation=Quaternion.Slerp(preload.hips,Quaternion.identity,drive);
            Vector3 balance=root.InverseTransformDirection(preload.centre);
            if (serving)
            {
                balance+=root.InverseTransformDirection(serveDrift)*(t*u*(1-u)*(1-u));
                // Carry the body forward over the more compact footprint.
                // Match the ankle and shoe shares used by BodyCentre so
                // shortening the step does not brake the whole runner.
                balance.z+=(.03f+.0075f)*skill.ServeShortening*Ramp(u,0,1);
            }
            balance.y=y0+rise;
            for (int k=0;k<3;k++)
            {
                var adjust=balance-BodyCentre();
                // The motor has already applied the approach braking.
                // Preserve it through the changing arm and leg geometry.
                float align=specific ? Ramp(u,0,.67f) : 0;
                if (serving) align=1;
                adjust.x*=align;
                adjust.z*=align;
                TranslatePose(adjust,false);
                for (int i=0;i<2;i++)
                {
                    var mark=preload.links[i];
                    var foot=root.InverseTransformPoint(preload.origin+preload.facing*mark.foot);
                    var turn=Quaternion.Inverse(root.rotation)*preload.facing*mark.sole;
                    float push=u;
                    if (serving && ServeStep(i,u,t,ref foot,ref turn,ref push)) continue;
                    bool closing=!specific && i==jumpFoot && jumpWait>0;
                    if (closing)
                    {
                        // The player released jump while this ankle was
                        // still swinging. Continue to its planned footprint,
                        // then roll the heel over the remaining support time.
                        foot=jumpStride.position;
                        turn=jumpStride.rotation;
                        if (u*t<jumpWait)
                        {
                            LandShoe(i,foot,turn);
                            continue;
                        }
                        push=Mathf.Clamp01((u*t-jumpWait)/Mathf.Max(TrainingTrial.Dt,t-jumpWait));
                    }
                    // Keep rolling the heel through toe-off. Stopping its
                    // rotation while the hip is accelerating locks the knee.
                    float lift=push*push*(1.9f-.9f*push);
                    float gap=Mathf.Max(0,foot.y-SoleHeight(i,turn));
                    var travel=Quaternion.Inverse(preload.facing)*(root.position-preload.origin);
                    float trailing=-Vector3.Dot(mark.foot,travel.normalized);
                    // A late jump lets the hips travel farther over the
                    // support shoe. Extend the ankle over its toes before
                    // the knee reaches full extension.
                    float rollThrough=!specific && i==jumpFoot && !closing ?
                        Ramp(trailing+travel.magnitude,.20f,.39f) : 0;
                    // A quick plantar flexion takes the last centimetre
                    // of the push off the knee, leaving some extension in
                    // reserve for the first few frames clear of the floor.
                    float finish=!specific && !closing ? (1-Ramp(trailing,.16f,.32f))*
                        (1-rollThrough)*Mathf.Pow(push,10) : 0;
                    var pitch=Quaternion.Euler(39+17*rollThrough+7*finish,0,0);
                    var yaw=Quaternion.Euler(0,turn.eulerAngles.y,0);
                    var roll=Quaternion.Slerp(turn,yaw*pitch,lift);
                    var toe=Vector3.forward*.175f;
                    foot+=turn*toe-roll*toe;
                    float leaving=!specific && jumpFoot>=0 && i!=jumpFoot ? Ramp(gap,.001f,.008f) : 0;
                    foot.y=SoleHeight(i,roll)+gap*(1-Ramp(u,0,.36f)*(1-leaving))+.024f*leaving*Ramp(u,0,.4f);
                    // Once weight reaches the closing foot, the trailing
                    // heel can follow the body. Dragging both feet against
                    // the floor forces the rear knee into a hard lock.
                    if (!specific && jumpFoot>=0 && i!=jumpFoot)
                        trailing+=.55f*travel.magnitude;
                    float free=closing ? 0 : Ramp(trailing,.13f,.31f)*Ramp(u,.12f,.86f);
                    if (serving && serveGap[1-i]>.003f)
                    {
                        float touchdown=ServeTouchdown(serveGap[1-i]);
                        free*=Ramp(u*t,touchdown-.021f,touchdown+.015f);
                    }
                    if (!specific && jumpFoot>=0 && jumpWait>0)
                        free*=Ramp(u*t,jumpWait-.026f,jumpWait+.013f);
                    if (free>0)
                    {
                        var hip=hips.localPosition+hips.localRotation*new Vector3((i*2-1)*.094f,0,0);
                        var ankle=foot+roll*Vector3.up*.097f;
                        var direction=(ankle-hip).normalized;
                        var reach=Vector3.Distance(ankle,hip);
                        float span=Mathf.Min(.785f,reach);
                        var old=roll;
                        roll=Quaternion.Slerp(roll,Quaternion.Euler(42,(i*2-1)*9,0),free);
                        var swing=Vector3.Lerp(foot,hip+direction*span-roll*Vector3.up*.097f,free);
                        // Roll over the same toe until the trailing shoe has
                        // actually cleared the court. A bent knee alone does
                        // not imply that the foot is free to slide.
                        foot+=old*toe-roll*toe;
                        foot=Vector3.Lerp(foot,swing,Ramp(swing.y-SoleHeight(i,roll),0,.017f));
                        foot.y=swing.y;
                    }
                    LandShoe(i,foot,roll);
                }
            }
            if (!specific && haveSupport && u>.54f)
            {
                // Catch the forward momentum of the arm swing while the
                // forefoot is still loaded. The relative centre velocity
                // at release is the slope of the ensuing flight path.
                var current=BodyCentre();
                if (freeBrakeStamp!=step)
                {
                    if (freeBrakeStamp!=step-1) freeBrake=Vector3.zero;
                    freeBrakeStamp=step;
                    var drift=(root.forward*.043f-launchPose.centre)*(4.905f/v);
                    var offset=launchPose.centre+drift*TrainingTrial.Dt-root.TransformDirection(current);
                    offset.y=0;
                    freeBrake=Vector3.Lerp(freeBrake,offset,Ramp(u,.54f,1));
                }
                BalanceOverFeet(current+root.InverseTransformDirection(freeBrake));
            }
        }

        // Iterate once for the trunk and twice for the lighter leg links.
        // The remainder is below one millimetre for ordinary landings.
        private void BalanceOverFeet(Vector3 target,bool keepKneePlane=false,
            Vector3? left=null,Vector3? right=null)
        {
            for (int k=0;k<3;k++)
            {
                Vector3 correction=1.15f*(target-BodyCentre());
                TranslatePose(correction,false);
                for (int i=0;i<2;i++)
                {
                    var shoe=limbs[i].shoe;
                    var mark=i==0 ? left : right;
                    LandShoe(i,mark ?? (shoe.localPosition-correction),shoe.localRotation,keepKneePlane:keepKneePlane);
                }
            }
        }

        // A runner can already be braking as the knees finish extending.
        // Spread the return to stride height across the first recovery step.
        private const float EndOfRise=.570f;

        // Stand up with a finite push. The legs can drive the body upwards
        // quickly but only gravity can take that momentum away afterwards.
        // The normalized curve has peak negative acceleration -4. Select
        // its duration from the real remaining lift with margin for gait.
        private static float RiseHeight(float dt,float duration,float low,float standing)
        {
            const float ready=.970f;
            float lift=ready-low;
            float span=Mathf.Max(.18f,Mathf.Sqrt(4*Mathf.Abs(lift)/7.35f));
            float u=Mathf.Clamp01((dt-duration)/span);
            float rise=u*u*(6+u*(-8+3*u));
            return low+lift*rise+(standing-ready)*Ramp(dt,.302f,EndOfRise);
        }

        // Continue the final airborne velocity into the support phase.
        // The shoes roll onto the heels as the knees absorb the landing.
        // Recover the running stance one foot at a time.
        private Vector3 landingStep;
        private Quaternion landingTurn;
        private float landingRun;
        private void AbsorbLanding(TrainingTrial t,float time)
        {
            var p=t.Player;
            var r=t.Report;
            float dt=time+TrainingTrial.Dt;
            float speed=Mathf.Abs(r.takeoffVelocity.y);
            float depth=Mathf.Clamp(.050f*speed,.115f,.216f);
            float duration=2*depth/Mathf.Max(1,speed);
            float u=Mathf.Clamp01(dt/duration);
            float weight=1-Mathf.Pow(1-Mathf.Clamp01(dt/.19f),2);
            if (time<=0)
            {
                // When continuing into court, the left foot must carry
                // the hips until the right foot has come through. Capture
                // a court-space footprint once, before the stride resumes.
                var forward=Vector3.ProjectOnPlane(p.Velocity,Vector3.up);
                landingRun=t.ServeJump && t.Applied.Move.y>.5f ?
                    Ramp(Vector3.Dot(p.Forward,forward),.72f,1.42f) : 0;
                landingStep=r.jumpLandingFeet+forward*.142f+p.Forward*.167f-p.Right*.145f;
                landingTurn=Quaternion.Euler(0,p.Yaw-6,0);
                lowerSet=t.IsSet && r.passed && r.contactTime>=r.jumpTime;
                lowerBlock=(t.Drill==Drill.Block || t.Drill==Drill.MoveBlock) &&
                    r.passed && r.contactTime>=r.jumpTime && !t.Applied.Held;
            }
            BlendSupport(descentPose,weight,landing:dt);
            var target=root.InverseTransformDirection(descentPose.centre);
            target.y+=descentPose.origin.y-depth*u*(2-u);
            if (time>=.296f)
            {
                // The gait already owns the shoes. Let the knees keep their
                // current bend planes for the last centimetres of extension.
                var pose=BodyCentre();
                pose.y=RiseHeight(dt,duration,target.y,pose.y);
                BalanceOverFeet(pose,true);
                return;
            }
            // The toe is already coming back under the body. Capture
            // its world position at touchdown, not a full extra frame
            // of the runner's forward displacement.
            Vector3 plant=Vector3.Lerp(r.jumpLandingFeet,descentPose.origin,.72f);
            Vector3 offset=root.InverseTransformDirection(plant-p.Feet);
            offset.y=0;
            float run=!t.IsServe && !t.IsNet && !t.IsDive ?
                Ramp(Vector3.ProjectOnPlane(r.takeoffVelocity,Vector3.up).magnitude,.7f,3.2f) : 0;
            // Absorb the first part of a running impact at the ankle.
            // Starting a heel roll at zero speed puts the entire first
            // frame of compression on the knee.
            float rotate=Ramp(dt,0,.08f);
            rotate+=(1-rotate)*run*.39f*(1-Mathf.Exp(-Mathf.Max(0,time)/.018f));
            float stopping=t.RecoveryWeight;
            Vector3? leftMark=null,rightMark=null;
            for (int i=0;i<2;i++)
            {
                var old=descentPose.links[i];
                var leg=limbs[i];
                var anchor=old.foot+offset;
                // In a running landing the first step starts earlier so
                // the trailing foot has time to overtake and decelerate.
                float frontDown=Mathf.Lerp(.155f,.129f,landingRun);
                float rearDown=Mathf.Lerp(.275f,.257f,landingRun);
                float frontLift=Mathf.Lerp(.043f,.025f,landingRun);
                float shift=i==0 ? Ramp(dt,frontLift,frontDown) : Ramp(dt,frontDown,rearDown);
                // Finish the horizontal recovery step just before loading
                // the lead foot and starting to raise the trailing one.
                float slide=i==0 ? Ramp(dt,frontLift,frontDown-.002f*run) : Ramp(dt,frontDown+.002f*run,rearDown);
                var heel=Quaternion.Euler(0,old.sole.eulerAngles.y,0);
                var roll=Quaternion.Slerp(old.sole,heel,rotate);
                var toe=Vector3.forward*.156f;
                anchor+=old.sole*toe-roll*toe;
                var goal=leg.shoe.localPosition;
                if (stopping>0)
                {
                    var mark=root.InverseTransformPoint(t.RecoveryFoot(i*2-1));
                    mark.y=SoleHeight(i,leg.shoe.localRotation)-root.position.y;
                    goal=Vector3.Lerp(goal,mark,stopping);
                }
                var goalTurn=leg.shoe.localRotation;
                float holdStep=i==0 ? landingRun*Ramp(dt,.295f,.216f) : 0;
                if (holdStep>0)
                {
                    var mark=root.InverseTransformPoint(landingStep);
                    var flat=Quaternion.Inverse(root.rotation)*landingTurn;
                    mark.y=SoleHeight(i,flat);
                    goal=Vector3.Lerp(goal,mark,holdStep);
                    goalTurn=Quaternion.Slerp(goalTurn,flat,holdStep);
                }
                var gap=Vector3.ProjectOnPlane(goal-anchor,Vector3.up);
                var foot=Vector3.Lerp(anchor,goal,slide);
                var turn=Quaternion.Slerp(roll,goalTurn,shift);
                foot.y=SoleHeight(i,turn)+Mathf.Sin(shift*Mathf.PI)*Mathf.Min(.075f,gap.magnitude*.46f);
                if (shift>0) foot.y=Mathf.Max(foot.y,goal.y*shift);
                // Reapply the unshortened marks after correcting the hip.
                // Each intermediate IK solve can run out of reach when the
                // initial standing pose is still higher than the COM target.
                if (stopping>0)
                {
                    if (i==0) leftMark=foot;
                    else rightMark=foot;
                }
                LandShoe(i,foot,turn);
            }
            var balance=BodyCentre();
            float brace=Ramp(dt,.016f,.205f);
            if (stopping>0)
            {
                // The runner's motor already brakes in court space. Let
                // the mass settle above the marks through the two steps,
                // instead of chasing the swinging leg at the handover.
                float supported=stopping*(1-Ramp(dt,.20f,.292f));
                balance.x*=1-supported;
                balance.z=Mathf.Lerp(balance.z,-.005f,supported);
            }
            target.x=Mathf.Lerp(target.x,balance.x,brace);
            target.z=Mathf.Lerp(target.z,balance.z,brace);
            if (dt>duration) target.y=RiseHeight(dt,duration,target.y,balance.y);
            BalanceOverFeet(target,left:leftMark,right:rightMark);
        }

        // Apply a real closing step to the scheduled block, jump set and
        // jumping serve. Players can still let the window go by on the floor.
        private void NetExtension(TrainingTrial t)
        {
            var p=t.Player;
            bool serving=t.ServeJump;
            if (t.Report.jumpLanded || t.WaitingServe || (!serving && !p.Charging)) return;
            float eta=t.PlantETA;
            float gathering=serving && serveSupport>=1 ? Ramp(p.Speed,.30f,.88f) : 0;
            if (eta>(gathering>0 ? .338f : .238f) || eta<-.19f) return;
            float strength=serving ? 1 : Ramp(p.PlantTime,0,.125f);
            float mix=Ramp(eta,.238f,.128f)*Ramp(eta,-.19f,-.056f)*strength;
            // A short approach can keep one foot down throughout. Start
            // yielding on that foot before the final shoe comes through.
            if (gathering>0 && eta>.128f)
                mix=Mathf.Lerp(mix,PlayerMotor.LoadShare(.338f-eta,.210f),gathering);
            if (mix<=0) return;
            float y0=serving ? .879f : t.IsSet ? .95f : .902f;
            Vector3 target=BodyCentre();
            // A running serve can be between footprints when loading
            // begins. The lowering force is available only on touchdown.
            if (serving && serveSupport<1)
            {
                // Absorb the last 25 mm in six samples. A low, short
                // approach lands with less downward speed than a long one.
                float u=serveSupport;
                if (u>0) target.y=y0+(1-u)*(1-u)*(.025f*(1+2*u)+.05f*serveArrivalSpeed*u);
            }
            else target.y=Mathf.Lerp(target.y,y0,mix);
            for (int i=0;i<2;i++)
            {
                var shoe=limbs[i].shoe;
                var foot=shoe.localPosition;
                var turn=shoe.localRotation;
                var yaw=Quaternion.Euler(0,turn.eulerAngles.y,0);
                float gap=foot.y-SoleHeight(i,turn);
                float close=mix*Ramp(eta,.166f,.046f);
                var roll=Quaternion.Slerp(turn,yaw,close);
                var toe=Vector3.forward*.156f;
                foot+=turn*toe-roll*toe;
                foot.y=SoleHeight(i,roll)+gap*(1-close);
                LandShoe(i,foot,roll);
            }
            BalanceOverFeet(target);
        }

        // Distribute horizontal braking over support, up to toe-off.
        // Balance around the planted shoes without dragging either foot.
        private void BrakeOnSupport(TrainingTrial t)
        {
            const float dt=TrainingTrial.Dt;
            int left=t.GatherTicks;
            if (!haveSupport || left>9 || t.Player.Pushing)
            {
                stepBrake=Vector3.zero;
                if (haveSupport && t.IsAttack && !t.Report.jumpLanded)
                {
                    var centre=BodyCentre();
                    var ready=GatherWeight(t,centre.y);
                    if (Mathf.Abs(ready-centre.y)>1e-6f)
                        BalanceOverFeet(centre+Vector3.up*(ready-centre.y));
                }
                return;
            }
            Vector3 local=BodyCentre();
            if (brakeStamp!=t.PoseStep)
            {
                brakeStamp=t.PoseStep;
                if (left<0)
                {
                    // Ease back into balance if the player stayed down.
                    stepBrake*=1-Ramp(-left,0,20);
                }
                else
                {
                    var current=root.TransformPoint(local);
                    var carry=t.Player.Velocity*.48f;
                    float vy=t.ForecastLift;
                    carry.z=Mathf.Min(carry.z,Mathf.Max(0,-.40f-root.position.z)*9.81f/(2*vy));
                    var relative=current-root.position+stepBrake;
                    var finish=root.forward*.043f;
                    var speed=carry+(finish-relative)*(9.81f/(2*vy));
                    var previous=launchPose.origin+launchPose.centre;
                    var offset=previous+speed*dt-current;
                    offset.y=0;
                    stepBrake=Vector3.ClampMagnitude(Vector3.Lerp(stepBrake,offset,Ramp(left,9,0)),.138f);
                }
            }
            var correction=root.InverseTransformDirection(stepBrake);
            if (t.IsAttack && left>=0)
            {
                // A short plant leaves both knees bent. With a long
                // closing step the front leg is already near full length.
                float lead=Mathf.Max(limbs[0].shoe.localPosition.z,limbs[1].shoe.localPosition.z)-
                    (hips.localPosition.z+correction.z);
                float share=LoadTransfer(t,correction.z);
                float push=(9-left)/9f;
                correction.y=Mathf.Lerp(share,.044f*Ramp(lead,.22f,.098f),push*push);
                if (left==9 && pressureStep!=t.PoseStep)
                {
                    pressureStep=t.PoseStep;
                    plantHeight=launchPose.centre.y;
                    plantSpeed=loadVelocity;
                }
                if (pressureStep>=0 && pressureStep+9-left==t.PoseStep && pressureStart>=0 &&
                    t.PoseStep-pressureStart<68 && t.PoseStep-pressureStart>=9-left)
                {
                    // The push starts at the actual height and velocity
                    // of the loaded body. Match the slope into free flight.
                    float u=(10-left)*.1f;
                    float end=1.027f;
                    float span=10*dt;
                    float height=plantHeight+(end-plantHeight)*u*u*(3-2*u)+
                        span*u*(1-u)*((1-u)*plantSpeed-u*t.ForecastLift);
                    correction.y=height-local.y;
                }
                extraLift=correction.y;
            }
            if (correction.sqrMagnitude>1e-10f) BalanceOverFeet(local+correction);
        }

        // Receive the penultimate stride on a flexed knee. The right
        // foot can return this load toward standing height even if the
        // player never releases jump. A full takeoff needs the command.
        private float GatherWeight(TrainingTrial t,float height)
        {
            const float dt=TrainingTrial.Dt;
            if (t.PlantContact && pressureStart!=t.PoseStep)
            {
                pressureStart=t.PoseStep;
                receiveHeight=height;
                arrival=Mathf.Clamp((height-launchPose.centre.y)/dt,-1.54f,-.05f);
                float anticipation=Mathf.Lerp(.008f,.045f,t.PlantReserve)+
                    .024f*Ramp(t.Player.Speed,4.40f,3.52f)*t.PlantReserve;
                startRise=Mathf.Clamp(t.PlantETA-anticipation-.121f,.030f,.19f);
            }
            if (pressureStart<0) return height+LoadTransfer(t,0);
            float time=(t.PoseStep-pressureStart)*dt;
            float settle=Mathf.Min(startRise,.094f);
            float phase=Mathf.Clamp01(time/settle);
            float bottom=receiveHeight+arrival*settle*phase*(1-.5f*phase);
            float rise=Mathf.Clamp01((time-startRise)/.075f);
            float unload=.053f*rise*rise*(2.32f-1.32f*rise);
            return Mathf.Lerp(bottom+unload,height,Ramp(time,startRise+.065f,startRise+.206f));
        }

        private float LoadTransfer(TrainingTrial t,float forward)
        {
            float lead=Mathf.Max(limbs[0].shoe.localPosition.z,limbs[1].shoe.localPosition.z)-
                (hips.localPosition.z+forward);
            return .044f*t.ClosingWeight*Ramp(lead,.306f,.17f);
        }

        internal void JumpMotion(TrainingTrial t)
        {
            var p=t.Player;
            var r=t.Report;
            bool loose=!t.IsServe && !t.IsNet && !t.IsDive;
            bool block=t.Drill==Drill.Block || t.Drill==Drill.MoveBlock;
            bool hitter=t.IsAttack || t.ServeJump;
            if (p.Grounded)
            {
                extraLift=0;
                if (p.Pushing && !loose) ExtendJump(p,t);
                else if (block || t.IsSet || t.ServeJump) NetExtension(t);
                if (hitter) BrakeOnSupport(t);
                if (loose && !p.Active)
                {
                    if (p.Pushing) ExtendJump(p,step:t.PoseStep);
                    else if (p.Charging) LoadJump(p);
                }
                if (haveDescent && r.jumpLanded && !p.Charging && !p.Pushing)
                {
                    float time=t.Clock-r.jumpLandingTime;
                    if (time<EndOfRise) AbsorbLanding(t,time);
                }
                return;
            }
            stepBrake=Vector3.zero;
            if (!haveSupport || r.jumps==0 || r.takeoffVelocity.y<=0) return;
            float duration=2*r.takeoffVelocity.y/9.81f;
            float elapsed=(r.takeoffVelocity.y-p.Velocity.y)/9.81f;
            float phase=Mathf.Clamp01(elapsed/duration);
            float reach=Ramp(elapsed,0,.149f);
            float descend=Ramp(phase,.61f,.99f);
            float settle=Ramp(phase,.79f,1);
            float running=Mathf.InverseLerp(.45f,4.75f,Vector3.ProjectOnPlane(r.takeoffVelocity,Vector3.up).magnitude);
            float leadSide=launchPose.links[1].foot.z>launchPose.links[0].foot.z ? 1 : -1;
            float flightLoad=0;
            if (loose)
            {
                float free=1-Mathf.SmoothStep(0,1,p.Receive/.58f);
                if (t.Tracking) free*=Ramp(t.Remaining,.34f,.62f);
                flightLoad=free;
                // Lead knee comes through on a running jump. Open the
                // chest into the ascent, then bring both arms down and
                // forward as the hips come back over the landing feet.
                float split=running*leadSide;
                float arch=Ramp(phase,.02f,.345f)*Ramp(phase,.77f,.33f);
                float recover=Ramp(phase,.345f,.91f);
                var brace=Quaternion.Euler(6-8*arch+13*recover,
                    split*(9*arch-4*recover),-split*3*arch);
                var back=trunk.localRotation;
                var twist=Quaternion.Slerp(back,brace,free);
                var rotate=twist*Quaternion.Inverse(back);
                var torso=hips.localPosition;
                trunk.localRotation=twist;
                head.localPosition=torso+rotate*(head.localPosition-torso);
                hips.localRotation=Quaternion.Slerp(hips.localRotation,Quaternion.Euler(
                    2+6*recover,-split*8*arch,split*3*arch),free);
                for (int i=0;i<2;i++)
                {
                    var limb=limbs[i];
                    var shift=torso+rotate*(limb.upper.localPosition-torso)-limb.upper.localPosition;
                    limb.shoulder.localPosition+=shift;
                    limb.upper.localPosition+=shift;
                    limb.fore.localPosition+=shift;
                    limb.hand.localPosition+=shift;
                    float side=(i*2-1)*split;
                    float offset=phase+side*.042f;
                    float peak=Ramp(offset,.124f,.374f);
                    float lower=Ramp(offset,.35f,.927f);
                    float angle=91+27*peak-92*lower+15*side*arch;
                    float curl=44-24*peak+33*lower-9*settle+13*side*arch;
                    CounterSwing(i,angle,curl,12+21*recover-6*side*arch,free,.11f*recover);
                }
            }
            // The spike already has a shoulder arc through toe-off. Starting
            // that arc from zero again here would brake both wrists in air.
            bool approach=t.ServeJump && Mathf.Abs(Mathf.RoundToInt((t.PlantETA+elapsed)/TrainingTrial.Dt))<=6;
            if (!t.IsAttack) BlendSupport(launchPose,Ramp(elapsed,0,loose ? .142f : .112f),approach,
                loose || t.ServeJump ? elapsed : 0);
            else hips.localRotation=Quaternion.Slerp(launchPose.hips,hips.localRotation,reach);
            for (int i=0;i<2;i++)
            {
                int side=2*i-1;
                var old=launchPose.links[i];
                var leg=limbs[i];
                var foot=leg.shoe.localPosition;
                var turn=leg.shoe.localRotation;
                if (!hitter)
                {
                    float trail=Mathf.Sin(Mathf.PI*Mathf.Pow(phase,.76f+side*.073f));
                    float point=block ? 16 : t.IsSet ? 20 : 27;
                    float kick=block ? .08f : t.IsSet ? .16f : .215f;
                    float flex=block ? .012f : t.IsSet ? .04f : .079f;
                    float forward=0;
                    if (loose)
                    {
                        float entry=side*leadSide*running*flightLoad;
                        float separate=Ramp(phase,.035f,.269f)*Ramp(phase,.80f,.331f);
                        float switchFeet=Ramp(phase,.333f,.758f)*Ramp(phase,.95f,.727f);
                        float floatUp=Ramp(phase,.036f,.357f)*Ramp(phase,.865f,.36f);
                        flex+=.062f*entry*separate+.045f*floatUp;
                        float land=running*Ramp(phase,.558f,.865f);
                        forward=.208f*entry*separate-.048f*entry*switchFeet+.141f*switchFeet+.094f*land;
                        point-=entry*separate*9;
                    }
                    turn=Quaternion.Euler(10+point*trail,side*(8+5*trail),0);
                    var hip=hips.localPosition+hips.localRotation*new Vector3(side*.094f,0,0);
                    var legDir=new Vector3(side*.086f,-1,-.031f-kick*trail+.086f*descend+forward).normalized;
                    foot=hip+legDir*(.847f-flex*trail)-turn*(Vector3.up*.097f);
                }
                var ready=new Vector3(side*.18f,0,side*.032f);
                var momentum=root.InverseTransformDirection(r.takeoffVelocity);
                momentum.y=0;
                ready+=Vector3.ClampMagnitude(momentum*.039f,.148f);
                // Land a running jump a little higher on the forefoot.
                // Bringing the foot back with the sole too flat can lock
                // the trailing knee just before the ankle starts to yield.
                var landing=Quaternion.Euler(16+(loose ? 4.5f*running : 0),side*8,0);
                ready.y=SoleHeight(i,landing);
                // The last loaded pelvis can be a hand's breadth behind
                // the motor. Preserve the hip-to-shoe vector across toe-off.
                // Copying an absolute foot target here displaced the heel
                // again when the airborne COM constraint moved the trunk.
                var socket=Vector3.right*(side*.094f);
                var rotation=Quaternion.Inverse(root.rotation)*launchPose.facing;
                var span=old.foot-launchPose.pelvis-launchPose.hips*socket;
                var takeoff=hips.localPosition+hips.localRotation*socket+rotation*span;
                foot=Vector3.Lerp(Vector3.Lerp(takeoff,foot,reach),ready,settle);
                turn=Quaternion.Slerp(Quaternion.Slerp(rotation*old.sole,turn,reach),landing,settle);
                if ((loose || t.ServeJump) && elapsed<.084f && old.priorOpening>0)
                {
                    // Continue the actual extension of each knee across
                    // toe-off. Leave a bent trailing knee free to recover.
                    var axis=foot+turn*Vector3.up*.097f-hips.localPosition-hips.localRotation*socket;
                    float bend=KneeOpening(axis);
                    float carry=Mathf.Clamp(old.opening-old.priorOpening,0,12);
                    // A leg already nearing full extension still carries
                    // speed through release. Leave ten degrees of flexion
                    // before the straight-leg IK singularity.
                    carry=Mathf.Min(carry,Mathf.Max(0,170-Mathf.Max(old.opening,bend)));
                    float extra=carry*(1-Mathf.Exp(-elapsed/.0085f))*Ramp(elapsed,.084f,.019f);
                    float length=.854f*Mathf.Sin(.5f*(bend+extra)*Mathf.Deg2Rad);
                    foot+=axis.normalized*Mathf.Max(0,length-axis.magnitude);
                }
                // The motor's reference hips can be lower than the toe-off
                // hips. Check the floor only after the COM translation below.
                LandShoe(i,foot,turn,false);
            }
            // The motor supplies the ballistic arc. Only a ball impulse can
            // change the velocity of the mass relative to the root in air.
            var origin=root.InverseTransformDirection(launchPose.centre);
            var finish=new Vector3(0,block ? 1.048f : t.IsSet ? 1.028f : loose ? 1.024f : 1.008f,.043f);
            var centre=Vector3.Lerp(origin,root.InverseTransformDirection(launchPose.facing*finish),phase);
            if (flightStamp!=t.PoseStep)
            {
                jumpOffset+=jumpRecoil*TrainingTrial.Dt;
                jumpCentre=centre+root.InverseTransformDirection(jumpOffset);
            }
            centre=jumpCentre;
            TranslatePose(centre-BodyCentre(),false);
            BalanceInAir(t,centre,elapsed,duration,loose,block);
            // The COM constraint moves the legs with the trunk. Anticipate
            // the remaining distance to the floor while we still have time
            // to extend, then rebalance around those actual sole positions.
            float place=Ramp(duration-elapsed,.15f,.017f);
            float spare=Mathf.Ceil(duration/TrainingTrial.Dt)*TrainingTrial.Dt-duration;
            float left=Mathf.Max(0,duration-elapsed+spare);
            var speed=Vector3.ProjectOnPlane(root.InverseTransformDirection(r.takeoffVelocity),Vector3.up);
            // Sweep the forefoot back before loading it, then let the
            // ankle yield rather than slamming a rigid leg into the floor.
            var soften=(.58f*speed-.10f*r.takeoffVelocity.y*Vector3.up)*left*Ramp(left,.065f,.005f);
            for (int i=0;i<2;i++)
            {
                var l=limbs[i];
                var foot=l.shoe.localPosition;
                float floor=SoleHeight(i,l.shoe.localRotation);
                if (place>0 || root.position.y+foot.y<floor)
                {
                    foot.y=Mathf.Lerp(foot.y,floor+spare*r.takeoffVelocity.y,place);
                    foot+=soften;
                    LandShoe(i,foot,l.shoe.localRotation);
                }
            }
            if (place>0) BalanceOverFeet(centre);
        }
    }
}
