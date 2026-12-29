using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        // FIVB 7.4. No indoor-style rotational positions, but the three
        // non-servers must be in their own court when the serve is struck.
        // Use the motor's support point, or the last take-off if airborne.
        private bool ServicePositions(int server)
        {
            foreach(var p in Players)
            {
                if(p.id==server) continue;
                var foot=p.Air ? p.takeoff : p.feet;
                float depth=-foot.z*Forward(p.id/2);
                if(Mathf.Abs(foot.x)<=4 && depth>=0 && depth<=8) continue;
                Rules.Fault(p.id,"发球时非发球队员站在场外");
                return false;
            }
            return true;
        }

        // FIVB 8.4.3. An antenna is a narrow vertical rod, not a rectangle
        // of clearance measured independently in x and z. Sweep the centre
        // against its rounded ends too, so a fast ball cannot skip it.
        internal const float AntennaRadius=.005f;
        private static bool HitAntenna(Vector3 from,Vector3 ball)
        {
            const float bottom=1.43f,top=3.23f;
            const float clearance=VolleyBall.Radius+AntennaRadius;
            if(Mathf.Max(Mathf.Abs(from.x),Mathf.Abs(ball.x))<4-clearance ||
                Mathf.Min(from.y,ball.y)>top+clearance || Mathf.Max(from.y,ball.y)<bottom-clearance)
                return false;

            float pole=ball.x<0 ? -4 : 4;
            var delta=ball-from;
            float along=(pole-from.x)*delta.x-from.z*delta.z;
            float horizontal=delta.x*delta.x+delta.z*delta.z;
            float t=Mathf.Clamp01(along/Mathf.Max(1e-10f,horizontal));
            float y=from.y+t*delta.y;
            float h=Mathf.Clamp(y,bottom,top);
            if(y!=h) t=Mathf.Clamp01((along+(h-from.y)*delta.y)/Mathf.Max(1e-10f,delta.sqrMagnitude));
            var distance=from+t*delta-new Vector3(pole,h,0);
            return distance.sqrMagnitude<=clearance*clearance;
        }

        // While a first contact travels outside an antenna the original
        // team keeps the right to play it. Remember *which* post, including
        // for a return crossing on the second touch. Zero means normal play.
        internal int OutsideLane { get; private set; }
        // FIVB 8.4.5, 10.1.3 and definition of lower space. The posts
        // delimit the opening under the net, even outside the sidelines.
        private static bool LowerSpace(Vector3 at) => at.y<1.43f && Mathf.Abs(at.x)<4.8f;
        private static bool ExternalSpace(Vector3 at) =>
            !LowerSpace(at) && Mathf.Abs(at.x)+VolleyBall.Radius>4;
        private bool fullyAcross;
        private void FloorDecision()
        {
            var mark=Ball.FirstLanding;
            float depth=mark.z*Forward(Rules.LastTeam);
            // The landing step bypasses CheckCourt. Crossed records a legal
            // route since the last hit, even if the ball drifts back close
            // to the net. Measure the trailing edge at first contact only.
            if(OutsideLane==0 && !Crossed && depth>0 && LowerSpace(mark))
                Rules.Fault(Rules.LastPlayer,depth>VolleyBall.Radius ? "从网下穿过" : "网下球落沙");
            else if(OutsideLane!=0 && Side(mark.z)!=Rules.LastTeam && Mathf.Abs(mark.x)<=4 && Mathf.Abs(mark.z)<=8)
                Rules.Fault(Rules.LastPlayer,"从标志杆外落入对场");
            else Rules.Land(mark.x,mark.z);
        }
        private bool CheckCourt(Vector3 from,Vector3 ball,bool hitNet)
        {
            if(hitNet && Mathf.Abs(ball.x)>=4) Rules.Fault(Rules.LastPlayer,"触及标志杆外球网");
            if(Ball.HitRod || HitAntenna(from,ball)) Rules.Fault(Rules.LastPlayer,"触标志杆");
            if(Ball.HitPost) Rules.Fault(Rules.LastPlayer,"触网柱");
            if(Rules.RallyOver) return false;

            // The ball and fabric can bulge across the geometric plane
            // together. This has not crossed through the crossing space.
            if(Ball.OnMesh)return true;
            int side=Side(ball.z);
            if(OutsideLane!=0 && side!=Rules.LastTeam) return true;
            if(OutsideLane==0 && side==sideOfBall)
            {
                if(side!=Rules.LastTeam && Mathf.Abs(ball.z)>=VolleyBall.Radius) fullyAcross=true;
                return true;
            }
            var crossing=Vector3.Lerp(from,ball,Mathf.InverseLerp(from.z,ball.z,0));
            bool outside=ExternalSpace(crossing);
            if(OutsideLane!=0)
            {
                if(!outside || crossing.x*OutsideLane<=0)
                {
                    Rules.Fault(Rules.LastPlayer,"绕杆回救未从同侧杆外返回");
                    return false;
                }
                OutsideLane=0;
                Crossed=fullyAcross=false;
                sideOfBall=side;
                if(GoalTeam!=side || Rules.Touches==1) Plan(side);
                return true;
            }
            if(outside)
            {
                if(Rules.LastServe || Rules.Touches!=1 || side==Rules.LastTeam && fullyAcross)
                {
                    Rules.Fault(Rules.LastPlayer,"从标志杆外过网");
                    return false;
                }
                // The centre can cross just above the tape, then drift
                // outside and back before the trailing edge clears the net.
                if(side!=Rules.LastTeam)
                    OutsideLane=crossing.x<0 ? -1 : 1;
                sideOfBall=Rules.LastTeam;
                Crossed=fullyAcross=false;
                Plan(sideOfBall);
                return true;
            }
            // 10.1.3. While any part is still on the sending side under
            // the net it remains playable by the sending team.
            if(LowerSpace(crossing))
            {
                if(Mathf.Abs(ball.z)<=VolleyBall.Radius) return true;
                Rules.Fault(Rules.LastPlayer,"从网下穿过");
                return false;
            }
            sideOfBall=side;
            Crossed=side!=Rules.LastTeam;
            fullyAcross=Crossed && Mathf.Abs(ball.z)>=VolleyBall.Radius;
            if(GoalTeam!=side) Plan(side);
            return true;
        }
    }
}
