using System;
using UnityEngine;

namespace ProjectVolley
{
    // Court coordinates stay fixed through a side change. Forward is local
    // to a team, and player ids never change. No camera input drives a bot.
    internal sealed partial class BeachMatch
    {
        internal const float Dt=1f/120f;
        internal sealed class Runner
        {
            internal readonly int id;
            internal Runner(int id) { this.id=id; }
            internal Vector3 feet, velocity, target, takeoff;
            internal float yaw, squat, jumpAt, jumpHeight, landAt, recover, meet;
            // WASD stays in the original player frame during a receiving pivot.
            internal float controlYaw, setYaw, yawSpeed, setHold, setLook;
            internal int turn;
            internal BeachAction action;
            internal bool takenOff;
            internal bool Air => feet.y>.001f;
            internal void Reset(Vector3 start, float facing)
            {
                feet=target=takeoff=start;
                velocity=Vector3.zero;
                action=BeachAction.Ready;
                yaw=controlYaw=setYaw=facing; squat=0;
                yawSpeed=setLook=0; setHold=-10;
                jumpAt=landAt=recover=-1; takenOff=false;
                meet=-10; turn=-1;
            }
        }

        internal readonly BeachRules Rules=new BeachRules();
        internal readonly VolleyBall Ball=new VolleyBall { Beach=true };
        internal readonly Runner[] Players={ new Runner(0), new Runner(1), new Runner(2), new Runner(3) };
        internal bool Easy=true, Auto;
        internal int Tick, PointNumber, Hits, Receiver, Blocker=-1, GoalTeam;
        internal float Clock => Tick*Dt;
        internal bool Tossed;
        internal float Until => arrival-Clock;
        internal float UntilServe => tossMeet-Clock;
        internal bool Serving => !Rules.Live && !Rules.RallyOver;
        internal Vector3 Goal, Spot;
        internal float Pitch, Trim;
        internal bool Crossed;
        internal BeachAction Need;
        internal string Event;
        internal int LastActor;
        internal float Strength;
        internal Action PoseStep;
        internal BeachPose[] Rigs;
        private float arrival,tossMeet,hitAt,blockAt,holdStart;
        private int sideOfBall;
        private bool charging,serveClick,blocking;
        private Vector3 blockPoint;
        private System.Random random;
        internal float Forward(int team) => (team==0)!=Rules.Swapped ? 1 : -1;
        internal int Side(float z) => z*Forward(0)<0 ? 0 : 1;
        internal static Vector3 Flat(Vector3 v) => new Vector3(v.x,0,v.z);
        internal static Vector3 Face(float yaw) => Quaternion.Euler(0,yaw,0)*Vector3.forward;
        private static Vector3 Right(float yaw) => Quaternion.Euler(0,yaw,0)*Vector3.right;
        private float Range(float lo,float hi) => Mathf.Lerp(lo,hi,(float)random.NextDouble());
        private bool Bot(int id) => id!=0 || Auto;
        private float Lane(int id) => (id%2==0 ? -1 : 1)*Forward(id/2);
        private static bool High(BeachAction a) => a==BeachAction.Spike || a==BeachAction.Tip;
        internal static Vector3 Offset(BeachAction a)
        {
            switch(a)
            {
                case BeachAction.Hold:return new Vector3(-.15f,1.21f,.43f);
                case BeachAction.Dive:return new Vector3(0,.29f,.98f);
                case BeachAction.Set:return new Vector3(0,2.08f,.34f);
                case BeachAction.Serve:case BeachAction.Spike:case BeachAction.Tip:
                    return new Vector3(.21f,2.29f,.42f);
                case BeachAction.Block:return new Vector3(0,2.30f,.37f);
                default:return new Vector3(0,.91f,.65f);
            }
        }

        internal void Begin(bool quick, bool easy, int server=0, int seed=901)
        {
            Rules.Reset(quick,server);
            Easy=easy; random=new System.Random(seed); PointNumber=0;
            Reset();
        }

        internal void Reset()
        {
            if (Rules.MatchOver) return;
            if (Rules.RallyOver) Rules.NextRally();
            PointNumber++;
            Tick=Hits=0;
            Pitch=Trim=Strength=0;
            hitAt=-5;
            Receiver=Blocker=LastActor=-1;
            holdingRelease=0;
            GoalTeam=sideOfBall=Rules.ServingTeam;
            Tossed=serveClick=charging=blocking=Crossed=false;
            Event=null; Need=BeachAction.Hold;
            arrival=tossMeet=99;
            for (int i=0;i<4;i++)
            {
                float s=Forward(i/2);
                float depth=i==Rules.Server ? 8.72f : i/2==Rules.ServingTeam ? 3.15f : 4.65f;
                Players[i].Reset(new Vector3(Lane(i)*1.78f,0,-depth*s),s>0 ? 0 : 180);
            }
            var p=Players[Rules.Server];
            p.action=BeachAction.Hold;
            Goal=Spot=p.feet;
            Hold(p);
        }
        private void Hold(Runner p)
        {
            p.target=p.feet+Quaternion.Euler(0,p.yaw,0)*Offset(BeachAction.Hold);
            Ball.Launch(p.target,Vector3.zero,Vector3.zero,true);
        }

