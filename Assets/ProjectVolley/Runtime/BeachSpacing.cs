using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Both players supply their intended posture before either yields.
        // The live skin and the recorded joints then use the same correction.
        private sealed class TeamSpace
        {
            internal readonly BodySurface body=new BodySurface();
            internal readonly HandSurface[] arms={new HandSurface(),new HandSurface()};

            internal void Read(AthleteView player)
            {
                player.ContactBody(body);
                player.ContactSkin(arms[0],arms[1]);
            }
        }
        private readonly TeamSpace space=new TeamSpace();

        internal static void ShareBeachSpace(AthleteView a,AthleteView b,BeachAction one,BeachAction two)
        {
            var delta=BeachMatch.Flat(a.root.position-b.root.position);
            bool near=delta.sqrMagnitude<1.79f*1.79f && delta.sqrMagnitude>.0001f;
            a.UpdateSpacing(one,near);
            b.UpdateSpacing(two,near);
            if(!near)return;
            var apart=delta.normalized;
            if(one==BeachAction.Ready)a.StepOverToes(b);
            if(two==BeachAction.Ready)b.StepOverToes(a);
            a.space.Read(a);
            b.space.Read(b);
            a.GiveRoom(b.space,apart,one);
            b.GiveRoom(a.space,-apart,two);
        }

        private void UpdateSpacing(BeachAction action,bool near)
        {
            if(action!=BeachAction.Ready || root.position.y>0)
                for(int i=0;i<2;i++)heelRoll[i]=heelRate[i]=0;
            if(!near || action!=BeachAction.Ready || root.position.y>0)
                for(int i=2;i<4;i++)heelRoll[i]=heelRate[i]=0;
            if(!near || action!=BeachAction.Pass)yielding[0]=yielding[1]=Vector3.zero;
        }

        // During a crossover bring the moving heel over the planted
        // forefoot. Keep the near toe at its intended support point.
        private readonly float[] heelRoll=new float[4],heelRate=new float[4];
        internal void StepOverToes(AthleteView mate)
        {
            if(root.position.y>0)return;
            for(int i=0;i<2;i++)
            {
                var shoe=limbs[i].shoe;
                var heel=shoe.TransformPoint(0,.060f,0);

                float need=0;
                void CheckToe(Transform other)
                {
                    if((shoe.position-other.position).sqrMagnitude>.28f)return;
                    var toe=other.TransformPoint(0,.036f,.130f);
                    var v=heel-toe;
                    if(v.y<.004f || toe.y>.105f)return;
                    float gap=BeachMatch.Flat(v).magnitude;
                    float rise=GaitMotion.Margin(.113f-v.y,.029f)*Ramp(gap,.316f,.089f);
                    need=Mathf.Max(need,rise*Ramp(v.y,.004f,.031f)*Ramp(toe.y,.105f,.061f));
                }
                if(mate==null)CheckToe(limbs[i^1].shoe);
                else
                {
                    CheckToe(mate.limbs[0].shoe);
                    CheckToe(mate.limbs[1].shoe);
                }
                int k=mate==null ? i : i+2;
                float demand=Mathf.Min(15,need*Mathf.Rad2Deg/.148f);
                float delta=demand-heelRoll[k];
                float rate=Mathf.MoveTowards(heelRate[k],Mathf.Clamp(delta*.76f,-2.8f,3.6f),1.46f);
                heelRate[k]=rate;
                heelRoll[k]=Mathf.Clamp(heelRoll[k]+rate,0,15);
                if(heelRoll[k]<.005f)continue;
                var tip=new Vector3(0,.012f,.156f);
                var rot=shoe.localRotation;
                var pitch=rot*Quaternion.Euler(heelRoll[k],0,0);
                var target=shoe.localPosition+rot*tip-pitch*tip;
                LandShoe(i,target,pitch,true,true);
                if(mate!=null)FinishLeg(i,false);
            }
        }

        private static float ArmRoom(HandSurface arm,TeamSpace other,Vector3 away)
        {
            float press=-1;
            for(int i=0;i<arm.centres.Length;i++)
            {
                var p=arm.centres[i];
                float r=HandSurface.radii[i];
                void Test(Vector3 centre,float radius)
                {
                    var d=p-centre;
                    if(d.sqrMagnitude>.31f*.31f)return;
                    float reach=r+radius;
                    float along=Vector3.Dot(d,away);
                    if(along<-.12f)return;
                    // Round the side of the contact zone to start folding
                    // the arm before the hand crosses the thigh or elbow.
                    float side=d.sqrMagnitude-along*along;
                    float depth=reach-along-side/(2*reach+.074f);
                    press=Mathf.Max(press,depth);
                }
                for(int j=0;j<other.body.position.Length;j++)
                    Test(other.body.position[j],BodySurface.Radii[j]);
                for(int k=0;k<2;k++)
                    for(int j=HandSurface.Wrist;j<HandSurface.radii.Length;j++)
                        Test(other.arms[k].centres[j],HandSurface.radii[j]);
            }
            return GaitMotion.Margin(press+.009f,.085f);
        }

        // Raise the inside arm in a narrower lane when the other player
        // also occupies the area above the net. The wrist can still reach
        // above the head. Roll the hinge around the new reach to tuck the
        // elbow instead of translating the forearm through the shoulder.
        internal float blockLane;
        internal void ResetSpacing()
        {
            rollInside=blockLane=0;
            for(int i=0;i<4;i++)heelRate[i]=heelRoll[i]=0;
            yielding[0]=yielding[1]=Vector3.zero;
            releasingPlatform=false;
        }
        private float rollInside;
        internal void NarrowGuard(bool block)
        {
            float half=Mathf.Abs(blockLane)*.5f;
            if(!block || half<=0 || half>.63f) {rollInside=0;return;}
            int side=blockLane>0 ? 1 : -1;
            var away=root.InverseTransformDirection(Vector3.right*side);
            var limb=limbs[Vector3.Dot(away,Vector3.right)>0 ? 0 : 1];
            var shoulder=limb.upper.localPosition;
            var hand=limb.hand.localPosition;
            var old=limb.fore.localPosition;
            float Margin(Vector3 p)=>Vector3.Dot(p,away)+half;
            var wrist=hand+away*GaitMotion.Margin(.082f-Margin(hand),.082f);
            float relief=GaitMotion.Margin(.071f-Margin(old),.081f);
            if(relief==0 && hand==wrist && Mathf.Abs(rollInside)<.05f)return;
            var span=wrist-shoulder;
            var line=span.normalized;
            var pole=Vector3.ProjectOnPlane(old-shoulder,line);
            var tangent=Vector3.ProjectOnPlane(away,line);
            float possible=Mathf.Max(.001f,pole.magnitude*tangent.magnitude);
            float c=Mathf.Clamp(Vector3.Dot(pole,tangent)/possible,-1,1);
            float angle=Mathf.Acos(c)-Mathf.Acos(Mathf.Clamp(c+relief/possible,-1,1));
            // At the top of the swing the elbow pole crosses the
            // lateral axis. Keep raising through the front, rather than
            // changing the side of the hinge mid-swing.
            float sign=away.x>0 ? 1 : -1;
            float fold=sign*angle*Mathf.Rad2Deg;
            rollInside=Mathf.MoveTowards(rollInside,Mathf.Lerp(rollInside,fold,.68f),11f);
            var shift=Quaternion.AngleAxis(rollInside,line);
            var elbow=BendArm(shoulder,wrist,old,shift*pole,1);
            var carry=Quaternion.FromToRotation(hand-old,wrist-elbow);
            int index=Vector3.Dot(away,Vector3.right)>0 ? 0 : 1;
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.SetLocalPositionAndRotation(wrist,carry*limb.hand.localRotation);
            palmOffset[index]=root.TransformDirection(carry*root.InverseTransformDirection(palmOffset[index]));
        }

        internal bool releasingPlatform;
        private readonly Vector3[] yielding=new Vector3[2];

        private void GiveRoom(TeamSpace other,Vector3 away,BeachAction action)
        {
            if(action!=BeachAction.Ready && action!=BeachAction.Pass)return;
            float a=ArmRoom(space.arms[0],other,away);
            float b=ArmRoom(space.arms[1],other,away);

            var left=limbs[0];
            var right=limbs[1];
            var tangent=left.upper.position-right.upper.position;
            var reach=(left.hand.position+right.hand.position-left.upper.position-right.upper.position)*.5f;
            float gap=Vector3.Distance(left.hand.position,right.hand.position);
            float joined=action!=BeachAction.Pass ? 0 : releasingPlatform ?
                Ramp(gap,.396f,.139f) : gap<.245f ? 1 : 0;
            float prior=Mathf.Max(yielding[0].magnitude,yielding[1].magnitude);
            Vector3 Yield(Vector3 span,Vector3 axis,float depth,float before)
            {
                if(axis.sqrMagnitude<1e-6f)return Vector3.zero;
                var direction=axis.normalized;
                float lever=Mathf.Max(.27f,Vector3.Dot(Vector3.Cross(direction,span),away));
                float angle=Mathf.Min(19,depth*Mathf.Rad2Deg/lever);
                return direction*Mathf.Max(angle,before-1.36f);
            }
            var common=joined>0 ? Yield(reach,Vector3.Project(Vector3.Cross(reach,away),tangent),
                Mathf.Max(a,b),prior) : Vector3.zero;
            for(int i=0;i<2;i++)
            {
                float depth=i==0 ? a : b;
                if(depth<=0 && prior<=0 && common==Vector3.zero)continue;
                var limb=limbs[i];
                var pivot=limb.upper.position;
                var span=limb.hand.position-pivot;
                // The platform pivots about the shoulder line. Once the
                // hands separate, each shoulder can turn independently.
                // Carry the axis as well as the angle through that change.
                var turnAway=joined>=1 ? common : Vector3.Lerp(
                    Yield(span,Vector3.Cross(span,away),depth,yielding[i].magnitude),common,joined);
                if(action==BeachAction.Pass)
                {
                    if(releasingPlatform)
                        turnAway=Vector3.MoveTowards(yielding[i],turnAway,540*TrainingTrial.Dt);
                    yielding[i]=turnAway;
                }
                if(turnAway.sqrMagnitude<1e-8f)continue;
                var q=Quaternion.AngleAxis(turnAway.magnitude,turnAway);
                limb.upper.rotation=q*limb.upper.rotation;
                limb.fore.SetPositionAndRotation(pivot+q*(limb.fore.position-pivot),q*limb.fore.rotation);
                limb.hand.SetPositionAndRotation(pivot+q*(limb.hand.position-pivot),q*limb.hand.rotation);
                palmOffset[i]=q*palmOffset[i];
                var turn=Quaternion.Inverse(root.rotation)*q*root.rotation;
                nextFrame.hands[i]=turn*nextFrame.hands[i];
                nextFrame.spans[i]=turn*nextFrame.spans[i];
                nextFrame.forearms[i]=turn*nextFrame.forearms[i];
                nextFrame.bends[i]=turn*nextFrame.bends[i];
                nextFrame.elbows[i]=turn*nextFrame.elbows[i];
            }
        }
    }
}
