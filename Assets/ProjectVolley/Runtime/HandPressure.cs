using UnityEngine;

namespace ProjectVolley
{
    internal sealed class FingerPressure
    {
        internal Vector3 offset, step;
        private Vector3 retreat;
        internal float start;
        internal bool active;

        // Signed separation of the nearest pad, excluding the forearm.
        internal static float Gap(HandSurface surface,Vector3 ball,out Vector3 normal)
        {
            float best=float.PositiveInfinity;
            normal=Vector3.up;
            for (int i=0;i<HandSurface.Wrist;i++)
            {
                Vector3 d=ball-surface.centres[i];
                float gap=d.magnitude-VolleyBall.Radius-HandSurface.radii[i];
                if (gap>=best) continue;
                best=gap;
                normal=d.normalized;
            }
            return best;
        }

        internal void Reset()
        {
            offset=step=retreat=Vector3.zero;
            active=false;
            start=-1;
        }

        // The hands follow the small indentation of the pads during the
        // push. The ball is never dragged towards the hand or held in space.
        internal Vector3 Push(Vector3 point,HandSurface now,float dt,float extend)
        {
            if (!active) return Vector3.zero;
            float d=Gap(now,point,out Vector3 normal);
            Vector3 target=normal*Mathf.Clamp(d+.0035f+.006f*extend,-.017f,.051f);
            Vector3 next=Vector3.MoveTowards(offset,target,dt*1.97f);
            step=next-offset;
            return offset=next;
        }

        internal Vector3 Coast(float age,HandSurface hand,Vector3 ball)
        {
            float fade=Mathf.SmoothStep(1,0,age/.113f);
            Vector3 carry=offset+step*(1.7f*(1-Mathf.Exp(-age/.014f)));
            if (active && fade>0)
            {
                // On a late jump the shoulder may still overtake a soft
                // release. Yield at the elbow instead of letting the ring
                // finger catch the departing ball from below a second time.
                float gap=Gap(hand,ball-carry*fade,out var direction);
                var give=direction*Mathf.Clamp(gap+.002f,-.032f,0);
                float limit=give.sqrMagnitude>retreat.sqrMagnitude ? .012f : .003f;
                retreat=Vector3.MoveTowards(retreat,give,limit);
            }
            return fade*(carry+retreat);
        }
    }

    internal sealed partial class TrainingTrial
    {
        private readonly FingerPressure[] pressure={new FingerPressure(),new FingerPressure()};
        private bool pressureActive;
        private int pressureStep;
        private readonly Vector3[] pressureShift = new Vector3[2];
        private readonly HandSurface pressL=new HandSurface(), pressR=new HandSurface();
        private float priorGap;

        private void ResetPressure()
        {
            pressureStep=-1;
            pressureActive=false;
            foreach (var p in pressure) p.Reset();
        }

        private Vector3 CushionSpeed(int left)
        {
            float u=1-left/(float)CushionTime;
            return Vector3.Lerp(Report.incoming*.22f,Report.outgoing,u*u);
        }

        private void FollowPressure()
        {
            if (pressureStep!=poseStep)
            {
                pressureStep=poseStep;
                bool pressing=cushionTicks>0;
                float age=Clock-Report.contactTime;
                bool initial=cushionTicks==CushionTime;
                if (initial)
                {
                    foreach (var p in pressure) p.Reset();
                    pressureActive=true;
                }
                Vector3 expect=Ball.Position;
                if (pressing || age<.172f)
                {
                    Body.ContactSkin(pressL,pressR);
                    var velocity=pressing ? CushionSpeed(cushionTicks-1) : Ball.Velocity;
                    VolleyBall.Weights(Dt,Ball.Air,out float b,out float c);
                    expect+=b*velocity+c*(Vector3.down*9.81f+Vector3.Cross(Ball.Spin,velocity)*.004f);
                }
                priorGap=float.PositiveInfinity;
                for (int i=0;i<2;i++)
                {
                    var finger=pressure[i];
                    float gap=FingerPressure.Gap(i==0 ? last.left : last.right,Ball.Position,out _);
                    // Only a hand already receiving the pass can support it.
                    if (initial) finger.active=gap<.021f && (!IsSet || settingForm!=SettingForm.Single ||
                        (i==0)==leftSettingHand);
                    if (finger.active) priorGap=Mathf.Min(priorGap,gap);
                    if (pressing && gap>.009f) finger.active=false;
                    if (finger.active && cushionTicks>1)
                        pressureShift[i]=finger.Push(expect,i==0 ? pressL : pressR,Dt,
                            Ease(age,.018f,.042f));
                    else
                    {
                        if (finger.start<0) finger.start=age-Dt;
                        pressureShift[i]=finger.Coast(age-finger.start,i==0 ? pressL : pressR,expect);
                    }
                }
                if (!pressing && age>.19f) pressureActive=false;
            }
            float since=Clock-Report.contactTime;
            Body.PressFingers(pressureShift,!Player.Grounded,Ease(since,0,.052f)*Ease(since,.18f,.074f),
                cushionTicks>1,IsSet && settingForm==SettingForm.Single ?
                    Ease(since,(CushionTime-1)*Dt,.123f) : 1);
        }