        // Sample one free arc using the identical flight integrator as the live ball.
        // The receiver can see the flight but cannot alter its landing or catch it remotely.
        private readonly VolleyBall preview=new VolleyBall{Beach=true};
        private Vector3 Forecast(float height,out float dt)
        {
            preview.Launch(Ball.Position,Ball.Velocity,Ball.Spin,true);
            Vector3 a=Ball.Position;
            dt=0;
            for(int i=0;i<180;i++)
            {
                preview.Step(3*Dt);
                var b=preview.Landed ? preview.FirstLanding : preview.Position;
                if (b.y<=height && b.y<a.y)
                {
                    float u=Mathf.InverseLerp(a.y,b.y,height);
                    dt+=3*Dt*u;
                    return Vector3.Lerp(a,b,u);
                }
                dt+=3*Dt;
                if (preview.Landed) return b;
                a=b;
            }
            return a;
        }

        private Vector3 Stance(Vector3 point,BeachAction act,int team)
        {
            Vector3 v=Flat(point)-Forward(team)*Flat(Offset(act));
            v.z=-Forward(team)*Mathf.Max(.38f,-v.z*Forward(team));
            return v;
        }
        private float Cost(int id,Vector3 spot)
        {
            var p=Players[id];
            var d=spot-Flat(p.feet);
            return d.magnitude-.13f*Vector3.Dot(Flat(p.velocity),d.normalized)
                +Mathf.Max(0,p.recover-Clock)*4+Mathf.Max(0,p.landAt-Clock)*3;
        }
        private void Plan(int team)
        {
            GoalTeam=team;
            int count=Rules.LastTeam==team ? Rules.Touches : 0;
            Need=count==1 ? BeachAction.Set : count==2 ? BeachAction.Spike : BeachAction.Pass;
            Goal=Forecast(count==2 ? 2.94f : Offset(Need).y,out float eta);
            if (eta<.18f && count>0)
            {
                Need=BeachAction.Pass;
                Goal=Forecast(.91f,out eta);
            }
            Spot=Stance(Goal,Need,team);
            int a=team*2;
            Receiver=Rules.LastTeam==team && !Rules.LastBlock ? Rules.LastPlayer^1 :
                Cost(a,Spot)<=Cost(a+1,Spot) ? a : a+1;
            if(Need==BeachAction.Set) SetStance();
            float behind=Cost(Receiver,Spot)-Mathf.Max(0,eta-.19f)*4.55f;
            if ((behind>.62f || eta<.18f) && Need!=BeachAction.Pass)
            {
                Need=BeachAction.Pass;
                Goal=Forecast(.91f,out eta);
                Spot=Stance(Goal,Need,team);
                behind=Cost(Receiver,Spot)-Mathf.Max(0,eta-.19f)*4.55f;
            }
            if (Need==BeachAction.Pass && behind>.45f)
            {
                Need=BeachAction.Dive;
                Goal=Forecast(.30f,out eta);
                Spot=Stance(Goal,Need,team);
            }
            arrival=Clock+eta;
            Blocker=-1;
            if (count==2 && High(Need))
            {
                int other=2-2*team;
                blockPoint=new Vector3(Goal.x*.91f,2.7f,.29f*Forward(team));
                var baseSpot=Stance(blockPoint,BeachAction.Block,1-team);
                int pick=Cost(other,baseSpot)<Cost(other+1,baseSpot) ? other : other+1;
                if(Cost(pick,baseSpot)<4.9f*eta && Range(0,1)<.81f)
                {
                    Blocker=pick;
                    blockPoint.x+=Range(-.36f,.36f);
                    blockAt=arrival+.095f+Range(-.09f,.08f);
                }
            }
        }

        // Keep a full shoulder turn separate from the camera blend. Both the
        // local player's camera and recorded views read this at simulation rate.
        internal float SetLook(int id) => Players[id].setLook;

        private void SetStance()
        {
            var p=Players[Receiver];
            // Project the partner's attack position, including their ability
            // to approach. Previewing consumes no shot noise or random numbers.
            var end=PartnerTarget(p.id,true,false,Bot(p.id) ? 0 : Trim,out _);
            var line=Flat(end-Goal);
            float f=Forward(p.id/2);
            // A nearly vertical set has no reliable left/right bearing.
            if(line.sqrMagnitude<.04f) line=Vector3.forward*f;
            p.setYaw=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
            Spot=Flat(Goal)-Face(p.setYaw)*Offset(BeachAction.Set).z;
            Spot.z=-f*Mathf.Max(.38f,-Spot.z*f);
        }

