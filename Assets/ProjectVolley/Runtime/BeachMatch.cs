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
            internal float brace, yaw, squat, jumpAt, jumpHeight, landAt, recover, meet;
            // WASD stays in the original player frame during a receiving pivot.
            internal float controlYaw, setYaw, yawSpeed, setHold, setLook, diveYaw;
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
                brace=yawSpeed=setLook=0; setHold=-10;
                jumpAt=landAt=recover=-1; takenOff=false;
                meet=-10; turn=-1;
            }
        }

        internal readonly BeachRules Rules=new BeachRules();
        internal readonly VolleyBall Ball=new VolleyBall { Beach=true };
        internal readonly Runner[] Players={ new Runner(0), new Runner(1), new Runner(2), new Runner(3) };
        internal bool Easy=true, Auto;
        internal Vector3? AuditServe;
        internal int Tick, PointNumber, Hits, Receiver, Blocker=-1, GoalTeam;
        internal float Clock => Tick*Dt;
        internal bool Tossed;
        internal bool Charging => charging;
        internal float Until => arrival-Clock;
        internal float UntilServe => tossMeet-Clock;
        internal bool Serving => !Rules.Live && !Rules.RallyOver;
        internal Vector3 Goal, Spot;
        internal float Pitch, Trim;
        internal bool Crossed;
        internal BeachAction Need;
        internal string Event,LastAction;
        internal int LastActor;
        internal float Strength;
        internal Action PoseStep;
        internal BeachPose[] Rigs;
        private float arrival,tossMeet,hitAt,blockAt,holdStart;
        private int sideOfBall;
        private bool charging,serveClick,blocking;
        private Vector3 blockPoint,attackBase;
        private float approachAt;
        private int front=-1;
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
            Receiver=Blocker=LastActor=front=-1;
            holdingRelease=0;
            GoalTeam=sideOfBall=Rules.ServingTeam;
            Tossed=serveClick=charging=blocking=Crossed=false;
            LastAction=Event=null; Need=BeachAction.Hold;
            arrival=tossMeet=99;
            for (int i=0;i<4;i++)
            {
                float s=Forward(i/2);
                float depth=i==Rules.Server ? 8.72f : i/2==Rules.ServingTeam ? 3.15f : 4.65f;
                Players[i].Reset(new Vector3(Lane(i)*1.78f,0,-depth*s),s>0 ? 0 : 180);
            }
            ResetControl();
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
                var runner=Players[Receiver];
                var line=Flat(Goal-runner.feet);
                runner.diveYaw=line.sqrMagnitude<.01f ? runner.yaw : Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
                if(Bot(Receiver)) Spot=Flat(Goal)-Face(runner.diveYaw)*Offset(Need).z;
            }
            arrival=Clock+eta;
            // Assign the front defender on transition, not on every change
            // of ball direction. A recent attacker is normally already there.
            int other=2-2*team;
            if(count==0 || front<other || front>other+1)
            {
                float depth0=Mathf.Abs(Players[other].feet.z);
                float depth1=Mathf.Abs(Players[other+1].feet.z);
                front=depth0<=depth1 ? other : other+1;
            }
            if(count==1)
            {
                // Open a lane outside the setter. Pick the base once so a
                // moving target cannot push the attacker to the sideline.
                int hitter=Receiver^1;
                var pos=Players[hitter].feet;
                float wing=Mathf.Abs(pos.x)>.5f ? Mathf.Sign(pos.x) : Lane(hitter);
                float width=Mathf.Clamp(Mathf.Abs(pos.x)+.61f,1.73f,3.28f);
                float depth=Mathf.Clamp(3.18f+.19f*(Mathf.Abs(pos.z)-3),3.08f,3.93f);
                attackBase=new Vector3(width*wing,0,-depth*Forward(team));
            }
            Blocker=-1;
            if (count==2 && High(Need))
            {
                // Leave roughly half a metre for the plant and the flight.
                // Start the last strides only when they can flow into takeoff.
                float run=Mathf.Max(0,Flat(Spot-Players[Receiver].feet).magnitude-.54f);
                float peak=Mathf.Clamp(Mathf.Sqrt(14*run+3.38f),2.6f,4.7f);
                float duration=(2*peak-2.6f)/14+Mathf.Max(0,run-1.336f)/4.7f;
                approachAt=arrival-.51f-duration;
                blockPoint=new Vector3(Goal.x*.91f,2.7f,.29f*Forward(team));
                var baseSpot=Stance(blockPoint,BeachAction.Block,1-team);
                int pick=front;
                if(Cost(pick,baseSpot)>4.9f*eta && Cost(pick^1,baseSpot)+1<Cost(pick,baseSpot))
                    pick=front=pick^1;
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
            bool approach=p.id==Receiver && Need==BeachAction.Set && Until<.96f && Until>-.11f &&
                (Bot(p.id) || Flat(Spot-p.feet).magnitude<.88f+Mathf.Max(0,Until)*4.7f);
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
                p.yaw=Mathf.MoveTowardsAngle(p.yaw,p.controlYaw,Dt*(Bot(p.id) ? 310 : 420));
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
            RememberLimbs();
            int nets=Ball.NetHits;
            if (tossing && !Tossed) Hold(Players[server]);
            else Ball.Step(Dt);
            PoseStep?.Invoke();
            if (tossing)
            {
                if(Tick>600) Rules.Fault(server,"发球超时");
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
                if(TryLimbBounce(from,nets)) return;
                Rules.Land(Ball.FirstLanding.x,Ball.FirstLanding.z);
                return;
            }
            var ball=Ball.Position;
            if(!CheckCourt(from,ball,nets!=Ball.NetHits)) return;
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
            if(TryLimbBounce(from,nets)) return;
            if (Rigs==null && !Rules.RallyOver && Clock-hitAt>.18f) BodyBounce();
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
            if(High(act))
            {
                // Place impact on a physics sample before the arm starts
                // swinging. A 5 ms overshoot at the fingertips is several cm.
                float scheduled=Mathf.Round(at/Dt)*Dt;
                float dt=scheduled-at;
                float flight=Mathf.Max(0,at-Clock);
                var incoming=Ball.Velocity*Mathf.Exp(-.22f*flight);
                incoming.y-=9.81f*(1-Mathf.Exp(-.22f*flight))/.22f;
                point+=incoming*dt;
                at=scheduled;
            }
            Wind(p,act,at,point);
            p.turn=Hits;
            if(act==BeachAction.Dive) p.recover=at+1.16f;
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
                    // Plant braking is integrated on the sand, before liftoff.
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
                if(Bot(p.id))
                {
                    bool brace=p.id!=front && p.id/2!=GoalTeam && High(Need) &&
                        Until<.26f && Until>0 && Rules.Live;
                    p.brace=Mathf.MoveTowards(p.brace,brace ? .46f : 0,Dt*(brace ? 2.3f : 3.8f));
                    p.squat=Mathf.Max(p.squat,p.brace);
                }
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
            float tail=p.action==BeachAction.Dive ? 1.29f : p.action==BeachAction.Block ? .28f : .54f;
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
            if(p.landAt>Clock && Clock>=p.jumpAt-.105f)
            {
                // No single-frame loss of horizontal momentum at liftoff.
                float remaining=Mathf.Max(0,p.jumpAt-Clock);
                if(Bot(p.id) && p.id==Receiver && High(Need) && Until>.18f)
                {
                    float hang=Mathf.Max(.1f,Until-remaining);
                    var carry=(Flat(Spot-p.feet)-Flat(p.velocity)*(.5f*remaining))/(hang+.5f*remaining);
                    intent=Vector3.ClampMagnitude(carry,1.42f);
                }
                else intent*=.27f;
                limit=19f;
            }
            if(p.action==BeachAction.Dive && p.recover>Clock)
            {
                // Move through the reach. Brake progressively as the chest,
                // thighs and feet load the sand, rather than before contact.
                float age=Clock-p.meet;
                if(age>-.17f)
                {
                    if(age<.065f)intent=Flat(p.velocity);
                    else intent=Vector3.zero;
                    limit=Mathf.Lerp(3.6f,10,Mathf.InverseLerp(.065f,.23f,age));
                }
            }
            // Leave room for the head and the forward lean on the last
            // stride. Dissipate forward speed while there is still support.
            float side=Forward(p.id/2);
            float room=Mathf.Max(0,-side*p.feet.z-.57f);
            if(side*intent.z>0)
                intent.z=side*Mathf.Min(side*intent.z,Mathf.Sqrt(21f*room));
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
                    // A late ball behind the hips is a chase, not a
                    // backwards dive. Plant only after the turn is viable.
                    if(act!=BeachAction.Dive || !p.Air && p.landAt<Clock-.07f && left>.20f &&
                        (Mathf.Abs(p.feet.z)>1.05f || Face(p.diveYaw).z*s<.42f) && Vector3.Angle(Face(p.yaw),Flat(Goal-p.feet))<76)
                        Prepare(p,act,Clock+left,block ? blockPoint : Goal);
                }
            }
            else if (team==GoalTeam && Rules.LastTeam!=team)
                goal=new Vector3(Lane(id)*1.37f,0,-2.35f*s);
            else if(team==GoalTeam && Rules.Touches==1)
                goal=attackBase;
            else if(team==GoalTeam)
            {
                // Protect a stuffed attack from inside the hitting shoulder.
                float x=Goal.x-Mathf.Clamp(Goal.x*.67f,-1.48f,1.48f);
                goal=new Vector3(x,0,-s*Mathf.Clamp(Mathf.Abs(Goal.z)+1.42f,2.27f,3.34f));
            }
            else if(id==front)
            {
                float x=Rules.LastTeam==GoalTeam && Rules.Touches==1 ? attackBase.x : Ball.Position.x;
                float depth=Rules.Touches==2 ? 1.55f : 1.14f;
                goal=new Vector3(Mathf.Clamp(.78f*x,-2.85f,2.85f),0,-depth*s);
            }
            else
            {
                float x=Blocker>=0 ? -.42f*blockPoint.x : .23f*Goal.x;
                goal=new Vector3(Mathf.Clamp(x,-2.35f,2.35f),0,-4.91f*s);
            }
            float speed=take || block ? 5.25f : 3.8f;
            if ((Clock<hitAt+.09f || Clock<p.setHold) && !block) goal=p.feet;
            Vector3 desired=Approach(p,goal,speed);
            if(take && High(Need) && !p.Air && p.landAt<=Clock && Until>.34f)
            {
                var run=Flat(goal-p.feet);
                if(Clock<approachAt)desired=Vector3.zero;
                else if(run.magnitude>.54f)
                    desired=run.normalized*Mathf.Min(4.7f,Mathf.Sqrt(6.76f+26.6f*(run.magnitude-.54f)));
            }
            if(take && Need==BeachAction.Dive && p.turn==Hits && Until>.17f)
            {
                var line=Face(p.diveYaw);
                desired=Vector3.ClampMagnitude(Flat(goal-p.feet)/Mathf.Max(.17f,Until),4.4f);
                if(Vector3.Dot(line,desired)<0)desired=Vector3.zero;
            }
            if(p.recover>Clock && p.meet<Clock) desired=Vector3.zero;
            Drive(p,desired);
            float turn=take || block || p.action!=BeachAction.Ready ? 0 :
                Mathf.Clamp(Mathf.Atan2((Ball.Position.x-p.feet.x)*s,Mathf.Max(1,Mathf.Abs(Ball.Position.z-p.feet.z)))*Mathf.Rad2Deg,-46,46);
            bool chase=take && Need==BeachAction.Dive || p.action==BeachAction.Dive && Clock-p.meet<.47f;
            p.controlYaw=chase ? p.diveYaw : (s>0 ? 0 : 180)+turn;
        }
        private float holdingRelease;
        private void Human(Runner p,MotionInput input)
        {
            float s=Forward(0);
            ReadLook(p,input);
            if (input.JumpDown && p.recover<Clock && !p.Air && p.landAt<Clock-.09f)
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
            var intent=Movement(p,input);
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
            if(act==BeachAction.Dive && (p.Air || p.landAt>=Clock-.07f ||
                Vector3.Angle(Face(p.yaw),Flat(Goal-p.feet))>100))return;
            if(act==BeachAction.Dive && Mathf.Abs(p.feet.z)<1.05f && Face(p.yaw).z*s>.42f)return;
            if(act==BeachAction.Dive)charging=false;
            float at=arrival;
            Vector3 target=Goal;
            if(GoalTeam!=0 || (act!=Need && !(High(act)&&High(Need))))
            {
                target=Forecast(Offset(act).y+(High(act) ? .6f : 0),out float dt);
                at=dt+Clock;
            }
            float lead=High(act) ? .21f : act==BeachAction.Dive ? .26f : .15f;
            bool prepared=VisualReady(p) && (Need==act || High(Need) && High(act));
            float windup=prepared ? .038f : act==BeachAction.Dive ? .135f : High(act) ? .122f : .091f;
            float when=Mathf.Clamp(at,Clock+Mathf.Max(windup,Easy ? .028f : .061f),Clock+lead+(Easy ? .31f : .082f));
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
                float early=High(p.action) ? .0001f : p.action==BeachAction.Pass ? .032f : .017f;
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
            // A block in the actual game requires a swept contact with the rig.
            if(act==BeachAction.Block)return false;
            return Gap(p)<(act==BeachAction.Set ? .236f : act==BeachAction.Pass ? .182f : .213f);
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
            LastAction=name;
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
                if(!Rules.Serve(id,mark.z*Forward(team)>-8.14f || Mathf.Abs(mark.x)>3.9f,Tick/120f)) return;
                if(!ServicePositions(id))return;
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
                // A controllable high first pass gives the partner time to get
                // under it. Only set the initial velocity, never steer in flight.
                if(!set && !dig && Bot(id))time=Mathf.Max(time,1.91f);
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
            var v=serve && AuditServe.HasValue ? AuditServe.Value : VolleyBall.Aim(b,dest,time,true);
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