        private void ReleaseOverhead()
        {
            var r=Report;
            // A rushed set can slip through the fingers. Once every active
            // surface has separated the ball is in free flight, permanently.
            if (priorGap>.009f || Ball.Landed || Ball.NetHits>0)
            {
                cushionTicks=0;
                r.earlyRelease=true;
                r.outgoing=Ball.Velocity;
            }
            else
            {
                r.maxSupportGap=Mathf.Max(r.maxSupportGap,priorGap);
                r.supportPulses++;
                var speed=CushionSpeed(--cushionTicks);
                if (!Player.Grounded)
                    Body.FlightRecoil(Ball.Velocity-speed,Ball.Position-r.surfaceNormal*VolleyBall.Radius,0);
                float remaining=cushionTicks+1;
                var turn=IsSet ? Vector3.Lerp(Ball.Spin,r.requestedSpin,1/remaining) : Ball.Spin;
                Ball.Strike(Ball.Position,speed,turn);
            }
            if (cushionTicks==0)
            {
                r.launchSpin=Ball.Spin;
                r.releaseTime=Clock-Dt;
                r.releasePoint=Ball.Position;
            }
        }
    }

    public sealed partial class AthleteView
    {
        internal void PressFingers(Vector3[] shift,bool flying,float protraction,bool holding,float unload)
        {
            Vector3 centre=flying ? BodyCentre() : Vector3.zero;
            for (int i=0;i<2;i++)
            {
                if (protraction<=0 && shift[i].sqrMagnitude<1e-10f) continue;
                var l=limbs[i];
                var move=root.InverseTransformDirection(shift[i]);
                var wrist=l.hand.localPosition+move;
                var source=l.upper.localPosition;
                var shoulder=source+.32f*move;
                var arm=wrist-shoulder;
                // Share the last part of the push between the scapula and
                // the elbow. Without this the elbow straightens into a hard
                // stop while the fingertips are still following the set.
                float reach=Mathf.Max(0,arm.magnitude-.527f);
                float travel=reach-.054f*(1-Mathf.Exp(-reach/.054f));
                float slide=.058f*(1-Mathf.Exp(-travel/.058f))*protraction;
                shoulder+=arm.normalized*Mathf.Max(slide,Mathf.Clamp(arm.magnitude-.642f,0,.024f));
                // The overhead reach and fingertip drive share one shoulder
                // girdle. Budget their combined travel in the chest frame.
                // Extend at the elbow before moving a loaded fingertip.
                var offset=Quaternion.Inverse(trunk.localRotation)*(shoulder-trunk.localPosition);
                float excess=Mathf.Max(0,offset.y-(.483f+.092f));
                offset.y+=.018f*(1-Mathf.Exp(-excess/.018f))-excess;
                offset=Vector3.MoveTowards(lastFrame.shoulders[i],offset,1.02f*TrainingTrial.Dt);
                shoulder=trunk.localPosition+trunk.localRotation*offset;
                // Near full reach a few extra millimetres can snap the
                // elbow straight. Limit the half-angle of the two links,
                // keeping a little shoulder travel until the pads unload.
                float half=Mathf.Acos(Mathf.Clamp01(lastFrame.spans[i].magnitude/.630f));
                float opening=(holding ? 760 : 620)*Mathf.Deg2Rad*TrainingTrial.Dt;
                float limit=.630f*Mathf.Cos(Mathf.Max(.116f,half-opening));
                var axis=wrist-shoulder;
                if(!holding && axis.magnitude>.568f)
                {
                    // Preserve the loaded span. Once the pads unload,
                    // ease out the last centimetres of extension before
                    // the sharp increase in elbow speed near lockout.
                    float tail=axis.magnitude-.568f;
                    float relaxed=.568f+.029f*(1-Mathf.Exp(-tail/.029f));
                    // A one-handed flick may still be opening when the
                    // ball leaves. Ease in the recovery limit over the
                    // free follow-through, without prolonging contact.
                    float from=unload<1 ? Mathf.Min(limit,axis.magnitude) : axis.magnitude;
                    limit=Mathf.Min(limit,Mathf.Lerp(from,relaxed,protraction*unload));
                }
                if (holding) shoulder+=axis.normalized*Mathf.Clamp(axis.magnitude-limit,0,.004f);
                offset=Quaternion.Inverse(trunk.localRotation)*(shoulder-trunk.localPosition);
                int side=2*i-1;
                shoulder=MoveShoulder(l,side,offset.y-.483f,offset.z,.201f-side*offset.x);
                wrist=shoulder+Vector3.ClampMagnitude(wrist-shoulder,limit);
                var elbow=BendArm(shoulder,wrist,l.fore.localPosition,l.fore.localPosition-source,1);
                PlaceArm(l,shoulder,elbow,wrist);
                l.hand.localPosition=wrist;
                FinishArm(i,false);
            }
            // Hands can redistribute mass, never boost a jumping setter.
            if (flying) TranslatePose(centre-BodyCentre(),false);
        }
    }
}