        private void FacePlay(Runner p)
        {
            bool approach=p.id==Receiver && Need==BeachAction.Set && Until<.96f && Until>-.11f;
            bool hold=Clock<p.setHold;
            bool present=approach || hold;
            // Keep the ball in sight while moving under it. Finish squaring
            // the view before the hand action and linger through the release.
            float look=hold ? 1 : approach ? Mathf.InverseLerp(.62f,.20f,Until) : 0;
            p.setLook=Mathf.MoveTowards(p.setLook,Mathf.SmoothStep(0,1,look),Dt*3.9f);
            if(present || p.setLook>0 || Mathf.Abs(p.yawSpeed)>.2f)
            {
                float aim=present ? p.setYaw : p.controlYaw;
                p.yaw=Mathf.SmoothDampAngle(p.yaw,aim,ref p.yawSpeed,present ? .135f : .175f,355f,Dt);
            }
            else
            {
                p.yawSpeed=0;
                p.yaw=Bot(p.id) ? Mathf.MoveTowardsAngle(p.yaw,p.controlYaw,Dt*310) : p.controlYaw;
            }
        }

        internal void Step(MotionInput input)
        {
            if(Rules.RallyOver) return;
            Tick++;
            Event=null; LastActor=-1;
            bool tossing=Serving;
            int server=Rules.Server;
            if (tossing)
            {
                if (!Tossed && (Bot(server) ? Clock>.85f : input.Pass)) Toss(Players[server]);
                else if(Tossed && !serveClick && (Bot(server) ? UntilServe<.26f : input.Pass))
                {
                    serveClick=true;
                    var p=Players[server];
                    float time=Bot(server) ? tossMeet :
                        Mathf.Clamp(tossMeet,Clock+.072f,Clock+(Easy ? .74f : .32f));
                    Wind(p,BeachAction.Serve,time,Ball.Position+VolleyBall.FeedTravel(Ball.Velocity,Mathf.Max(0,time-Clock),true));
                }
            }
            if(Need==BeachAction.Set) SetStance();
            for (int i=0;i<4;i++)
            {
                var p=Players[i];
                if (Bot(i)) Think(p); else Human(p,input);
                FacePlay(p);
                Move(p);
            }
            Separate(0,1); Separate(2,3);
            Vector3 from=Ball.Position;
            int nets=Ball.NetHits;
            if (tossing && !Tossed) Hold(Players[server]);
            else Ball.Step(Dt);
            PoseStep?.Invoke();
            if (tossing)
            {
                if(Clock>5) Rules.Fault(server,"发球超时");
                else if(Tossed)
                {
                    var p=Players[server];
                    if(serveClick && Clock>=p.meet-.004f && Clock-p.meet<.09f && Reach(p)) Send(p);
                    if(!Rules.Live && (Ball.Landed || Clock>tossMeet+.48f)) Rules.Fault(server,"抛球后未击中");
                }
                return;
            }
            if (Ball.Landed)
            {
                Rules.Land(Ball.FirstLanding.x,Ball.FirstLanding.z);
                return;
            }
            var ball=Ball.Position;
            if (nets!=Ball.NetHits && Mathf.Abs(ball.x)>=4) Rules.Fault(Rules.LastPlayer,"触及标志杆外球网");
            if (Mathf.Abs(ball.z)<.16f && Mathf.Abs(Mathf.Abs(ball.x)-4)<.109f && ball.y<3.335f && ball.y>1.4f)
                Rules.Fault(Rules.LastPlayer,"触标志杆");
            if (Mathf.Abs(ball.z)<.26f && Mathf.Abs(Mathf.Abs(ball.x)-4.8f)<.25f && ball.y<2.65f)
                Rules.Fault(Rules.LastPlayer,"触网柱");
            int newSide=Side(ball.z);
            if (newSide!=sideOfBall)
            {
                float u=Mathf.InverseLerp(from.z,ball.z,0);
                var crossing=Vector3.Lerp(from,ball,u);
                if (Mathf.Abs(crossing.x)>4) Rules.Fault(Rules.LastPlayer,"从标志杆外过网");
                else if (crossing.y<1.44f) Rules.Fault(Rules.LastPlayer,"从网下穿过");
                sideOfBall=newSide;
                Crossed=true;
                if(!Rules.RallyOver && GoalTeam!=newSide) Plan(newSide);
            }
            if(Rules.RallyOver) return;
            if (nets!=Ball.NetHits)
            {
                Event="触网";
                if (Ball.Velocity.z*Forward(sideOfBall)>0) Plan(1-sideOfBall);
                else if(!Rules.LastServe) Plan(sideOfBall);
            }
            // A ready block gets the first chance. A player can also move
            // under a ball assigned to a teammate and play it manually.
            if(Clock-hitAt>.035f)
            {
                for(int i=0;i<4;i++)
                {
                    var p=Players[i];
                    if(p.action==BeachAction.Block && CanHit(p)) { Send(p); return; }
                }
                for(int i=0;i<4;i++)
                {
                    var p=Players[i];
                    if(p.action!=BeachAction.Block && CanHit(p)) { Send(p); return; }
                }
            }
            if (!Rules.RallyOver && Clock-hitAt>.18f) BodyBounce();
        }

