using UnityEngine;

namespace ProjectVolley
{
    // Sample the posed mesh in world space, including overturned dive poses.
    // Keep the original head and torso probe numbers stable for feedback.
    internal sealed class BodySurface
    {
        private static readonly float[] Core = {
            .108f,.107f,.061f, .126f,.117f,.117f, .132f,.117f,.117f, .108f,.097f,.097f, .020f,
            .062f, .120f,.102f,.102f
        };
        private static readonly float[] Side = {
            .080f,.075f,.069f,.060f,.054f,                           // sleeve
            .108f,.109f,.105f,.098f,.083f,.076f,.072f,              // thigh
            .078f,.071f,.063f,.059f,.051f,.045f,.042f,              // knee + shin
            .052f,.059f,.051f,.041f,.041f,.035f,.035f,.026f         // heel to toe
        };
        internal static int SideStart(int side) => Core.Length+side*Side.Length;
        internal static readonly float[] Radii = new float[SideStart(2)];
        static BodySurface()
        {
            Core.CopyTo(Radii,0);
            for (int s=0;s<2;s++) Side.CopyTo(Radii,SideStart(s));
        }
        internal static string Region(int i)
        {
            if (i<3 || i==12) return i==12 ? "鼻部" : "头部";
            if (i<12) return "躯干";
            if (i<Core.Length) return i==13 ? "颈部" : "髋部";
            int side=i<SideStart(1) ? 0 : 1;
            int local=i-SideStart(side);
            return (side==0 ? "左" : "右") + (local<5 ? "上臂" : local<12 ? "大腿" :
                local==12 ? "膝部" : local<19 ? "小腿" : "脚");
        }
        internal readonly Vector3[] position=new Vector3[Radii.Length];
    }

    public sealed partial class AthleteView
    {
        internal void ContactBody(BodySurface body)
        {
            var p=body.position;
            // Fit the forehead, occiput and chin to the underlying head
            // mesh. Hair tips alone must not decide a point.
            p[0]=head.TransformPoint(0,.031f,.012f);
            p[1]=head.TransformPoint(0,.057f,-.005f);
            p[2]=head.TransformPoint(0,-.066f,.054f);
            p[3]=trunk.TransformPoint(0,.184f,0);
            p[4]=trunk.TransformPoint(-.057f,.184f,0);
            p[5]=trunk.TransformPoint( .057f,.184f,0);
            p[6]=trunk.TransformPoint(0,.37f,.011f);
            p[7]=trunk.TransformPoint(-.086f,.37f,.006f);
            p[8]=trunk.TransformPoint( .086f,.37f,.006f);
            p[9]=trunk.TransformPoint(0,.452f,.028f);
            p[10]=trunk.TransformPoint(-.106f,.446f,.019f);
            p[11]=trunk.TransformPoint( .106f,.446f,.019f);
            p[12]=head.TransformPoint(0,-.034f,.1077f);
            p[13]=Vector3.Lerp(trunk.TransformPoint(0,.47f,0),head.position,.40f);
            p[14]=hips.position;
            p[15]=hips.TransformPoint(-.074f,0,0);
            p[16]=hips.TransformPoint( .074f,0,0);
            for (int s=0;s<2;s++)
            {
                var limb=limbs[s];
                int k=BodySurface.SideStart(s);
                for (int i=0;i<5;i++)
                    p[k++]=Vector3.Lerp(limb.upper.position,limb.fore.position,i*.225f);
                // Bones have unit local length, scaled to the distance between joints.
                for (int i=0;i<7;i++) p[k++]=limb.thigh.TransformPoint(0,.06f+.14f*i,0);
                for (int i=0;i<7;i++) p[k++]=limb.calf.TransformPoint(0,.15f*i,0);
                var shoe=limb.shoe;
                p[k++]=shoe.TransformPoint(0,.060f,-.037f);
                p[k++]=shoe.TransformPoint(0,.060f, .015f);
                p[k++]=shoe.TransformPoint(0,.052f, .060f);
                p[k++]=shoe.TransformPoint(-.022f,.042f,.106f);
                p[k++]=shoe.TransformPoint( .022f,.042f,.106f);
                p[k++]=shoe.TransformPoint(-.024f,.036f,.148f);
                p[k++]=shoe.TransformPoint( .024f,.036f,.148f);
                p[k]=shoe.TransformPoint(s==0 ? .010f : -.010f,.036f,.170f);
            }
        }

