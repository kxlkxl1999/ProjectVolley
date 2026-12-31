using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        private int partnerRead=-1;
        private float passAt;
        private Vector3 passPoint,leaveSpot;
        private bool clearOut;
        internal bool PartnerLeavesOut => !Auto && Rules.Live && partnerRead==Hits &&
            GoalTeam==0 && Rules.LastTeam==1 && clearOut;

        // Continue the same free arc past the forearm window. Any touch or
        // mesh rebound starts a new read. Keep a margin on all four lines.
        private void ReadPartnerFlight(float eta)
        {
            partnerRead=Hits;
            passAt=Clock+eta;
            passPoint=Goal;
            for(int i=0;i<80 && !preview.Landed;i++)preview.Step(3*Dt);
            var mark=preview.FirstLanding;
            clearOut=preview.Landed && preview.NetHits==0 && mark.z*Forward(0)<0 &&
                (Mathf.Abs(mark.x)>4.20f || Mathf.Abs(mark.z)>8.20f);
            if(!clearOut)return;

            // Stop chasing. If the flight passes through the defender,
            // step to the nearer side of its path, subject to normal braking.
            var p=Players[1];
            leaveSpot=Flat(p.feet);
            var line=Flat(mark-Ball.Position);
            var across=Vector3.Cross(Vector3.up,line).normalized;
            float offset=Vector3.Dot(leaveSpot-mark,across);
            if(Mathf.Abs(offset)<.92f)
                leaveSpot+=across*(Mathf.Sign(offset)*.92f-offset);
        }

        private Vector3 CoverFirstLane(Runner p)
        {
            // Follow a short ball or a seam from outside the player's lane.
            // Leave the front court available for the second contact.
            var mark=Stance(passPoint,BeachAction.Pass,0);
            var player=Players[0];
            if(player.turn==Hits || frontRead==Hits || Flat(player.feet-mark).sqrMagnitude<.61f*.61f)
                return new Vector3(Lane(1)*1.37f,0,-2.35f*Forward(0));
            var side=Flat(p.feet-mark);
            return mark+Vector3.ClampMagnitude(side,1.36f);
        }

        private void CoverFirstBall(MotionInput input)
        {
            if(PartnerLeavesOut || Receiver<0 || OutsideLane!=0 ||
                (Need!=BeachAction.Pass && Need!=BeachAction.Dive))return;
            var player=Players[0];
            var mate=Players[1];
            float left=passAt-Clock;
            if(left<.14f || Sliding(mate) || mate.landAt>Clock || mate.recover>Clock)return;
            bool landed=mate.turn==Hits && mate.action==BeachAction.Block && Clock-mate.landAt<.26f;
            if(mate.turn==Hits && !landed && mate.action!=BeachAction.Pass)return;

            var mark=Stance(passPoint,BeachAction.Pass,0);
            var gap=Flat(mark-player.feet);
            var stride=Flat(player.velocity);
            float closing=Vector3.Dot(gap.normalized,stride);
            bool ready=player.landAt<=Clock && player.recover<=Clock;
            bool calls=player.turn==Hits && player.action!=BeachAction.Block ||
                input.Pass || queuedSave==Hits || EasyReception;
            bool canPlay=ready && DiveGap(gap,stride,left)<.53f;
            bool approaching=closing>1 && (gap-stride*Mathf.Min(left,.33f)).magnitude<.79f;
            if(canPlay && (calls || approaching || gap.magnitude<.61f))
            {
                if(Receiver==1 && (calls && gap.magnitude<.87f || gap.magnitude<.5f && mate.turn!=Hits))
                {
                    Receiver=0;
                    Need=BeachAction.Pass;
                    Goal=passPoint;Spot=mark;arrival=passAt;
                }
                return;
            }
            if(Receiver!=0 || mate.turn==Hits && !landed || frontRead==Hits ||
                left>.68f && canPlay && Clock-hitAt<.30f)return;

            // The original receiver may be turning out of the play or
            // landing after a block. Recheck the *partner's* platform and
            // time before falling back to a diving reach.
            var to=Flat(mark-mate.feet);
            bool pass=DiveGap(to,mate.velocity,left)<.35f;
            if(!pass && (Need!=BeachAction.Dive || Until<.23f ||
                DiveGap(Goal-mate.feet,mate.velocity,Until)>1.37f))return;
            if(canPlay && left>.52f && gap.magnitude<to.magnitude &&
                (closing>.45f || gap.magnitude<.88f))return;
            Receiver=1;
            if(landed)mate.turn=-1;
            if(pass)
            {
                Need=BeachAction.Pass;
                Goal=passPoint;Spot=mark;arrival=passAt;
            }
            else
            {
                var line=Flat(Goal-mate.feet);
                mate.diveYaw=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
                Spot=Flat(Goal)-Face(mate.diveYaw)*Offset(Need).z;
            }
        }

        private bool PlayerAtNet(float x)
        {
            var p=Players[0];
            if(p.recover>Clock)return false;
            var next=p.feet+Flat(p.velocity)*.25f;
            return Mathf.Abs(next.z)<1.48f && Mathf.Abs(next.x-x)<1.32f;
        }

        private void AssignPartnerBlock()
        {
            blockPoint.x=Mathf.Clamp(Goal.x*.91f,-3.6f,3.6f);
            blockAt=arrival+Mathf.Clamp(Mathf.Abs(Goal.z)/12.4f+.014f,.075f,.17f);
            var mark=Stance(blockPoint,BeachAction.Block,0);
            if(PlayerAtNet(mark.x))
            {
                Blocker=front=0;
                return;
            }
            var p=Players[1];
            float delay=Mathf.Max(0,Mathf.Max(p.landAt,p.recover)-Clock);
            var line=Flat(mark-p.feet);
            float speed=Vector3.Dot(line.normalized,Flat(p.velocity));
            // Budget the plant and rise. Think still requires a real jump
            // window and Drive brakes the last step on the sand.
            if(Until-delay<.32f || line.magnitude>RangeToStop(Until-delay-.23f,speed,5.25f)+.72f)
            {
                if(Blocker==1)Blocker=-1;
                return;
            }
            Blocker=front=1;
        }

        private bool FacingBlock()
        {
            if(Blocker<2)return false;
            var p=Players[Blocker];
            float crossing=arrival+.09f;
            if(p.action!=BeachAction.Block || p.turn!=Hits ||
                p.landAt<=crossing || p.jumpAt>=crossing)return false;
            float t=crossing-p.jumpAt;
            float rise=t*(Mathf.Sqrt(19.62f*p.jumpHeight)-4.905f*t);
            var net=p.feet+Flat(p.velocity)*(crossing-Clock);
            return rise>.32f && Mathf.Abs(net.z)<1.1f && Mathf.Abs(net.x-Goal.x*.91f)<.56f;
        }
    }
}