        // The ball is dead for scoring only. Finish the existing trajectories
        // without new input, plans, contacts, or extra points.
        internal void FollowThrough()
        {
            Tick++;
            LastActor=Receiver=Blocker=-1;
            Event=null;
            charging=false;
            foreach(var p in Players)
            {
                if(p.jumpAt>Clock && !p.takenOff) p.jumpAt=p.landAt=-1;
                Drive(p,Vector3.zero);
                FacePlay(p);
                Move(p);
            }
            Separate(0,1); Separate(2,3);
            if(Tossed) Ball.Step(Dt);
            else Hold(Players[Rules.Server]);
            PoseStep?.Invoke();
        }

        private void Toss(Runner server)
        {
            Tossed=true;
            float f=Forward(server.id/2);
            var end=server.feet+new Vector3(.21f*f,2.29f,.50f*f);
            tossMeet=Clock+.88f;
            Ball.Launch(Ball.Position,VolleyBall.Aim(Ball.Position,end,.88f,true),Vector3.zero,true);
            server.action=BeachAction.Ready;
            server.target=end;
            Event="抛球";
        }

        private static void Wind(Runner p,BeachAction a,float at,Vector3 target)
        {
            p.action=a;
            p.meet=at;
            p.target=target;
        }
        private void Prepare(Runner p,BeachAction act,float at,Vector3 point)
        {
            Wind(p,act,at,point);
            p.turn=Hits;
            if(act==BeachAction.Dive) p.recover=at+.62f;
        }
        private void Jump(Runner p,float launch,float height)
        {
            if(p.landAt>Clock-.13f || p.recover>Clock) return;
            p.takenOff=false;
            p.jumpHeight=height; p.jumpAt=launch;
            p.landAt=launch+2*Mathf.Sqrt(2*height/9.81f);
        }
        private void Move(Runner p)
        {
            float prevY=p.feet.y;
            if(p.landAt>Clock && p.jumpAt<=Clock)
            {
                if(!p.takenOff)
                {
                    p.takenOff=true;
                    p.takeoff=p.feet;
                    p.velocity*=.52f;
                }
                float t=Clock-p.jumpAt;
                p.feet.y=Mathf.Max(0,t*(Mathf.Sqrt(19.62f*p.jumpHeight)-4.905f*t));
                p.squat=0;
            }
            else if(p.landAt>Clock) p.squat=1-Mathf.Clamp01((p.jumpAt-Clock)/.16f);
            else
            {
                p.feet.y=0;
                if(!charging || Bot(p.id)) p.squat=.58f*Mathf.Clamp01(1-(Clock-p.landAt)/.19f);
            }
            p.velocity.y=(p.feet.y-prevY)/Dt;
            p.feet+=Flat(p.velocity)*Dt;
            p.feet.x=Mathf.Clamp(p.feet.x,-7,7);
            int team=p.id/2;
            float f=Forward(team);
            if (p.feet.z*f>-.27f)
            {
                if(!Bot(p.id) && p.Air && Rules.Live && p.velocity.z*f>.35f && Clock<p.meet+.25f)
                    Rules.Fault(p.id,"击球动作触网");
                p.feet.z=-.27f*f;
                p.velocity.z=0;
            }
            p.feet.z=f*Mathf.Clamp(p.feet.z*f,-11.5f,-.27f);
            float tail=p.action==BeachAction.Dive ? .81f : p.action==BeachAction.Block ? .28f : .54f;
            if (p.action!=BeachAction.Hold && Clock-p.meet>tail) p.action=BeachAction.Ready;
        }
        private void Separate(int a,int b)
        {
            Runner p=Players[a],q=Players[b];
            var axis=Flat(q.feet-p.feet);
            float gap=axis.magnitude;
            if(gap>.57f || gap<.0001f) return;
            var d=axis.normalized*(.57f-gap);
            float w=p.Air || a==Receiver ? 0 : q.Air || b==Receiver ? 1 : .5f;
            if(!p.Air) p.feet-=w*d;
            if(!q.Air) q.feet+=(1-w)*d;
        }
        private void Drive(Runner p,Vector3 intent)
        {
            if(p.Air) return;
            float limit=p.recover>Clock && p.meet<Clock ? 8 : 14.8f;
            if(p.landAt>Clock && Clock>=p.jumpAt-.07f) intent*=.5f;
            p.velocity=Vector3.MoveTowards(Flat(p.velocity),intent,limit*Dt);
        }
        private Vector3 Approach(Runner p,Vector3 dest,float pace)
        {
            var d=Flat(dest-p.feet);
            return d.normalized*Mathf.Min(pace,Mathf.Sqrt(24f*d.magnitude),7.8f*d.magnitude);
        }
        private void Think(Runner p)
        {
            int id=p.id, team=id/2;
            float s=Forward(team);
            if (Serving) { Drive(p,Vector3.zero); return; }
            bool take=id==Receiver;
            bool block=id==Blocker;
            Vector3 goal;
            if(take || block)
            {
                goal=block ? Stance(blockPoint,BeachAction.Block,team) : Spot;
                float left=block ? blockAt-Clock : Until;
                BeachAction act=block ? BeachAction.Block : Need;
                if((High(act) || block) && left<.51f && left>.34f && !p.Air && Cost(id,goal)<1.05f)
                    Jump(p,Clock+.119f,block ? .64f : .71f);
                if(p.turn!=Hits && left<.34f && left>-.035f && (p.recover<Clock || p.meet>Clock))
                {
                    if(act==BeachAction.Spike && Range(0,1)<.18f) act=BeachAction.Tip;
                    Prepare(p,act,Clock+left,block ? blockPoint : Goal);
                }
            }
            else if (team==GoalTeam && Rules.LastTeam!=team)
                goal=new Vector3(Lane(id)*1.37f,0,-2.35f*s);
            else if(team==GoalTeam && Rules.Touches==1)
                goal=new Vector3(Mathf.Clamp(p.feet.x,-3.28f,3.28f),0,-2.72f*s);
            else if(team==GoalTeam || Blocker>=0)
                goal=new Vector3(Lane(id)*1.10f,0,-4.25f*s);
            else
            {
                bool near=Ball.Position.x*Lane(id)>0;
                float depth=Rules.Touches==1 && near ? 1.65f : 4.85f;
                goal=new Vector3(Lane(id)*1.9f,0,-depth*s);
            }
            float speed=take || block ? 5.25f : 3.8f;
            if ((Clock<hitAt+.09f || Clock<p.setHold) && !block) goal=p.feet;
            Vector3 desired=Approach(p,goal,speed);
            if(p.recover>Clock && p.meet<Clock) desired=Vector3.zero;
            Drive(p,desired);
            float turn=take || block || p.action!=BeachAction.Ready ? 0 :
                Mathf.Clamp(Mathf.Atan2((Ball.Position.x-p.feet.x)*s,Mathf.Max(1,Mathf.Abs(Ball.Position.z-p.feet.z)))*Mathf.Rad2Deg,-46,46);
            p.controlYaw=(s>0 ? 0 : 180)+turn;
        }
        internal bool Tracking => Tossed && (Serving || Rules.Live);
        private float holdingRelease;
        private void Human(Runner p,MotionInput input)
        {
            float s=Forward(0);
            if(!Tracking && (Rules.Server!=0 || !Tossed))
            {
                p.controlYaw=Mathf.Clamp(Mathf.DeltaAngle(s>0 ? 0 : 180,p.controlYaw)+.105f*input.Mouse.x,-65,65)+(s>0 ? 0 : 180);
                Pitch=Mathf.Clamp(Pitch-input.Mouse.y*.092f,-57,70);
            }
            else if(!Easy && (Serving ? UntilServe<.39f : Until<.44f && GoalTeam==0 || Blocker==0))
                Trim=Mathf.Clamp(Trim+input.Mouse.x/370,-1,1);
            if (input.JumpDown && !p.Air && p.landAt<Clock-.09f)
            {
                holdStart=Clock; charging=true;
            }
            if (charging)
            {
                float h=Mathf.Clamp01((Clock-holdStart)/.24f);
                p.squat=.33f+.67f*h;
                if (input.JumpUp)
                {
                    float rise=Mathf.Lerp(.38f,.75f,h);
                    float delay=.09f;
                    if(Easy && Receiver==0 && High(Need) && Until<.69f && Until>.35f)
                        delay=Mathf.Clamp(Until-Mathf.Sqrt(2*rise/9.81f),.04f,.23f);
                    Jump(p,Clock+delay,rise);
                    charging=false;
                }
            }
            var intent=(Face(p.controlYaw)*input.Move.y+Right(p.controlYaw)*input.Move.x).normalized*(input.Sprint ? 5.65f : 3.72f);
            if(Tracking && Easy && Receiver==0 && Until<.65f && Until>.035f && !p.Air)
            {
                var small=Flat(Spot-p.feet);
                if(small.magnitude<1.36f && (intent.sqrMagnitude<.01f || Vector3.Dot(intent,small)>0))
                    intent=Approach(p,Spot,3.8f);
            }
            if(p.recover>Clock && p.meet<=Clock) intent=Vector3.zero;
            Drive(p,intent);
            if(!Rules.Live) return;
            bool byNet=Mathf.Abs(p.feet.z)<1.18f;
            blocking=byNet && p.landAt>Clock && Rules.LastTeam==1 && (!Crossed || Blocker==0)
                && input.Held;
            if(blocking)
            {
                holdingRelease=Clock;
                Vector3 centre=p.feet+s*new Vector3(Trim*.24f,0,.37f)+Vector3.up*2.3f;
                if(p.action!=BeachAction.Block) Prepare(p,BeachAction.Block,Clock+.11f,centre);
                p.turn=Hits;
                p.meet=Mathf.Max(Clock,p.meet);
                p.target=centre;
                return;
            }
            if(p.action==BeachAction.Block && !input.Held && Clock-holdingRelease>.02f) p.turn=-1;
            if((!input.Pass && !input.RightClick) || p.turn==Hits || p.recover>Clock || (Rules.LastPlayer==0 && Clock-hitAt<.28f)) return;
            if (input.RightClick && p.landAt<=Clock) return;
            BeachAction act=GoalTeam==0 ? Need : BeachAction.Pass;
            if(p.landAt>Clock && (Rules.LastTeam==0 && Rules.Touches>=2 || input.RightClick))
                act=input.RightClick ? BeachAction.Tip : BeachAction.Spike;
            else if(High(act)) act=BeachAction.Pass;
            else if (act==BeachAction.Dive || input.Sprint && input.Move.sqrMagnitude>.1f &&
                (Spot-p.feet).magnitude>1.25f) act=BeachAction.Dive;
            float at=arrival;
            Vector3 target=Goal;
            if(GoalTeam!=0 || (act!=Need && !(High(act)&&High(Need))))
            {
                target=Forecast(Offset(act).y+(High(act) ? .6f : 0),out float dt);
                at=dt+Clock;
            }
            float lead=High(act) ? .21f : act==BeachAction.Dive ? .26f : .15f;
            float when=Mathf.Clamp(at,Clock+(Easy ? .012f : .061f),Clock+lead+(Easy ? .31f : .082f));
            Prepare(p,act,when,target);
        }

