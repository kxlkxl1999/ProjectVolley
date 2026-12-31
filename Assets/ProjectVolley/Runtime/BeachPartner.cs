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

        // Reserve a passing lane while the ball is actually within one
        // stride. The player need not keep moving or signal early to own it.
        private bool playerLane;
        private int reboundPlay=-1;
        private bool PartnerSaving => !Auto && Rules.Live && reboundPlay==Hits && Receiver==1;
        private bool SetterLane => !Auto && Rules.Live && GoalTeam==0 && Receiver==0 &&
            OutsideLane==0 && Rules.LastPlayer==1 && Rules.Touches==1 && !Rules.LastBlock;

        // A dead ball that drops vertically a step in front of the passer
        // will not travel back into their arms the way a serve does.
        private float LaneReach => Rules.LastServe || Flat(Ball.Velocity).sqrMagnitude>12.25f ? 1.15f : .63f;

        private bool DirectLane(Vector3 mark,Runner player)
        {
            if(player.recover>Clock || player.landAt>Clock+.06f)return false;
            var gap=Flat(mark-player.feet);
            var moving=Flat(player.velocity);
            var toPartner=Flat(mark-Players[1].feet);
            // Protect a serve at the body, including one that would hit
            // slightly below platform height if left to travel a little.
            var incoming=Flat(Ball.Velocity);
            var closest=gap+incoming*Mathf.Clamp(-Vector3.Dot(gap,incoming)/
                Mathf.Max(.01f,incoming.sqrMagnitude),0,.085f);
            bool direct=gap.magnitude<=LaneReach ||
                closest.magnitude<.66f && gap.magnitude<1.48f;
            bool stepping=Vector3.Dot(gap.normalized,moving)>.74f &&
                (gap-moving*.24f).sqrMagnitude<1.18f*1.18f;
            return (direct || stepping) && gap.magnitude<toPartner.magnitude+.22f;
        }

        private void GivePlayerPass(Vector3 mark)
        {
            playerLane=true;
            Receiver=0;
            if(frontRead==Hits || AttackingOverpass)return;
            if(Need==BeachAction.Dive && Players[0].turn==Hits)return;
            Need=BeachAction.Pass;
            Goal=passPoint;Spot=mark;arrival=passAt;
        }

        private Vector3 CoverFirstLane(Runner p)
        {
            // Take the first step toward setting space on our side of the
            // receiver. Cutting to the pass marker first causes a late steal.
            var mark=Stance(passPoint,BeachAction.Pass,0);
            var player=Players[0];
            if(playerLane && Clock-hitAt<.34f && passAt-Clock>.55f && player.turn!=Hits)
                return mark+Vector3.ClampMagnitude(Flat(p.feet-mark),1.80f);
            if(playerLane || player.turn==Hits || frontRead==Hits || Flat(player.feet-mark).sqrMagnitude<.61f*.61f)
            {
                float side=p.feet.x-mark.x;
                float wing=Mathf.Abs(side)>.28f ? Mathf.Sign(side) : Lane(1);
                float x=wing*Mathf.Max(1.37f,wing*mark.x+1.55f);
                return new Vector3(Mathf.Clamp(x,-4.16f,4.16f),0,-2.35f*Forward(0));
            }
            return mark+Vector3.ClampMagnitude(Flat(p.feet-mark),1.72f);
        }

        // Pick the attack wing from the side of the *setter's route*
        // on which the passer will finish braking. Keep this decision until
        // the next touch, including when the human pauses to find the ball.
        private Vector3 OpenSetterLane(Vector3 target)
        {
            var passer=Players[1];
            var start=Flat(Players[0].feet);
            var lane=Flat(Goal)-start;
            if(lane.sqrMagnitude<.16f)return target;
            var side=Vector3.Cross(Vector3.up,lane.normalized);
            var v=Flat(passer.velocity);
            var stop=Flat(passer.feet)+v*(v.magnitude/29.6f);
            float offset=Vector3.Dot(stop-start,side);
            if(Mathf.Abs(offset)<.10f)offset=Vector3.Dot(Vector3.right*Lane(1),side);
            if(offset<0)side=-side;
            if(Mathf.Abs(side.x)>.56f)target.x=Mathf.Abs(target.x)*Mathf.Sign(side.x);
            target+=side*Mathf.Max(0,1.56f-Vector3.Dot(target-start,side));
            target.x=Mathf.Clamp(target.x,-3.88f,3.88f);
            target.z=-Forward(0)*Mathf.Clamp(-Forward(0)*target.z,1.04f,5.5f);
            return target;
        }

        private Vector3 LeaveSetterLane(Runner passer)
        {
            var start=Flat(Players[0].feet);
            var path=Flat(Goal)-start;
            if(path.sqrMagnitude<.15f)return attackBase;
            var axis=path.normalized;
            var side=Vector3.Cross(Vector3.up,axis);
            if(Vector3.Dot(attackBase-start,side)<0)side=-side;
            var now=Flat(passer.feet)-start;
            float along=Vector3.Dot(now,axis);
            float clear=Vector3.Dot(now,side);
            // Open sideways first instead of racing the setter forward.
            if(along>-.43f && along<path.magnitude+.45f && clear<1.17f)
                return Flat(passer.feet)+side*(1.52f-clear)+axis*.08f;
            return attackBase;
        }

        private void CoverFirstBall(MotionInput input)
        {
            if(PartnerLeavesOut || Receiver<0 || OutsideLane!=0 ||
                (Need!=BeachAction.Pass && Need!=BeachAction.Dive))return;
            var player=Players[0];
            var mate=Players[1];
            float left=passAt-Clock;
            if(Sliding(mate) || mate.landAt>Clock || mate.recover>Clock)return;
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
            float distance=gap.magnitude;
            float laneError=(gap-stride*Mathf.Clamp(left,0,.17f)).magnitude;
            bool retreat=closing<-.85f && laneError>1.32f;
            bool nearby=ready && ((distance<LaneReach && !retreat) || approaching ||
                playerLane && !retreat && distance<LaneReach+.20f ||
                calls && (canPlay || Rules.LastServe) && laneError<1.22f);
            if(frontRead==Hits || nearby && (Receiver==0 || playerLane || DirectLane(mark,player) ||
                calls && distance<.87f && (mate.turn!=Hits || left>.18f)))
            {
                if(Receiver!=0 && left>.055f)GivePlayerPass(mark);
                if(Receiver==0)playerLane=true;
                return;
            }
            if(PartnerSaving || left<.14f)return;
            if(canPlay && (calls || approaching || distance<.61f))return;
            if(Receiver!=0 || mate.turn==Hits && !landed ||
                left>.68f && canPlay && Clock-hitAt<.30f)return;
            if(playerLane && !retreat && ready && distance<LaneReach+.57f && left>.43f)return;

            // The original receiver may be turning out of the play or
            // landing after a block. Recheck the partner's real reach.
            var to=Flat(mark-mate.feet);
            bool pass=DiveGap(to,mate.velocity,left)<.35f;
            if(!pass && (Need!=BeachAction.Dive || Until<.23f ||
                DiveGap(Goal-mate.feet,mate.velocity,Until)>1.37f))return;
            if(canPlay && left>.52f && distance<to.magnitude &&
                (closing>.45f || distance<.88f))return;
            playerLane=false;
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

        // A block can drop back on either side. A blocker is eligible for
        // the next contact, as is a hitter whose shot the opponents blocked.
        // Use the descent after landing, not the usual overhead set window.
        private void ReadBlockCover()
        {
            if(Auto || !Rules.Live || !Rules.LastBlock || OutsideLane!=0 || GoalTeam!=0 ||
                Rules.Touches>=3 || Rules.LastTeam==0 && Rules.LastPlayer!=1)return;
            var p=Players[1];
            if(Sliding(p) || p.recover>Clock || Mathf.Abs(p.feet.z)>3.6f)return;
            float wait=Mathf.Max(0,p.landAt-Clock);
            var foot=Flat(p.feet)+Flat(p.velocity)*wait;
            bool outside=outsideForecast;
            var reach=Forecast(.92f,out float t);
            bool wide=outsideForecast;
            outsideForecast=outside;
            float f=Forward(0);
            if(wide || reach.z*f>=0 || Mathf.Abs(reach.z)>3.85f || Mathf.Abs(reach.x)>4.32f ||
                t<wait+.10f || t>1.32f || PartnerLeavesOut)return;
            var spot=Stance(reach,BeachAction.Pass,0);
            // Make room for a forearm platform when backpedalling off the
            // net. With a normal forward stance the chest and knee meet the
            // ball before the wrists have cleared the torso.
            float retreat=Mathf.InverseLerp(.12f,.46f,(foot.z-spot.z)*f);
            spot.z=-f*Mathf.Max(.68f,-spot.z*f+.17f*retreat);
            var line=spot-foot;
            var player=Players[0];
            float us=Flat(player.feet-spot).magnitude;
            bool available=player.landAt<Clock+t-.16f && player.recover<Clock+t-.16f;
            if(available && (us<1.04f || us+.28f<line.magnitude ||
                playerLane && us<1.4f))return;
            float free=t-wait-.055f;
            if(DiveGap(line,p.velocity,free)>.40f)
            {
                // At the tape there is no room for a forward dive. A short
                // lateral sprawl is possible if the feet can land in time.
                var low=Forecast(.30f,out float lowered);
                wide=outsideForecast;
                outsideForecast=outside;
                var span=Flat(low-foot);
                if(wide || low.z*f>=0 || lowered<wait+.31f || Mathf.Abs(low.x)>4.2f ||
                    span.sqrMagnitude<.5f || span.z*f>.42f*span.magnitude && Mathf.Abs(foot.z)<1.1f ||
                    Vector3.Angle(span,Face(p.yaw))>72 || DiveGap(span,p.velocity,lowered-wait)>.98f)return;
                t=lowered; reach=low;
                p.diveYaw=Mathf.Atan2(span.x,span.z)*Mathf.Rad2Deg;
                spot=Flat(low)-Face(p.diveYaw)*Offset(BeachAction.Dive).z;
                Need=BeachAction.Dive;
            }
            else Need=BeachAction.Pass;
            Receiver=1;
            Blocker=-1;
            Goal=reach;Spot=spot;arrival=Clock+t;
            reboundPlay=Hits;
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
