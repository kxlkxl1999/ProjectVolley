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
        private static bool HitAntenna(Vector3 from,Vector3 ball)
        {
            const float bottom=1.43f,top=3.23f;
            const float clearance=VolleyBall.Radius+.005f;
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

        private bool CheckCourt(Vector3 from,Vector3 ball,bool hitNet)
        {
            if(hitNet && Mathf.Abs(ball.x)>=4) Rules.Fault(Rules.LastPlayer,"触及标志杆外球网");
            if(HitAntenna(from,ball)) Rules.Fault(Rules.LastPlayer,"触标志杆");
            if(Mathf.Abs(ball.z)<.26f && Mathf.Abs(Mathf.Abs(ball.x)-4.8f)<.25f && ball.y<2.65f)
                Rules.Fault(Rules.LastPlayer,"触网柱");
            if(Rules.RallyOver) return false;

            int side=Side(ball.z);
            if(side==sideOfBall) return true;
            var crossing=Vector3.Lerp(from,ball,Mathf.InverseLerp(from.z,ball.z,0));
            // 8.4.4 / 10.1.2. The serve and second/third hits must pass
            // wholly between the antenna extensions. Retrieving a first
            // pass around a post isn't yet playable in the demo.
            float edge=Mathf.Abs(crossing.x);
            if(edge>4 || ((Rules.LastServe || Rules.Touches>=2) && edge+VolleyBall.Radius>4))
            {
                Rules.Fault(Rules.LastPlayer,"从标志杆外过网");
                return false;
            }
            // 10.1.3. While any part is still on the sending side under
            // the net it remains playable by the sending team.
            if(crossing.y<1.43f)
            {
                if(Mathf.Abs(ball.z)<=VolleyBall.Radius) return true;
                Rules.Fault(Rules.LastPlayer,"从网下穿过");
                return false;
            }
            sideOfBall=side;
            Crossed=true;
            if(GoalTeam!=side) Plan(side);
            return true;
        }
    }
}