        private bool CanHit(Runner p)
        {
            if (p.turn!=Hits || p.action==BeachAction.Ready || p.action==BeachAction.Serve) return false;
            if (p.action==BeachAction.Block)
            {
                if (!p.Air || Clock<p.meet-.115f || Clock>p.meet+.185f || Rules.LastTeam==p.id/2 || !Crossed) return false;
            }
            else
            {
                float early=High(p.action) ? .006f : p.action==BeachAction.Pass ? .032f : .017f;
                if(Clock<p.meet-early || Clock>p.meet+.105f) return false;
            }
            return sideOfBall==p.id/2 && Reach(p);
        }

        internal float Gap(Runner p)
        {
            if(Rigs==null) return Vector3.Distance(p.feet+Quaternion.Euler(0,p.yaw,0)*Offset(p.action),Ball.Position);
            var r=Rigs[p.id];
            var b=Ball.Position;
            float d=Vector3.Distance(r.RightHand,b);
            if(High(p.action) || p.action==BeachAction.Serve) return d;
            d=Mathf.Min(d,Vector3.Distance(r.LeftHand,b));
            if(p.action==BeachAction.Pass || p.action==BeachAction.Dive)
                d=Mathf.Min(d,Segment(b,r.LeftHand,r.LeftElbow),Segment(b,r.RightHand,r.RightElbow));
            return d;
        }
        private static float Segment(Vector3 b,Vector3 a,Vector3 end)
        {
            var v=end-a;
            return Vector3.Distance(b,a+v*Mathf.Clamp01(Vector3.Dot(b-a,v)/Mathf.Max(1e-5f,v.sqrMagnitude)));
        }
        private bool Reach(Runner p)
        {
            var act=p.action;
            float extra=act==BeachAction.Block ? .49f : act==BeachAction.Dive ? .45f : act==BeachAction.Pass ? .52f : .36f;
            // The analytic envelope is also used in the headless tactical
            // check. In play the articulated arms must actually be close.
            if (Rigs==null) return Gap(p)<extra;
            return Gap(p)<(act==BeachAction.Block ? .275f : act==BeachAction.Set ? .236f : act==BeachAction.Pass ? .182f : .213f);
        }
        private void BodyBounce()
        {
            for(int i=0;i<4;i++)
            {
                var p=Players[i];
                if(i/2!=sideOfBall || p.recover>Clock || p.turn==Hits && Mathf.Abs(p.meet-Clock)<.16f) continue;
                var head=Rigs!=null ? Rigs[i].Head : p.feet+1.63f*Vector3.up;
                var b=Ball.Position;
                var spine=head-p.feet;
                var mid=p.feet+spine*Mathf.Clamp(Vector3.Dot(b-p.feet,spine)/Mathf.Max(1,spine.sqrMagnitude),.5f,1);
                var n=b-mid;
                if(n.sqrMagnitude>.242f*.242f || Vector3.Dot(n,Ball.Velocity-p.velocity)>=0) continue;
                if(!Rules.Touch(i)) return;
                var v=Ball.Velocity;
                n.Normalize();
                v-=1.36f*Vector3.Dot(v-p.velocity,n)*n;
                Ball.Strike(b,v*.74f,Ball.Spin*.65f);
                Announce(p,"身体触球",.32f);
                Plan(i/2);
                return;
            }
        }
        private void Announce(Runner p,string name,float score)
        {
            hitAt=Clock; Hits++;
            LastActor=p.id; Event=name; Strength=score;
            Crossed=false; Trim=0;
            sideOfBall=p.id/2;
        }
        // Maximum ground distance with a controlled stop. The first part of
        // the available flight belongs to reaction, landing or getting up.
        // A player going the wrong way must brake before covering the gap.
        private static float RangeToStop(float seconds,float along,float cap)
        {
            const float a=13f;
            float t=Mathf.Max(0,seconds);
            float u=Mathf.Clamp(along,-cap,cap);
            float peak=Mathf.Clamp((a*t+u)*.5f,0,cap);
            float cruise=Mathf.Max(0,t-(2*peak-u)/a);
            return Mathf.Max(0,(2*peak*peak-u*u)/(2*a)+peak*cruise);
        }