        // Short yielding response to direct body contact. The neck reacts
        // first to a head hit, then the torso and, more slowly, the knees.
        internal void AbsorbImpact(TrialReport r,float age)
        {
            if (age<=0 || age>.66f || (r.passed && !r.emergencyLift)) return;
            bool face=r.bodyPart=="头部";
            if (!face && r.bodyPart!="躯干") return;
            float Pulse(float t,float peak)
            {
                float u=Mathf.Max(0,t)/peak;
                return u*Mathf.Exp(1-u)*Ramp(t,.66f,.39f);
            }
            var impulse=root.InverseTransformDirection(r.incoming-r.outgoing);
            float scale=Mathf.Clamp01(impulse.magnitude/11f);
            Vector3 away=Vector3.ProjectOnPlane(impulse,Vector3.up).normalized;
            Vector3 axis=Vector3.Cross(Vector3.up,away);
            float lean=scale*Pulse(age-(face?.023f:0),.086f);
            var recoil=Quaternion.AngleAxis(lean*(face?1.8f:3.65f),axis);
            float give=scale*Pulse(age-.034f,.121f);
            var belt=hips.localPosition;
            var shift=(away*.009f-Vector3.up*.023f)*give;
            var neck=Quaternion.AngleAxis((face?8.4f:2.6f)*scale*
                Pulse(age-(face?0:.027f),face?.048f:.093f),axis);
            trunk.localRotation=recoil*trunk.localRotation;
            hips.localPosition=trunk.localPosition=belt+shift;
            head.localPosition=belt+shift+recoil*(head.localPosition-belt)+
                (neck*Vector3.up-Vector3.up)*.16f;
            head.localRotation=neck*recoil*head.localRotation;
            for (int i=0;i<2;i++)
            {
                var arm=limbs[i];
                Vector3 Carry(Vector3 point) => belt+shift+recoil*(point-belt);
                var shoulder=Carry(arm.upper.localPosition);
                var elbow=Carry(arm.fore.localPosition);
                var wrist=Carry(arm.hand.localPosition);
                var turn=recoil;
                if (face && r.presses==0)
                {
                    // The head yields first. A delayed, asymmetric flinch
                    // follows through the shoulder girdle and elbows. The
                    // near arm protects the face as the far arm balances.
                    int side=2*i-1;
                    float guard=i==(away.x>.08f ? 0 : 1) ? 1 : .32f;
                    float tuck=scale*Ramp(age,.063f,.164f)*Ramp(age,.537f,.196f);
                    float raise=scale*Ramp(age,.085f,.212f)*Ramp(age,.609f,.253f);
                    shoulder+=new Vector3(-side*.009f,.017f*guard,.012f)*tuck;
                    var upper=Quaternion.Euler(-7*tuck,0,side*11*(1-guard)*tuck);
                    var lower=Quaternion.Euler(-26*guard*raise,side*(15-22*guard)*raise,0);
                    var fore=lower*(wrist-elbow);
                    elbow=shoulder+upper*(elbow-Carry(arm.upper.localPosition));
                    wrist=elbow+fore;
                    turn=lower*recoil;
                }
                else if (!face && r.presses==0)
                {
                    // The shoulder belt gives first. The hanging arms lag
                    // behind it, then open and flex as the rebound drops.
                    // Do not turn off the hands: an early bounce off a
                    // finger is still a perfectly valid second impact.
                    int side=2*i-1;
                    float bias=Mathf.Clamp(away.x*side,-1,1);
                    float delay=.055f+.013f*side+.012f*bias;
                    float giveArm=scale*Ramp(age,delay,delay+.178f)*Ramp(age,.644f,.262f);
                    float open=giveArm*(1-.16f*bias);
                    float flex=scale*Ramp(age,delay+.028f,delay+.204f)*Ramp(age,.657f,.35f);
                    var relax=Quaternion.Euler(6*giveArm,0,side*16*open);
                    var bend=relax*Quaternion.Euler(-12*flex,side*16*open,0);
                    var lower=bend*(wrist-elbow);
                    elbow=shoulder+relax*(elbow-shoulder);
                    wrist=elbow+lower;
                    turn=bend*recoil;
                }
                arm.shoulder.localPosition=shoulder;
                PlaceArm(arm,shoulder,elbow,wrist);
                arm.hand.SetLocalPositionAndRotation(wrist,turn*arm.hand.localRotation);
                palmOffset[i]=root.TransformDirection(turn*root.InverseTransformDirection(palmOffset[i]));
                LandShoe(i,arm.shoe.localPosition,arm.shoe.localRotation);
            }
        }
    }