        // Choose a playable meeting point at hand height, not a floor target.
        // On a pass the partner moves to set. On a set they keep their wing.
        internal Vector3 PartnerTarget(int passer,bool set,bool dig,float steer,out float time)
        {
            var mate=Players[passer^1];
            float f=Forward(passer/2);
            float wait=Mathf.Max(.135f,Mathf.Max(mate.recover,mate.landAt)-Clock+.08f);
            var v=Flat(mate.velocity);
            var basePos=Flat(mate.feet)+v*Mathf.Min(.22f,wait);
            float depth=-basePos.z*f;
            float maxSpeed=Bot(mate.id) ? 4.95f : 4.42f;
            float wing=basePos.x+Mathf.Clamp(.13f*v.x,-.38f,.38f);
            float x=set ? Mathf.Clamp(wing,-3.52f,3.52f) :
                Mathf.Clamp(.51f*wing+.08f*Players[passer].feet.x,-1.65f,1.65f);
            float ideal=set ? 1.14f : Mathf.Clamp(1.68f+.073f*(depth-2),1.56f,2.14f);
            var offset=f*Flat(Offset(set ? BeachAction.Spike : BeachAction.Set));
            var wanted=new Vector3(x,0,-ideal*f)-offset;
            var d=wanted-basePos;
            float along=Vector3.Dot(v,d.normalized);
            float prep=set ? .39f : .075f;
            time=(set ? 1.34f : 1.39f)+(dig ? .125f : 0);
            float maxTime=(set ? 1.65f : 1.72f)+(dig ? .10f : 0);
            float range=RangeToStop(time-wait-prep,along,maxSpeed);
            while(range<d.magnitude+.19f && time<maxTime)
            {
                time=Mathf.Min(maxTime,time+.04f);
                range=RangeToStop(time-wait-prep,along,maxSpeed);
            }
            // Spend extra hang time before yielding court position. Only a
            // genuinely late partner pulls the meeting point into the backcourt.
            var ball=basePos+Vector3.ClampMagnitude(d,Mathf.Max(0,range-.12f))+offset;
            ball.x=Mathf.Clamp(ball.x,-3.62f,3.62f)+f*steer*(set ? 1.45f : 1.22f);
            ball.z=-f*Mathf.Clamp(-ball.z*f,.85f,7.35f);
            ball.y=set ? 2.94f : 2.08f;
            return ball;
        }

        private void Send(Runner p)
        {
            int id=p.id, team=id/2;
            bool serve=Serving;
            bool block=p.action==BeachAction.Block;
            bool served=Rules.LastServe;
            if (serve)
            {
                Vector3 mark=p.Air ? p.takeoff : p.feet;
                if(!Rules.Serve(id,mark.z*Forward(team)>-8.14f || Mathf.Abs(mark.x)>3.9f,Clock)) return;
            }
            else if(!Rules.Touch(id,block)) return;
            float s=Forward(team);
            var b=Ball.Position;
            Vector3 dest;
            float time,spin=0;
            float steer=Bot(id) ? 0 : Trim;
            bool attack=High(p.action) || Rules.Touches>=3;
            string description;
            float impact;
            if(serve)
            {
                float lane=PointNumber%3==0 ? -1 : 1;
                float x=Bot(id) ? lane*Range(.7f,3.27f) : b.x+s*steer*3.6f+Face(p.yaw).x*11;
                dest=new Vector3(x,VolleyBall.Radius,s*Range(5.4f,7.65f));
                time=p.Air ? 1.15f : Range(1.23f,1.44f);
                spin=6; description="发球"; impact=.38f;
            }
            else if(block)
            {
                dest=new Vector3(b.x+Range(-1.36f,1.36f)+steer*s,VolleyBall.Radius,s*Range(.7f,3.5f));
                time=Range(.46f,.81f);
                spin=-9; description="拦网"; impact=1.3f;
            }
            else if(attack)
            {
                if(served && b.y>2.43f+VolleyBall.Radius) {Rules.Fault(id,"高于网口进攻发球");return;}
                bool tip=p.action==BeachAction.Tip;
                bool hard=High(p.action) && !tip && b.y>2.41f;
                float x;
                if(Bot(id))
                {
                    float opening=Players[2-2*team].feet.x+Players[3-2*team].feet.x;
                    x=Range(0,1)<.52f ? -Mathf.Sign(opening)*Range(1.2f,3.98f) : Range(-3.8f,3.8f);
                }
                else x=b.x*.54f+steer*s*3.1f+Face(p.yaw).x*5.1f;
                float depth=tip ? Range(1.75f,3.25f) : Range(4.4f,7.88f);
                dest=new Vector3(x,VolleyBall.Radius,s*depth);
                time=hard ? Mathf.Clamp((dest-b).magnitude/Range(13,18),.42f,.98f) : tip ? .82f : 1.48f;
                spin=hard ? 28 : -4;
                description=hard ? "扣球" : tip ? "轻拍" : "处理球";
                impact=hard ? 1.12f : tip ? .88f : .53f;
            }
            else
            {
                bool set=Rules.Touches==2;
                bool dig=p.action==BeachAction.Dive;
                dest=PartnerTarget(id,set,dig,steer,out time);
                float jitter=dig ? .47f : .115f;
                dest+=new Vector3(Range(-jitter,jitter),0,Range(-jitter,jitter));
                if(set && p.action==BeachAction.Set)
                {
                    // A small wrist correction remains possible. A late change
                    // of target cannot send a ball sideways through the shoulders.
                    var line=Flat(dest-b);
                    float heading=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
                    var course=Face(Mathf.MoveTowardsAngle(p.yaw,heading,9));
                    dest+=line.magnitude*course-line;
                    p.setHold=Clock+.21f;
                }
                description=dig ? "扑救" : set ? "二传" : "一传";
                impact=dig ? 1.22f : set ? .64f : .54f;
            }
            if ((attack || serve) && !block)
            {
                // Reserve height over the tape by slowing the shot at source.
                // No later in-flight steering, forced crossing or forced landing.
                for(int j=0;j<30;j++)
                {
                    var initial=VolleyBall.Aim(b,dest,time,true);
                    float fraction=Mathf.Abs(b.z)/Mathf.Max(.01f,Mathf.Abs(dest.z-b.z));
                    float travel=(1-Mathf.Exp(-.22f*time))*fraction;
                    float t=-Mathf.Log(Mathf.Max(.01f,1-travel))/.22f;
                    float height=b.y+VolleyBall.FeedTravel(initial,t,true).y;
                    if(height>(serve ? 2.89f : 2.66f) || time>1.75f) break;
                    time+=.027f;
                }
            }
            var v=VolleyBall.Aim(b,dest,time,true);
            Ball.Strike(b,v,Vector3.right*(s*spin));
            p.target=b;
            Announce(p,description,impact);
            Plan(attack || serve || block ? 1-team : team);
            if((attack || block) && Blocker<0)
            {
                // Retain an in-progress block as the first opposing action.
                for(int i=2-2*team;i<=3-2*team;i++)
                {
                    var other=Players[i];
                    if(other.action==BeachAction.Block && other.landAt>Clock && (Bot(i)||blocking))
                    {
                        other.turn=Hits;
                        if(Receiver==i) Receiver=i^1;
                    }
                }
            }
        }
    }
}