    internal sealed partial class TrainingTrial
    {
        private readonly BodySurface[] torso = { new BodySurface(),new BodySurface() };

        // Select the first actual surface, including the instant between ticks.
        // The drill decides whether a deliberate save was available there.
        private SkinHit BodyTime(Vector3 start,ArmPose now,float progress)
        {
            var hit = new SkinHit { at=float.PositiveInfinity };
            var travel=Ball.SweepEnd-start;
            for (int i=0;i<BodySurface.Radii.Length;i++)
            {
                var b=now.body.position[i];
                var a=Vector3.Lerp(last.body.position[i],b,progress);
                var delta=start-a;
                var d=travel-(b-a);
                float toward=-Vector3.Dot(delta,d);
                if (toward<=0) continue;
                float radius=BodySurface.Radii[i]+VolleyBall.Radius;
                float gap=delta.sqrMagnitude-radius*radius;
                float discriminant=toward*toward-d.sqrMagnitude*gap;
                if (discriminant<0) continue;
                float time=gap<=0 ? 0 : gap/(toward+Mathf.Sqrt(discriminant));
                if (time>1 || time>=hit.at) continue;
                hit.at=time;
                hit.body=true;
                hit.probe=i;
                hit.velocity=(b-last.body.position[i])/Dt;
                hit.centre=Vector3.Lerp(a,b,time);
                hit.radius=BodySurface.Radii[i];
            }
            return hit;
        }

        // Resolve one earliest geometric event, then let the drill decide
        // whether that exact surface is active. A later palm never steals a
        // chest hit. Undo a pending floor bounce only after comparing all hits.
        private bool FirstSurface(Vector3 start,ArmPose now,out SkinHit hit,out Vector3 point,
            bool releasingToss=false,bool strikingPalm=false,float progress=0)
        {
            hit=SweepSkin(start,false,now,strikingPalm && !leftReach,progress);
            if (!releasingToss)
            {
                var right=hit;
                var left=SweepSkin(start,true,now,strikingPalm && leftReach,progress);
                if (left.at<hit.at) hit=left;
                // A symmetric brush between the hands cannot depend on
                // which side was visited first. Only merge near-simultaneous
                // contacts whose patches really are beside the ball.
                var other=hit.left ? right : left;
                float delay=(other.at-hit.at)*Dt*(1-progress);
                if (delay<=.0003f && !float.IsInfinity(other.at))
                {
                    var atFirst=other.centre-delay*other.velocity;
                    var offset=Vector3.Lerp(start,Ball.SweepEnd,hit.at)-atFirst;
                    if (offset.magnitude<=VolleyBall.Radius+other.radius+.0015f)
                    {
                        hit.paired=true;
                        hit.otherProbe=other.probe;
                        hit.otherCentre=atFirst;
                        hit.otherVelocity=other.velocity;
                    }
                }
            }
            var body=BodyTime(start,now,progress);
            if (body.at<hit.at) hit=body;
            point=default;
            if (float.IsInfinity(hit.at)) return false;
            point=Vector3.Lerp(start,Ball.SweepEnd,hit.at);
            return Vector3.Dot(Ball.IncomingAt(hit.at)-hit.velocity,point-hit.centre)<0 &&
                Ball.BeforeFloor(hit.at);
        }
    }
}
