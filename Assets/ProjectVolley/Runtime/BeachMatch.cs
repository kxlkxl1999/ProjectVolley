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
            internal Vector3 feet, velocity, target, takeoff, attackTo;
            internal float caution, shotYaw, platformDrive, platformTurn, chestTilt, chestDrop;
            internal float brace, yaw, squat, jumpAt, jumpHeight, landAt, recover, meet;
            // WASD stays in the original player frame during a receiving pivot.
            internal float controlYaw, setYaw, yawSpeed, setHold, setLook, diveYaw;
            internal int turn;
            internal BeachAction action;
            internal bool takenOff,quickSet,powerAttack;
            internal bool Air => feet.y>0;
            internal void Reset(Vector3 start, float facing)
            {
                feet=target=takeoff=start;
                velocity=attackTo=Vector3.zero;
                shotYaw=platformDrive=platformTurn=0;
                chestTilt=chestDrop=0;
                action=BeachAction.Ready;
                yaw=controlYaw=setYaw=facing; squat=0;
                brace=yawSpeed=setLook=0; setHold=-10;
                jumpAt=landAt=recover=-1; takenOff=false;
                meet=-10; turn=-1;quickSet=powerAttack=false;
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
        internal float Pitch, Trim, PassDrive, AppliedTrim, AppliedDrive;
        internal bool Crossed;
        internal BeachAction Need;
        internal string Event,LastAction;
        internal int LastActor;
        internal float Strength;
        internal Action PoseStep;
        internal BeachPose[] Rigs;
        private float arrival,tossMeet,hitAt,blockAt,holdStart;
        private int tossStart;
        private Vector3 serviceLine;
        private float serviceHeading,serviceDuration;
        internal const int LiftTicks=14;
        internal const float LiftTime=Dt*LiftTicks;
        internal const float LiftHeight=.277f;
        internal bool Lifting=>Serving && Tossed && Tick-tossStart<LiftTicks;
        private int sideOfBall;
        private bool charging,serveClick,blocking;
        private Vector3 blockPoint,attackBase;
        private Vector3? setterCover;
        private float approachAt;
        private int front=-1, returning=-1, returnWing;
        private System.Random random;
        private int draws;
        internal int OpeningDraw { get; private set; }
        internal float Forward(int team) => (team==0)!=Rules.Swapped ? 1 : -1;
        internal int Side(float z) => z*Forward(0)<0 ? 0 : 1;
        internal static Vector3 Flat(Vector3 v) => new Vector3(v.x,0,v.z);
        internal static Vector3 Face(float yaw) => Quaternion.Euler(0,yaw,0)*Vector3.forward;
        private static Vector3 Right(float yaw) => Quaternion.Euler(0,yaw,0)*Vector3.right;
        private float Range(float lo,float hi)
        {
            draws++;
            return Mathf.Lerp(lo,hi,(float)random.NextDouble());
        }
        private bool Bot(int id) => id!=0 || Auto;
        private float Lane(int id) => (id%2==0 ? -1 : 1)*Forward(id/2);
        private static bool High(BeachAction a) => a==BeachAction.Spike || a==BeachAction.Tip;
        internal static Vector3 Offset(BeachAction a)
        {
            switch(a)
            {
                case BeachAction.Hold:return new Vector3(-.15f,1.38f,.57f);
                case BeachAction.Dive:return new Vector3(0,.29f,.98f);
                case BeachAction.Set:return new Vector3(0,2.08f,.34f);
                case BeachAction.Serve:case BeachAction.Spike:case BeachAction.Tip:
                    return new Vector3(.21f,2.29f,.42f);
                case BeachAction.Block:return new Vector3(0,2.30f,.37f);
                default:return new Vector3(0,.91f,.512f);
            }
        }

        internal void Begin(bool quick, bool easy, int server=0, int seed=901,bool swapped=false)
        {
            Rules.Reset(quick,server,swapped);
            Easy=easy; random=new System.Random(seed); draws=0; PointNumber=0;
            Reset();
        }

        internal void Reset()
        {
            if (Rules.MatchOver) return;
            if (Rules.RallyOver) Rules.NextRally();
            PointNumber++;
            // Keep the match RNG stream intact, but allow an isolated
            // rally to be reconstructed without replaying earlier points.
            OpeningDraw=draws;
            Tick=Hits=0;
            frontRead=queuedSave=receiveFlight=-1;
            partnerRead=-1;
            releasedHit=clearedReception=-1;
            impactNetHits=0;
            Pitch=Trim=PassDrive=AppliedTrim=AppliedDrive=Strength=0;
            hitAt=-5;
            returning=-1;
            setterCover=null;
            partnerRead=reboundPlay=-1;
            playerLane=false;
            Receiver=Blocker=LastActor=front=-1;
            holdingRelease=0;
            jumpClaim=-1;queuedStroke=0;
            GoalTeam=sideOfBall=Rules.ServingTeam;
            OutsideLane=0;
            anticipateChase=false;
            fullyAcross=false;
            Tossed=serveClick=charging=blocking=Crossed=false;
            StrictNetTest=false;
            LastAction=Event=MissAdvice=null; NetTouch=pendingNet=null; Impact=null; brushes.Clear(); Need=BeachAction.Hold;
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
            // While supported, the ball shares the motion of the palm.
            var carried=Tick>0 ? (p.target-Ball.Position)/Dt : Vector3.zero;
            Ball.Launch(p.target,carried,Vector3.zero,true);
        }

        // Sample one free arc using the identical flight integrator as the live ball.
        // The receiver can see the flight but cannot alter its landing or catch it remotely.
        private readonly VolleyBall preview=new VolleyBall{Beach=true};
        private bool outsideForecast,anticipateChase;
        private Vector3 Forecast(float height,out float dt)
        {
            outsideForecast=false;
            preview.PredictFrom(Ball);
            Vector3 a=Ball.Position;
            dt=0;
            for(int i=0;i<180;i++)
            {
                preview.Step(3*Dt);
                var b=preview.Landed ? preview.FirstLanding : preview.Position;
                if(a.z*b.z<=0 && a.z!=b.z)
                {
                    float cross=Mathf.InverseLerp(a.z,b.z,0);
                    if(ExternalSpace(Vector3.Lerp(a,b,cross)))
                        outsideForecast=true;
                }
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
        // Approach the return from behind the ball, on the far side of
        // the post. The player still has to reach it with a real forearm.
        private void ChaseOutside(int team)
        {
            int wing=OutsideLane;
            float f=Forward(team);
            Goal=Forecast(.91f,out float eta);
            Need=BeachAction.Pass;
            Spot=Flat(Goal)+Vector3.forward*(f*Offset(Need).z);
            Spot.x=wing*Mathf.Max(4.47f,wing*Spot.x);
            if(Mathf.Abs(Spot.z)<.82f)Spot.x=wing*Mathf.Max(5.42f,wing*Spot.x);
            int first=team*2;
            Receiver=Rules.LastBlock ? (Cost(first,Spot)<Cost(first+1,Spot) ? first : first+1) : Rules.LastPlayer^1;
            Blocker=-1;
            attackBase=new Vector3(wing*3.58f,0,-2.62f*f);
            arrival=Clock+eta;
        }

        private void ReadNet() => Plan(-1);

        private void Plan(int team)
        {
            setterCover=null;
            anticipateChase=false;
            partnerRead=reboundPlay=-1;
            playerLane=false;
            // A mesh rebound has no assigned side yet. An accidental third
            // contact can also fall short or carry over to the opposition.
            // In either case read the flight before assigning a new chase.
            if(team<0 || team==Rules.LastTeam && Rules.Touches>=3)
            {
                var drop=Forecast(.35f,out _);
                team=Ball.OnMesh && Ball.Velocity.y<=0 ? sideOfBall : Side(drop.z);
                if(team==Rules.LastTeam && (Rules.LastServe || Rules.Touches>=3))
                {
                    Receiver=Blocker=-1;
                    GoalTeam=1-team;
                    Need=BeachAction.Hold;
                    arrival=Clock;
                    Goal=drop;
                    return;
                }
            }
            GoalTeam=team;
            int count=Rules.LastTeam==team ? Rules.Touches : 0;
            if(OutsideLane!=0 && count==1){ChaseOutside(team);return;}
            Need=count==1 ? BeachAction.Set : count==2 ? BeachAction.Spike : BeachAction.Pass;
            Goal=Forecast(count==2 ? 2.842f : Offset(Need).y,out float eta);
            if(!Auto && team==0 && count==0 && Rules.LastTeam==1 && OutsideLane==0)
                ReadPartnerFlight(eta);
            // On a shallow rebound the "forecast" can be the top of an
            // arc which never reaches the setting window. Drop underneath
            // for a forearm set instead of forcing a high finger pass.
            bool low=Need==BeachAction.Set && (Goal.y<2.06f || preview.Velocity.y>-2.05f);
            // A deflected second ball can peak at waist height.
            // Preserve the third touch but plan a forearm free ball
            // if there is no overhead contact or take-off window.
            if(High(Need) && (Goal.y<2.54f || eta<.345f))low=true;
            if (low || eta<.18f && count>0 || OutsideLane!=0 && count==2)
            {
                Need=BeachAction.Pass;
                Goal=Forecast(.91f,out eta);
            }
            Spot=Stance(Goal,Need,team);
            int a=team*2;
            Receiver=Rules.LastTeam==team && !Rules.LastBlock ? Rules.LastPlayer^1 :
                Cost(a,Spot)<=Cost(a+1,Spot) ? a : a+1;
            if(partnerRead==Hits && !PartnerLeavesOut && DirectLane(Spot,Players[0]))
                GivePlayerPass(Spot);
            if(Need==BeachAction.Set) SetStance();
            float behind=Cost(Receiver,Spot)-Mathf.Max(0,eta-.19f)*4.55f;
            if ((behind>.62f || eta<.18f) && Need!=BeachAction.Pass)
            {
                Need=BeachAction.Pass;
                Goal=Forecast(.91f,out eta);
                Spot=Stance(Goal,Need,team);
                behind=Cost(Receiver,Spot)-Mathf.Max(0,eta-.19f)*4.55f;
            }
            if(count==1 && Need==BeachAction.Pass && Bot(Receiver) && !outsideForecast)
            {
                // Backing straight through a shanked pass puts the ball in
                // the runner's ribs. Leave space on the incoming side for
                // the platform, then recheck the cost of that last step.
                float f=Forward(team);
                float retreat=f*(Players[Receiver].feet.z-Goal.z);
                if(retreat>.55f)
                {
                    var from=Ball.Position-Goal;
                    float side=Mathf.Atan2(f*from.x,Mathf.Max(.5f,f*from.z))*Mathf.Rad2Deg;
                    float open=Mathf.Clamp(side,-64,64)*Mathf.InverseLerp(.55f,1.75f,retreat);
                    Spot=Flat(Goal)-f*Face(open)*Offset(Need).z;
                    behind=Cost(Receiver,Spot)-Mathf.Max(0,eta-.19f)*4.55f;
                }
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
            ReadBlockCover();
            // Read the shank while it is still on our side. Its projected
            // second contact can be below the tape beyond the post. Only
            // the actual crossing grants the right to retrieve it there.
            anticipateChase=count==1 && outsideForecast && Goal.z*Forward(team)>0;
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
                if(SetterLane)attackBase=OpenSetterLane(attackBase);
                if(!Auto && team==1 && !anticipateChase)
                {
                    // Allow a front player to read the set before asking
                    // the back defender to cross their approach.
                    var player=Players[0];
                    bool tracking=Mathf.Abs(player.feet.z)<2.25f && player.recover<=Clock &&
                        (attackBase.x-player.feet.x)*player.velocity.x>.65f;
                    front=tracking || PlayerAtNet(attackBase.x) ? 0 : 1;
                }
            }
            Blocker=-1;
            if (count==2 && High(Need))
            {
                if(!Auto && Receiver==0 && OutsideLane==0 && returning!=1)
                    setterCover=ClearAttackApproach();
                // Leave roughly half a metre for the plant and the flight.
                // Start the last strides only when they can flow into takeoff.
                float run=Mathf.Max(0,Flat(Spot-Players[Receiver].feet).magnitude-.54f);
                float peak=Mathf.Clamp(Mathf.Sqrt(14*run+3.38f),2.6f,4.7f);
                float duration=(2*peak-2.6f)/14+Mathf.Max(0,run-1.336f)/4.7f;
                approachAt=arrival-.51f-duration;
                // A set going across outside an antenna is not a
                // playable attack window on the far side of the post.
                // Wide hitters still get a defender inside the antenna
                // if they can play the ball before it crosses.
                if(outsideForecast && Goal.z*Forward(team)>0)return;
                blockPoint=new Vector3(Mathf.Clamp(Goal.x*.91f,-3.6f,3.6f),2.7f,.29f*Forward(team));
                var baseSpot=Stance(blockPoint,BeachAction.Block,1-team);
                int pick=front;
                if(Cost(pick,baseSpot)>4.9f*eta && Cost(pick^1,baseSpot)+1<Cost(pick,baseSpot))
                    pick=front=pick^1;
                if(Cost(pick,baseSpot)<4.9f*eta && Range(0,1)<.81f)
                {
                    Blocker=pick;
                    blockPoint.x=Mathf.Clamp(blockPoint.x+Range(-.36f,.36f),-3.64f,3.64f);
                    blockAt=arrival+.095f+Range(-.09f,.08f);
                }
                // Consume the usual defensive draws before overriding the
                // home assignment. A forced block must not reroll the shot.
                if(!Auto && team==1)AssignPartnerBlock();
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

        // Once the last takeoff window has passed, a grounded hitter
        // can't spike an overhead ball. Chase it down to a real platform
        // contact. A setter arriving over a sliding partner may also
        // need a forearm pass, with another fraction of a second to plant.
        private void ReadLowCover()
        {
            if(Receiver<0 || !Bot(Receiver) || !Rules.Live || OutsideLane!=0 ||
                Until>.40f || Until<0 || Rules.LastTeam!=Receiver/2)return;
            var p=Players[Receiver];
            if(p.turn==Hits || p.Air || p.landAt>Clock)return;
            var mate=Players[Receiver^1];
            bool late=High(Need) && Until<=.34f && Goal.y>2.46f && Rules.Touches==2;
            bool crowded=Need==BeachAction.Set && Sliding(mate) && Rules.Touches==1 &&
                Flat(Spot-mate.feet).sqrMagnitude<.81f*.81f && Flat(p.feet-Spot).sqrMagnitude>.48f*.48f;
            // After an own block the setter may still be running away
            // from the partner. If the ball is behind the intended set
            // shoulder, take the extra descent time for a forearm save.
            bool recoverBlock=Need==BeachAction.Set && Rules.LastBlock && Rules.LastPlayer==Receiver &&
                Clock-p.landAt<.28f && Vector3.Dot(Face(p.setYaw),Flat(Goal-p.feet))<-.56f;
            if(!late && !crowded && !recoverBlock)return;
            var reach=Forecast(.91f,out float dt);
            if(dt<.14f || reach.z*Forward(Receiver/2)>0)return;
            Need=BeachAction.Pass;
            Goal=reach;
            Spot=Stance(Goal,Need,Receiver/2);
            arrival=Clock+dt;
            Blocker=-1;
        }

        // A blocker who missed the ball can cover the short return after
        // landing. Don't steal a ball from a player already making a play.
        private void ReadShortBall(MotionInput input=default)
        {
            if(!Auto && Rules.Live && GoalTeam==1 && Rules.LastTeam==1 && Rules.Touches==2 &&
                Blocker==0 && High(Need) && Until>.4f && !PlayerAtNet(blockPoint.x))
                AssignPartnerBlock();
            if(!Auto && Rules.Live && GoalTeam==0 && Rules.LastTeam==1 && partnerRead==Hits)
            {
                CoverFirstBall(input);
                return;
            }
            if(Auto || !Rules.Live || Receiver<0 || GoalTeam==Rules.LastTeam ||
                OutsideLane!=0 || Rules.LastServe || Blocker>=0 || Until<.29f ||
                (Need!=BeachAction.Pass && Need!=BeachAction.Dive))return;
            var cover=Players[Receiver^1];
            if(!Bot(cover.id) || cover.turn!=Hits || cover.landAt>Clock ||
                Clock-cover.landAt>.26f || Players[Receiver].turn==Hits)return;
            float distance=Flat(Spot-cover.feet).magnitude;
            if(distance+.55f>=Flat(Spot-Players[Receiver].feet).magnitude ||
                distance>.42f+4.4f*(Until-.21f))return;
            Receiver=cover.id;
            cover.turn=-1;
            Need=BeachAction.Pass;
            Spot=Stance(Goal,Need,GoalTeam);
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
            // An airborne player can follow a deflection with the eyes,
            // but cannot pivot both feet to run after it until landing.
            // The articulated balance solve handles internal rotations
            // and actual ball impulses independently of control yaw.
            if(p.Air)
            {
                p.yawSpeed=0;
                return;
            }
            if(p.id==Rules.Server && !Bot(p.id) &&
                (Serving && (Tossed || p.action==BeachAction.Hold) ||
                 Hits==1 && p.action==BeachAction.Serve && Clock-hitAt<.34f))
            {
                // Looking back is immediate. A server's feet, torso and
                // outstretched hand need time to brake and turn together.
                // Use the remaining angular stopping distance on approach.
                const float brake=3150;
                float error=Mathf.DeltaAngle(p.yaw,p.controlYaw);
                float speed=Mathf.Min(352,Mathf.Sqrt(2*brake*Mathf.Abs(error)));
                float desired=Mathf.Clamp(22*error,-speed,speed);
                p.yawSpeed=Mathf.MoveTowards(p.yawSpeed,desired,Dt*brake);
                p.yaw+=Dt*p.yawSpeed;
            }
            else if(!Serving && p.id==Rules.Server && Bot(p.id) && Hits==1 && Clock-hitAt<.63f)
            {
                // Do not spin both planted feet back to the centre line
                // one tick after the strike. Reorient through the first
                // returning steps, while the eyes are free to track.
                float t=Mathf.SmoothStep(0,1,(Clock-hitAt-.075f)/.27f);
                float aim=Mathf.LerpAngle(serviceHeading,p.controlYaw,t);
                p.yaw=Mathf.SmoothDampAngle(p.yaw,aim,ref p.yawSpeed,.135f,300f,Dt);
            }
            else if(!Bot(p.id) && Rules.Live && p.id==Receiver && GoalTeam==0 &&
                Need==BeachAction.Pass && OutsideLane==0 && p.turn==Hits && (p.action==Need || p.action==BeachAction.HighPass) &&
                Until<=StepTime && Until>=0)
            {
                // Pivot the trunk towards a lateral platform. Player input
                // and camera keep their original headings. Track the last
                // stride so that a runner centred at impact stays square.
                float stride=Easy && Rules.LastTeam!=0 ? .23f : .105f;
                var to=Flat(Goal-p.feet)-Flat(p.velocity)*Mathf.Min(stride,Until);
                var relative=Quaternion.Euler(0,-p.controlYaw,0)*to;
                float turn=Mathf.Atan2(relative.x,Mathf.Max(.24f,relative.z))*Mathf.Rad2Deg;
                float weight=Mathf.InverseLerp(.08f,.33f,Mathf.Abs(relative.x));
                float aim=p.controlYaw+Mathf.Clamp(turn,-48,48)*weight;
                p.yaw=Mathf.SmoothDampAngle(p.yaw,aim,ref p.yawSpeed,.096f,355,Dt);
            }
            else if(present || p.setLook>0 || Mathf.Abs(p.yawSpeed)>.2f || p.landAt>Clock-.14f ||
                OutsideLane==0 && Bot(p.id) && p.id==Receiver && Rules.LastTeam==p.id/2 && Rules.Touches==1 &&
                (Need==BeachAction.Set || Need==BeachAction.Pass))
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
                if(Tick==1)ChooseService(Players[server]);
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
            if(Need==BeachAction.Set && (Auto || Receiver!=1 || Until>.31f)) SetStance();
            ReadLowCover();
            ReadShortBall(input);
            for (int i=0;i<4;i++)
            {
                var p=Players[i];
                if (Bot(i)) Think(p); else Human(p,input);
                FacePlay(p);
                Move(p);
                AimSwing(p);
            }
            Separate(0,1); Separate(2,3);
            CheckSwingSpace();
            Vector3 from=Ball.Position;
            RememberLimbs();
            int nets=Ball.NetHits;
            if (tossing && !Tossed) Hold(Players[server]);
            else if(Lifting)Lift(Players[server]);
            else Ball.Step(Dt);
            PoseStep?.Invoke();
            ContinueStrikeRecoil();
            if(!tossing)FindPlayingContact();
            if(!tossing && Ball.SplitFlight && TryLimbBounce(from,nets,true))return;
            if(pendingNet!=null && Ball.SplitFlight && !BeforeNet(Ball.SplitTime) && CallNetFault())return;
            if(Ball.HitRod){Rules.Fault(tossing ? server : Rules.LastPlayer,"触标志杆");return;}
            if(Ball.HitPost){Rules.Fault(tossing ? server : Rules.LastPlayer,"触网柱");return;}
            if (tossing)
            {
                if(Tick>600) Rules.Fault(server,"发球超时");
                else if(Tossed)
                {
                    if(serveClick)TryLimbBounce(from,nets);
                    if(!Rules.Live && (Ball.Landed || Clock>tossMeet+.48f)) Rules.Fault(server,"抛球后未击中");
                }
                return;
            }
            if (Ball.Landed)
            {
                if(TryLimbBounce(from,nets) || CallNetFault()) return;
                FloorDecision();
                return;
            }
            var ball=Ball.Position;
            if(!CheckCourt(from,ball,nets!=Ball.NetHits)) return;
            if (nets!=Ball.NetHits)
            {
                Event="触网";
                ReadNet();
            }
            if(!TryLimbBounce(from,nets))CallNetFault();
        }

        // The ball is dead for scoring only. Finish the existing trajectories
        // without new input or extra points. A stray rebound is still physical.
        internal void FollowThrough()
        {
            Tick++;
            LastActor=Receiver=Blocker=-1;
            Event=null;
            charging=false;
            foreach(var p in Players)
            {
                if(p.jumpAt>Clock && !p.takenOff) p.jumpAt=p.landAt=-1;
                Drive(p,RecoveryStep(p));
                FacePlay(p);
                Move(p);
            }
            Separate(0,1); Separate(2,3);
            RememberLimbs(true);
            if(Tossed) Ball.Step(Dt);
            else Hold(Players[Rules.Server]);
            PoseStep?.Invoke();
            ContinueStrikeRecoil();
            if(Tossed && Rigs!=null)
            {
                SupportDiver();
                if(nearBall!=0)LooseContact();
            }
        }

        private void ChooseService(Runner p)
        {
            // Read the lane *before* the toss. The shoulder is offset from
            // the body axis, so the server lines up through the hitting hand.
            float s=Forward(p.id/2);
            float x=Bot(p.id) ? (PointNumber%3==0 ? -1 : 1)*Range(.7f,3.27f) : p.feet.x;
            serviceLine=new Vector3(x,VolleyBall.Radius,s*Range(5.4f,7.65f));
            serviceDuration=Range(1.23f,1.44f);
            var lane=Flat(serviceLine-p.feet);
            float aim=Mathf.Atan2(lane.x,lane.z)-Mathf.Asin(.21f/Mathf.Max(.5f,lane.magnitude));
            serviceHeading=aim*Mathf.Rad2Deg;
        }

        // The practice opponent commits during the wind-up. Keep the lob
        // and roll shot for readable rallies, with real hits to read at net.
        private const float PowerShare=.30f;
        internal const float RollPace=.50f;
        private bool TrainingOpponent(Runner p) => !Auto && p.id>=2;
        private bool EasySpike(Runner p) => Easy && !Bot(p.id) && p.action==BeachAction.Spike;
        private float ReachError(Runner p,Vector3 aim)
        {
            var reach=Quaternion.Euler(0,-p.yaw,0)*(aim-p.feet-Flat(p.velocity)*Mathf.Clamp(p.meet-Clock,0,.35f));
            float depth=Mathf.Abs(reach.z-.42f);
            float side=Mathf.Abs(reach.x-.21f);
            float turn=1-Face(p.yaw).z*Forward(0);
            float error=Mathf.Max(Mathf.InverseLerp(.09f,.28f,depth),Mathf.InverseLerp(.14f,.40f,side));
            error=Mathf.Max(error,Mathf.InverseLerp(.22f,.52f,turn));
            return Mathf.Max(error,Mathf.InverseLerp(2.79f,2.46f,aim.y));
        }

        // Evaluate the release once, with drag, spin, the tape and the antenna.
        // A poor reach trades speed for clearance. A good arm contact keeps its
        // natural velocity whenever it already puts the ball in court.
        private readonly VolleyBall shotTrial=new VolleyBall { Beach=true };
        private bool InsideShot(Vector3 b,Vector3 velocity,Vector3 spin)
        {
            shotTrial.Launch(b,velocity,spin,true);
            shotTrial.Step(2.6f);
            Vector3 mark=shotTrial.FirstLanding;
            float z=mark.z*Forward(0);
            return shotTrial.Landed && !shotTrial.HitPost && !shotTrial.HitRod && shotTrial.NetHits==0 &&
                Mathf.Abs(mark.x)<3.84f && z>.35f && z<7.68f;
        }
        private void EaseRelease(Runner p,ContactEvent c,Vector3 dest,float time,ref Vector3 v,ref Vector3 spin)
        {
            float error=Mathf.Max(p.caution,ReachError(p,c.point));
            if(error<.18f && InsideShot(c.point,v,spin))return;
            float amount=Mathf.Max(.38f,error);
            dest.x=Mathf.Clamp(dest.x,-3.12f,3.12f);
            dest.z=Forward(0)*Mathf.Clamp(dest.z*Forward(0),4.1f,6.25f);
            float flight=Mathf.Max(time,Mathf.Lerp(.62f,1.18f,amount));
            var roll=Vector3.ClampMagnitude(spin,Mathf.Lerp(16,9,amount));
            for(int i=0;i<10;i++)
            {
                var send=VolleyBall.Aim(c.point,dest,flight,true);
                if(InsideShot(c.point,send,roll))
                {
                    v=send;
                    spin=roll;
                    c.assisted=true;
                    return;
                }
                flight+=.068f;
            }
        }

        internal float ServicePace(Runner p)
        {
            if(EasySpike(p))return Mathf.Lerp(1,.61f,p.caution);
            if(TrainingOpponent(p) && High(p.action))
                return p.action==BeachAction.Tip ? .76f : p.powerAttack ? .86f : RollPace;
            if(!Auto && p.id==1 && p.action==BeachAction.Spike)return .82f;
            if(p.action!=BeachAction.Serve || serviceDuration<=0)return 1;
            var line=Flat(p.attackTo-p.target);
            VolleyBall.Weights(p.Air ? 1.15f : serviceDuration,true,out float carry,out _);
            float speed=line.magnitude/carry;
            return Mathf.Clamp(1+.066f*(speed-12.85f),.90f,1.12f);
        }

        private Vector3 ServeLine(Runner p,Vector3 ball)
        {
            if(Bot(p.id))return serviceLine;
            var target=serviceLine;
            float f=Forward(p.id/2);
            var facing=Face(p.yaw);
            float ahead=Mathf.Max(.1f,Mathf.Abs(target.z-ball.z));
            target.x=ball.x+f*Trim*3.6f+ahead*facing.x/Mathf.Max(.35f,f*facing.z);
            return target;
        }

        private void Toss(Runner server)
        {
            Tossed=true;
            var end=server.feet+Quaternion.Euler(0,server.yaw,0)*new Vector3(.21f,2.29f,.50f);
            tossStart=Tick;
            tossMeet=Clock+.88f;
            server.action=BeachAction.Ready;
            server.target=end;
            Event="抛球";
        }

        private void Lift(Runner server)
        {
            // Start with the supported ball. Accelerate together for a
            // fraction of a second, then release into unforced flight.
            int n=Tick-tossStart+1;
            float t=n/(float)LiftTicks;
            var centre=server.feet+Quaternion.Euler(0,server.yaw,0)*Offset(BeachAction.Hold);
            centre.y+=LiftHeight*t*t;
            var speed=n<LiftTicks ? (centre-Ball.Position)/Dt :
                VolleyBall.Aim(centre,server.target,.88f-LiftTime,true);
            Ball.Launch(centre,speed,Vector3.zero,true);
        }

        private static void Wind(Runner p,BeachAction a,float at,Vector3 target)
        {
            if(!High(a))
            {
                p.shotYaw=0;
                p.attackTo=Vector3.zero;
            }
            p.quickSet=p.powerAttack=false;
            p.caution=p.platformDrive=p.platformTurn=0;
            p.action=a;
            p.meet=at;
            p.target=target;
        }
        private void Prepare(Runner p,BeachAction act,float at,Vector3 point,bool power=false)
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
                // Pick the line before the elbow accelerates. A bot observes
                // the defence now, without a second lottery at impact.
                p.attackTo=AttackTarget(p,point,act==BeachAction.Tip,power);
                p.shotYaw=0;
            }
            if(act==BeachAction.Dive && Rigs?[p.id]!=null)
            {
                // The reach can be late even though the dive begins now.
                at=Mathf.Max(at,Clock+Rigs[p.id].Body.BeachDiveLead()-Dt);
            }
            Wind(p,act,at,point);
            p.powerAttack=power;
            p.turn=Hits;
            if(act==BeachAction.Dive) p.recover=at+1.16f;
        }
        private void Jump(Runner p,float launch,float height)
        {
            if(p.landAt>Clock-.13f || p.recover>Clock) return;
            p.takenOff=false;
            // The last support sample is the origin of the flight arc.
            // Use one tick for both. Starting a fractional step later
            // would discard the final part of the leg extension.
            launch=(Tick+Mathf.Max(1,Mathf.RoundToInt((launch-Clock)/Dt)))*Dt;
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
            else if(p.landAt>Clock)
            {
                // The automatic ground preparation has already loaded the legs.
                // Do not reset that crouch to the AI preparation curve.
                if(Bot(p.id))p.squat=1-Mathf.Clamp01((p.jumpAt-Clock)/.16f);
                else if(p.action==BeachAction.HighPass)
                    p.squat=.34f*Mathf.Clamp01((p.jumpAt-Clock)/.09f);
            }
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
                else if(Easy)
                {
                    bool passing=Rules.Live && Receiver==0 && GoalTeam==0 && Rules.LastTeam!=0 &&
                        Need==BeachAction.Pass && !HandsHigh && Until>0 && Until<.24f &&
                        (p.turn==Hits || VisualReady(p));
                    float depth=passing ? Mathf.Clamp(.42f+.66f*(.91f-Goal.y),.22f,.78f) : 0;
                    p.brace=Mathf.MoveTowards(p.brace,depth,Dt*(passing ? 3.5f : 2.8f));
                    p.squat=Mathf.Max(p.squat,p.brace);
                }
            }
            p.velocity.y=(p.feet.y-prevY)/Dt;
            float previousZ=p.feet.z;
            p.feet+=Flat(p.velocity)*Dt;
            int team=p.id/2;
            float f=Forward(team);
            // A player who ran around a post remains in the free zone
            // until they actually run back. Never teleport across the net.
            bool farSide=previousZ*f>0;
            if(farSide && Mathf.Abs(p.feet.x)<4.38f)
            {
                float wing=Mathf.Sign(p.feet.x);
                p.feet.x=wing*4.38f;
                p.velocity.x=wing*Mathf.Max(0,wing*p.velocity.x);
            }
            // Slide around the padded post on its actual radial normal.
            // A rectangular z clamp would kick a runner backwards as soon
            // as the outside foot changed direction alongside the post.
            if(Mathf.Abs(p.feet.x)>4.45f)
            {
                var pole=Vector3.right*(4.8f*Mathf.Sign(p.feet.x));
                var radial=Flat(p.feet)-pole;
                if(radial.sqrMagnitude<.42f*.42f)
                {
                    var outward=radial.normalized;
                    p.feet+=outward*(.42f-radial.magnitude);
                    p.velocity-=outward*Mathf.Min(0,Vector3.Dot(p.velocity,outward));
                }
            }
            // Last resort for a slide or a deflected stride at the post.
            // Never push a player already inside this distance backwards.
            float stop=Mathf.Min(.61f,-previousZ*f);
            if (!farSide && Mathf.Abs(p.feet.x)<4.8f && p.feet.z*f>-stop)
            {
                p.feet.z=-stop*f;
                p.velocity.z=f*Mathf.Min(0,f*p.velocity.z);
            }
            float tail=p.action==BeachAction.Dive ? p.recover-p.meet+.13f : p.action==BeachAction.Block ? .28f : .54f;
            if(p.action!=BeachAction.Hold && Clock-p.meet>tail)
            {
                p.action=BeachAction.Ready;
                p.attackTo=Vector3.zero;
                p.shotYaw=p.platformDrive=p.platformTurn=0;
            }
        }
        private bool Sliding(Runner p) => p.action==BeachAction.Dive && p.recover>Clock;

        private void Separate(int a,int b)
        {
            Runner p=Players[a],q=Players[b];
            var axis=Flat(q.feet-p.feet);
            float gap=axis.magnitude;
            if(gap>.57f || gap<.0001f) return;
            // Only undo the unresolved part of this stride. A standing
            // teammate can yield, a committed jump or slide cannot steer.
            var normal=axis/gap;
            float closing=Vector3.Dot(p.velocity-q.velocity,normal);
            if(closing<=0) return;
            bool fixedP=p.Air || Sliding(p), fixedQ=q.Air || Sliding(q);
            if(fixedP && fixedQ) return;
            float share=fixedP ? 0 : fixedQ ? 1 : .5f;
            var d=normal*Mathf.Min(.57f-gap,closing*Dt);
            p.velocity-=normal*(closing*share);
            q.velocity+=normal*(closing*(1-share));
            p.feet-=d*share;
            q.feet+=d*(1-share);
        }

        // Project the occupied side of the last pose onto the passing
        // normal, including the trailing shin and swinging forearm.
        private readonly BodySurface laneBody=new BodySurface();
        private float StrideWidth(Runner p,Vector3 side)
        {
            float width=.39f+.015f*Flat(p.velocity).magnitude;
            var rig=Rigs?[p.id];
            if(rig==null) return width;
            var origin=rig.Body.Root.position;
            float Reach(Vector3 point) => Vector3.Dot(point-origin,side);
            rig.Body.ContactBody(laneBody);
            for(int i=BodySurface.SideStart(0);i<laneBody.position.Length;i++)
                width=Mathf.Max(width,Reach(laneBody.position[i])+BodySurface.Radii[i]+.045f);
            width=Mathf.Max(width,Mathf.Max(Reach(rig.LeftElbow),Reach(rig.RightElbow))+.10f);
            width=Mathf.Max(width,Mathf.Max(Reach(rig.LeftHand),Reach(rig.RightHand))+.13f);
            return Mathf.Min(.69f,width);
        }

        private static float ClosestTime(Vector3 separation,Vector3 relative,float horizon) =>
            Mathf.Clamp(-Vector3.Dot(separation,relative)/Mathf.Max(.05f,relative.sqrMagnitude),0,horizon);

        // Approximate the sand braking in Drive. The hands and feet will
        // still be on the sand when the torso finishes its forward slide.
        private Vector3 Runout(Runner p)
        {
            var v=Flat(p.velocity);
            float coast=Mathf.Max(0,p.meet+.116f-Clock);
            return v*(coast+v.magnitude*.05f);
        }

        // Upper bound on how far the feet could travel down the rescue
        // line, even if we spend the whole grounded impulse in that direction.
        // A reach beyond it still has the length of the arms and trunk.
        internal static float DiveGap(Vector3 line,Vector3 velocity,float left)
        {
            line=Flat(line);
            float time=Mathf.Max(0,left);
            const float speed=5.25f, acceleration=14.8f;
            float along=Vector3.Dot(Flat(velocity),line.normalized);
            float run=Mathf.Clamp((speed-along)/acceleration,0,time);
            float travel=run*(along+.5f*acceleration*run)+(time-run)*Mathf.Max(along,speed);
            return line.magnitude-Mathf.Max(0,travel);
        }

        private bool DiveLaneOpen(Runner p,float left)
        {
            var mate=Players[p.id^1];
            bool prone=Sliding(mate);
            if(!prone && Bot(mate.id)) return true;
            // Allow for both the reach and the unavoidable forward slide.
            // Keep chasing on foot while that path would cut across a
            // grounded partner or a player steering their own approach.
            var v=Vector3.ClampMagnitude(Flat(Spot-p.feet)/left,4.4f);
            if(Vector3.Dot(Face(p.diveYaw),v)<0) v=Vector3.zero;
            var delta=Flat(p.feet-mate.feet);
            var slide=Vector3.Lerp(Flat(p.velocity),v,.65f)*(left+.12f+.05f*v.magnitude);
            slide-=prone ? Runout(mate) : Flat(mate.velocity)*left;
            float at=ClosestTime(delta,slide,1);
            float room=prone ? 1.53f : 1.04f;
            return (delta+slide*at).sqrMagnitude>room*room;
        }

        // Give a diver the length of the slide, including the get-up.
        // A live covering run may pass to one side. After the whistle
        // take only the step needed to stop clear of the same path.
        private Vector3 RecoveryStep(Runner p,Vector3 wish=default)
        {
            if(p.Air || Sliding(p)) return Vector3.zero;
            var mate=Players[p.id^1];
            var delta=Flat(p.feet-mate.feet);
            if(delta.sqrMagnitude>4.3f*4.3f) return wish;
            bool live=Rules.Live, prone=Sliding(mate);
            var v=Flat(mate.velocity);
            var path=prone ? Runout(mate) : live ? Flat(Spot-mate.feet)+v*.28f :
                v*(v.magnitude/29.6f+Mathf.Max(0,mate.landAt-Clock));
            var stride=Flat(p.velocity);
            // A human partner can commit late. Reserve the corridor of
            // the running approach before they press the dive button.
            bool manual=mate.id==Receiver && !Bot(mate.id) && Need==BeachAction.Dive;
            if(live && manual && !prone)
                path=Vector3.Lerp(v*(Mathf.Clamp(Until,.12f,.34f)+.31f),Flat(Goal-mate.feet),.24f);
            if(prone && v.sqrMagnitude>1)
                path+=v.normalized*.55f;
            if(live) delta+=stride*Mathf.Min(.14f,stride.magnitude/29.6f);
            var near=delta-path*ClosestTime(delta,-path,1);
            float room=prone || live ? 1.53f : .98f;
            float step=room-near.magnitude;
            if(step<.014f) return wish;
            // While the diver still has speed, sidestep normal to
            // their path rather than backpedalling along the slide.
            float bias=prone && v.sqrMagnitude>1 ? .037f : live ? .08f : .35f;
            var side=Vector3.Lerp(near,delta,bias).normalized;
            float away=Mathf.Min(2.95f,step*6.5f);
            if(!live) return side*away;
            return Vector3.ClampMagnitude(wish+side*Mathf.Max(0,away-Vector3.Dot(wish,side)),4.35f);
        }

        private Vector3 ClearLane(Runner p,Vector3 wish,bool active)
        {
            var mate=Players[p.id^1];
            bool prone=Sliding(mate), manual=!Bot(mate.id);
            if(p.Air || p.recover>Clock) return wish;
            if(!active && (prone || mate.id==Receiver && Need==BeachAction.Dive &&
                (!manual || Until<.58f && Flat(mate.velocity).sqrMagnitude>2)))
                return RecoveryStep(p,wish);
            var separation=Flat(p.feet-mate.feet);
            float distance=separation.magnitude;
            if(distance>=2.9f || distance<.001f) return wish;

            var axis=separation/distance;
            var current=Flat(p.velocity-mate.velocity);
            // A covering bot normally takes the detour. If both are closing
            // too fast to brake, the receiver must also adjust a stride.
            float closing=Mathf.Max(0,-Vector3.Dot(current,axis));
            float stride=.71f+.41f*Mathf.InverseLerp(4.25f,6.25f,closing);
            bool urgent=distance-closing*closing/40f<stride;
            if(active && !mate.Air && !prone && !urgent && (!manual ||
                p.id==Receiver && p.turn==Hits && Need==BeachAction.Pass && Until<.34f)) return wish;
            // Leave enough support time to brake the detour before
            // takeoff. Once airborne the hitter cannot redirect the jump.
            bool hitter=p.id==Receiver && High(Need) && !prone;
            float support=p.landAt>Clock ? p.jumpAt-Clock : Until-.39f;
            if(hitter && manual && distance<1.45f && support>.075f && support<.27f)
            {
                var carry=(Flat(Spot-p.feet)-Flat(p.velocity)*(.5f*support))/Mathf.Max(.15f,Until-.5f*support);
                return Vector3.ClampMagnitude(carry,1.42f);
            }
            if(!active && manual)
            {
                // A deflection may reverse the assignment mid-stride.
                float crossing=ClosestTime(separation,current,.44f);
                if(crossing>0 && (separation+current*crossing).sqrMagnitude<1.32f*1.32f)
                    wish=Vector3.MoveTowards(Flat(p.velocity),wish,1.05f);
            }
            var relative=wish-Flat(mate.velocity);
            float time=ClosestTime(separation,relative,.42f);
            var near=separation+relative*time;
            bool swing=mate.id==Receiver && High(Need);
            // The prone player first occupies a long strip of sand.
            // As their knees tuck in and the hips rise, a teammate can
            // close from either side. Keep the measured limb clearance
            // below, even at the end of this recovery.
            float gather=prone ? Mathf.SmoothStep(0,1,(Clock-mate.meet-.47f)/.58f) : 0;
            float buffer=prone ? Mathf.Lerp(1.47f,.84f,gather) : swing ? 1.28f : .94f;
            if(active || manual)
            {
                // Turn along the tangent while there is still time to
                // plant. Do not redirect a human partner's WASD input.
                var v=Flat(p.velocity);
                // The turn takes time at Drive's 14.8 m/s^2 limit. Check
                // both a straight stride and the lag during acceleration.
                var step=Vector3.MoveTowards(v,wish,Mathf.Min(2.3f,distance*1.05f));
                var lag=(v-wish)*Mathf.Min(.16f,(v-wish).magnitude/29.6f);
                var offset=separation+lag;
                float t=ClosestTime(offset,relative,.49f);
                var closest=offset+relative*t;
                if(closest.sqrMagnitude>1.55f*1.55f && near.sqrMagnitude>1.55f*1.55f) return wish;
                var across=Vector3.Cross(Vector3.up,axis);
                var drift=Vector3.Dot(step-Flat(mate.velocity),across);
                var side=across*(Mathf.Abs(drift)>.22f ? Mathf.Sign(drift) : p.id%2==0 ? 1 : -1);
                var line=Vector3.Lerp(axis,side,.43f).normalized;
                buffer=Mathf.Max(buffer,StrideWidth(p,-line)+StrideWidth(mate,line));
                // Reserve the last unsteerable step of a diving chase.
                if(manual && active && Need==BeachAction.Dive)
                    buffer=Mathf.Max(buffer,.98f+Mathf.Min(.52f,.15f*Flat(mate.velocity).magnitude));
                if(hitter) buffer=Mathf.Min(buffer,.96f);
                if(near.sqrMagnitude>buffer*buffer && closest.sqrMagnitude>buffer*buffer) return wish;
                float sine=Mathf.Min(1,buffer/distance);
                var normal=axis*sine+side*Mathf.Sqrt(1-sine*sine);
                float push=Mathf.Max(0,(buffer-distance)*5);
                float turn=push-Vector3.Dot(relative,normal);
                float gain=Mathf.Max(0,-Vector3.Dot(lag,normal))/Mathf.Max(.12f,t);
                wish+=normal*Mathf.Clamp(turn+gain,0,7.25f);
                if(hitter)
                {
                    var heading=Flat(Spot-attackBase).normalized;
                    var cross=Vector3.Cross(Vector3.up,heading);
                    float bend=Vector3.Dot(wish,cross);
                    wish-=cross*(bend-Mathf.Clamp(bend,-1.45f,1.45f));
                    return Vector3.ClampMagnitude(wish,4.7f);
                }
                return Vector3.ClampMagnitude(wish,active ? 5.25f : 4.35f);
            }
            // Two covering players can both be changing direction when
            // the ball crosses the net. Allow for the second arm swing.
            if(mate.id!=Receiver && mate.id!=Blocker) buffer=1.21f;
            if((urgent || mate.id!=Receiver) && near.sqrMagnitude<1.45f*1.45f)
                buffer=Mathf.Max(buffer,StrideWidth(p,-axis)+StrideWidth(mate,axis));
            float margin=buffer-near.magnitude;
            if(margin<=0) return wish;
            float allowed=Mathf.Sqrt(17f*Mathf.Max(0,distance-(buffer-.11f)));
            float brake=Vector3.Dot(relative,axis)+allowed;
            if(brake<0) wish-=axis*brake;
            var tangent=Vector3.Cross(Vector3.up,axis);
            float lateral=Vector3.Dot(relative,tangent);
            float sign=Mathf.Abs(lateral)>.23f ? Mathf.Sign(lateral) : p.id%2==0 ? 1 : -1;
            if(time>.04f)
                wish+=tangent*sign*Mathf.Min(2.1f,margin/Mathf.Max(.16f,time));
            float yield=Mathf.InverseLerp(buffer+.12f,buffer-.26f,distance);
            if(yield>0) wish+=axis*(1.2f*yield);
            return Vector3.ClampMagnitude(wish,4.35f);
        }
        private void Drive(Runner p,Vector3 intent)
        {
            if(p.Air || p.takenOff && p.landAt>Clock) return;
            // The motor tracks a ground projection even for a running
            // stride. Wait for a loaded foot before braking into a dig.
            if(p.action==BeachAction.Pass && Clock<p.meet && p.landAt<Clock &&
                Flat(p.velocity).sqrMagnitude>4 && Rigs?[p.id]?.Body.SandClearance()>.009f)
                return;
            float limit=p.recover>Clock && p.meet<Clock ? 8 : 14.8f;
            float side=Forward(p.id/2);
            float away=-side*p.feet.z;
            bool hitter=High(p.action) || p.id==Receiver && High(Need);
            bool setter=p.action==BeachAction.Set || p.id==Receiver && Need==BeachAction.Set;
            float margin=hitter ? 1.04f : setter ? .76f : .66f;
            bool approaching=away>=0 && Mathf.Abs(p.feet.x)<5.34f;
            // An Easy player can release Space just before letting go of
            // forward. Start the plant while both feet can still brake,
            // without moving the target or steering in the air.
            bool gather=Easy && !Auto && p.id==0 && Receiver==0 && GoalTeam==0 &&
                High(Need) && p.landAt>Clock && Clock>=p.jumpAt-.215f &&
                (HittingBase(p)-Flat(p.feet)).sqrMagnitude<=StepRange*StepRange;
            // Brake both horizontal components from the start of a steep
            // diagonal plant. Braking only in depth deflects the takeoff
            // parallel to the net. Never steer after leaving the sand.
            bool diagonal=Easy && !Auto && p.id==0 && Receiver==0 && GoalTeam==0 &&
                High(Need) && approaching && (charging || p.landAt>Clock) &&
                Mathf.Abs(p.velocity.x)>1.28f && side*p.velocity.z>.24f &&
                away<2.9f && Until>.065f && Until<.57f &&
                Flat(HittingBase(p)-p.feet).sqrMagnitude<1.65f*1.65f;
            if(diagonal)
            {
                float support=p.landAt>Clock ? Mathf.Max(0,p.jumpAt-Clock) :
                    Mathf.Clamp(.27f-(Clock-holdStart),.105f,.27f);
                float half=.5f*support;
                var carry=(Flat(HittingBase(p)-p.feet)-Flat(p.velocity)*half)/Mathf.Max(.1f,Until-half);
                float cap=Mathf.Max(0,away-margin-half*side*p.velocity.z)/(.76f+half);
                carry.z=side*Mathf.Min(cap,side*carry.z);
                intent=Vector3.ClampMagnitude(carry,1.35f);
                limit=19f;
            }
            else if(p.landAt>Clock && (gather || Clock>=p.jumpAt-.105f))
            {
                // No single-frame loss of horizontal momentum at liftoff.
                float remaining=Mathf.Max(0,p.jumpAt-Clock);
                bool bot=Bot(p.id);
                bool plant=!bot && (!walking || gather) && Rules.Live && GoalTeam==0 &&
                    Flat(HittingBase(p)-p.feet).sqrMagnitude<=StepRange*StepRange;
                if((bot || plant) && p.id==Receiver && High(Need) && Until>.18f)
                {
                    float hang=Mathf.Max(.1f,Until-remaining);
                    var mark=bot ? Spot : HittingBase(p);
                    var carry=(Flat(mark-p.feet)-Flat(p.velocity)*(.5f*remaining))/(hang+.5f*remaining);
                    intent=Vector3.ClampMagnitude(carry,bot ? 1.42f : Easy ? 1.32f : 1.15f);
                }
                else intent*=.27f;
                // The takeoff commits the whole flight, including the
                // reach after an attack. Brake on the sand and leave
                // room for the arms on the way down. On a late approach
                // spend the available braking impulse on depth first.
                float roomAtPlant=away-.5f*remaining*side*p.velocity.z;
                float travel=p.landAt-Clock+2*Dt-.5f*remaining;
                float cap=(roomAtPlant-margin)/Mathf.Max(.1f,travel);
                if(approaching && cap<Mathf.Max(side*intent.z,side*p.velocity.z))
                {
                    cap=Mathf.Max(0,cap);
                    intent.z=side*Mathf.Min(cap,side*intent.z);
                    float brake=side*p.velocity.z-cap;
                    if(brake>0 && brake>10f*remaining)
                        intent.x=Mathf.Lerp(intent.x,p.velocity.x,Mathf.InverseLerp(10,18,brake/(remaining+Dt)));
                }
                limit=19f;
            }
            if(p.action==BeachAction.Dive && p.recover>Clock)
            {
                // Move through the reach. Brake progressively as the chest,
                // thighs and feet load the sand, rather than before contact.
                float age=Clock-p.meet;
                if(age<0) p.recover=p.meet+1.16f+BeachPose.DiveRest(Flat(p.velocity).magnitude);
                if(age<.065f && (age>-.17f || Rigs?[p.id]?.CanDriveDive(age)==false)) return;
                if(age>=.065f)
                {
                    intent=Vector3.zero;
                    limit=Mathf.Lerp(3.6f,10,Mathf.InverseLerp(.065f,.23f,age));
                }
            }
            // Leave room for the head and the forward lean on the last
            // stride. Dissipate forward speed while there is still support.
            float room=Mathf.Max(0,away-margin);
            if(side*p.feet.z>0)
            {
                float wing=Mathf.Sign(p.feet.x);
                if(intent.x*wing<0)
                    intent.x=-wing*Mathf.Min(-wing*intent.x,Mathf.Sqrt(20*Mathf.Max(0,Mathf.Abs(p.feet.x)-4.57f)));
                if(Mathf.Abs(p.feet.x)<5.34f && side*intent.z<0)
                    intent.z=-side*Mathf.Min(-side*intent.z,Mathf.Sqrt(21*Mathf.Max(0,p.feet.z*side-.57f)));
                else if(side*intent.z>0)
                    intent.z=side*Mathf.Min(side*intent.z,Mathf.Sqrt(18*Mathf.Max(0,11.5f-side*p.feet.z)));
            }
            else if(side*intent.z>0 && approaching)
                intent.z=side*Mathf.Min(side*intent.z,Mathf.Sqrt(21f*room));
            // The edge of the free zone is sand, not a wall. Brake while
            // supported and let a committed dive or jump coast past the
            // nominal limit. No snapping the root or pulling a player back.
            if(p.action!=BeachAction.Dive || Clock<p.meet-.17f)
            {
                float Limit(float wish,float remaining) =>
                    Mathf.Min(wish,Mathf.Sqrt(18*Mathf.Max(0,remaining)));
                intent.x=intent.x>0 ? Limit(intent.x,7-p.feet.x) : -Limit(-intent.x,7+p.feet.x);
                if(side*intent.z<0)intent.z=-side*Limit(-side*intent.z,11.5f+side*p.feet.z);
            }
            p.velocity=Vector3.MoveTowards(Flat(p.velocity),intent,limit*Dt);
            // A late jump command can leave too little support to brake.
            // Finish planting on the sand, then coast for the entire arc.
            if(approaching && p.landAt>Clock && p.jumpAt<=Clock &&
                side*p.velocity.z*(p.landAt-Clock+2*Dt)>room+.001f)
            {
                p.jumpAt=(Tick+1)*Dt;
                p.landAt+=Dt;
            }
        }
        private Vector3 Approach(Runner p,Vector3 dest,float pace)
        {
            if(p.feet.z*dest.z<0 && Mathf.Min(Mathf.Abs(p.feet.x),Mathf.Abs(dest.x))<5.36f)
            {
                // Round the post, then cut back only once clear of its padding.
                float f=Mathf.Sign(p.feet.z);
                float wing=Mathf.Sign(Mathf.Abs(p.feet.x)>4.2f ? p.feet.x : dest.x);
                dest=new Vector3(5.64f*wing,0,-f*1.11f);
            }
            var d=Flat(dest-p.feet);
            return d.normalized*Mathf.Min(pace,Mathf.Sqrt(24f*d.magnitude),7.8f*d.magnitude);
        }
        private Vector3 AttackCover(float f)
        {
            float x=Goal.x-Mathf.Clamp(Goal.x*.67f,-1.48f,1.48f);
            return new Vector3(x,0,-f*Mathf.Clamp(Mathf.Abs(Goal.z)+1.42f,2.27f,3.34f));
        }

        // Choose a side once at release. Leave the hitter a clear run to
        // the plant even if they pause or change stride before the jump.
        // ClearLane still reacts to a late cut across the planned route.
        private Vector3 ClearAttackApproach()
        {
            var hitter=Players[0];
            var setter=Players[1];
            float f=Forward(0);
            var cover=AttackCover(f);
            var plant=HittingBase(hitter);
            var start=Flat(hitter.feet)+Flat(hitter.velocity)*.16f;
            var path=plant-start;
            var side=path.sqrMagnitude>.36f ? Vector3.Cross(Vector3.up,path.normalized) : Vector3.right*f;
            var v=Flat(setter.velocity);
            var stop=Flat(setter.feet)+v*(v.magnitude/29.6f);
            float offset=Vector3.Dot(stop-plant,side);
            // Stay on the setter's side of the run. On a centred ball
            // favour inside cover unless it leads straight into the net.
            if(Mathf.Abs(offset)<.16f)offset=Vector3.Dot(cover-plant,side);
            if(offset<0)side=-side;
            const float room=1.55f;
            if(side.z*f>.65f && -(plant.z+room*side.z)*f<.95f)
                side=-side;
            float shift=Mathf.Max(0,room-Vector3.Dot(cover-plant,side));
            cover+=side*shift;
            cover.z=-f*Mathf.Max(1.25f,-f*cover.z);
            return cover;
        }

        private void Think(Runner p)
        {
            int id=p.id, team=id/2;
            float s=Forward(team);
            if (Serving)
            {
                if(id==Rules.Server)
                {
                    float baseYaw=s>0 ? 0 : 180;
                    p.controlYaw=baseYaw+Mathf.DeltaAngle(baseYaw,serviceHeading)*Mathf.SmoothStep(0,1,Clock/.61f);
                }
                Drive(p,Vector3.zero);
                return;
            }
            bool leave=id==1 && PartnerLeavesOut;
            bool take=!leave && id==Receiver && (anticipateChase || OutsideLane!=0 || Goal.z*s<=0 || Goal.y>=2.43f);
            bool block=id==Blocker;
            bool yieldingPass=id==1 && SetterLane;
            bool saving=id==1 && PartnerSaving;
            if(!Auto && id==1 && !take && p.turn==Hits && p.action==BeachAction.Pass &&
                Receiver==0 && GoalTeam==0 && Rules.LastTeam==1)
            {
                // A late call must withdraw the other platform as well as
                // changing the name on the HUD. Passive contacts stay live.
                p.turn=-1;
                Wind(p,BeachAction.Ready,-10,p.feet);
            }
            // Read a loose ball on the run. Only a bot can abandon its
            // attempt. Keep the user's request, even on an impossible ball.
            // A deflection can change the receiver while the diver is
            // already travelling. Neither a second launch nor a new
            // windup can interrupt that unsupported part of the save.
            bool committed=Sliding(p);
            bool pursuing=take && (Need==BeachAction.Dive || Need==BeachAction.Pass) && p.turn!=Hits && !committed;
            float gap=pursuing ? DiveGap(Goal-p.feet,p.velocity,Until) : 0;
            Vector3 goal;
            if(take || block)
            {
                goal=block ? Stance(blockPoint,BeachAction.Block,team) : Spot;
                float left=block ? blockAt-Clock : Until;
                BeachAction act=block ? BeachAction.Block : Need;
                // Read the approach early enough to absorb the last step.
                // Keep the same target time above the net. Only a late
                // read needs to shorten the support phase.
                float gather=Mathf.Max(0,left-.507f);
                if((High(act) || block) && left<.661f && left>.34f && !p.Air &&
                    Cost(id,goal)<1.05f+4.55f*gather)
                    Jump(p,Clock+14*Dt+gather,block ? .64f : .71f);
                // A late crossing outside the antenna can turn a chase
                // into a new pass request with almost no flight left.
                // Allow a leaning reach beyond the last possible step.
                if(!committed && p.turn!=Hits && (!saving || p.landAt<=Clock) &&
                    (!block || Auto || id!=1 || p.landAt>Clock) &&
                    (act!=BeachAction.Pass || gap<1.05f) &&
                    left<(block ? .497f : act==BeachAction.Dive ? .419f : .34f) && left>-.035f && (p.recover<Clock || p.meet>Clock))
                {
                    // One draw per attack. A low emergency return cannot
                    // turn into a full swing. Spectator AI keeps its own pace.
                    bool power=false;
                    if(act==BeachAction.Spike)
                    {
                        float choice=Range(0,1);
                        if(choice<.18f && (Auto || id!=1 || FacingBlock()))act=BeachAction.Tip;
                        else if(TrainingOpponent(p) && choice>=1-PowerShare &&
                            Goal.y>=2.63f && p.landAt>arrival && !Sliding(p))
                            power=true;
                    }
                    // A late ball behind the hips is a chase, not a
                    // backwards dive. Plant only after the turn is viable.
                    if(act!=BeachAction.Dive || !p.Air && p.landAt<Clock-.07f && left>.20f && gap<1.56f && DiveLaneOpen(p,left) &&
                        (Mathf.Abs(p.feet.z)>1.05f || Face(p.diveYaw).z*s<.42f) && Vector3.Angle(Face(p.yaw),Flat(Goal-p.feet))<76)
                    {
                        // Read the visible set from the blocking lane.
                        // Commit before the spiker contacts the ball.
                        // A late or wide approach cannot cover both pins.
                        var read=Goal;
                        if(block)
                        {
                            float across=Mathf.Clamp(Goal.x-blockPoint.x,-.36f,.36f);
                            float high=Mathf.Clamp01((Goal.y-2.47f)/.47f);
                            float off=Mathf.InverseLerp(.9f,2.7f,Mathf.Abs(Goal.z));
                            read=blockPoint;
                            read.x+=across*Mathf.Lerp(.54f,.30f,off);
                            read.y=2.66f+.15f*high-.08f*off;
                        }
                        Prepare(p,act,Clock+left,read,power);
                    }
                }
            }
            // On the run back from the opponent's free zone, stay
            // outside the hitter's outgoing line. Close in for defence
            // once the third hit has had time to pass the shoulder.
            else if(id==returning && Rules.LastTeam==team &&
                (Rules.Touches==2 || Rules.Touches==3 && Clock-hitAt<.22f))
                goal=new Vector3(returnWing*4.91f,0,-s*1.92f);
            else if(leave) goal=leaveSpot;
            else if(yieldingPass)goal=LeaveSetterLane(p);
            else if(id==1 && !Auto && GoalTeam==1 && Rules.LastTeam==1 && Rules.Touches==1 &&
                !anticipateChase && OutsideLane==0 && s*Goal.z< -VolleyBall.Radius)
                // An overpass is visible before it crosses the plane. Track
                // it from behind without reaching into the setter's court.
            {
                goal=Flat(Goal)-Vector3.forward*(1.36f*s);
                var lane=Flat(Goal)-Vector3.forward*(Offset(BeachAction.Pass).z*s);
                if(Flat(Players[0].feet-lane).sqrMagnitude<.72f*.72f)
                    goal=new Vector3(Lane(1)*1.37f,0,-2.35f*s);
            }
            else if(id==1 && partnerRead==Hits && Receiver==0 && !Auto && !committed &&
                GoalTeam==0 && Rules.LastTeam==1 && Need==BeachAction.Pass)
                goal=CoverFirstLane(p);
            else if (team==GoalTeam && Rules.LastTeam!=team)
                goal=new Vector3(Lane(id)*1.37f,0,-2.35f*s);
            else if(team==GoalTeam && Rules.Touches==1)
                goal=attackBase;
            else if(team==GoalTeam)
                goal=setterCover ?? AttackCover(s);
            else if(id==front)
            {
                float x=Rules.LastTeam==GoalTeam && Rules.Touches==1 ? attackBase.x : Ball.Position.x;
                float depth=Rules.Touches==2 ? 1.55f : 1.14f;
                goal=new Vector3(Mathf.Clamp(.78f*x,-2.85f,2.85f),0,-depth*s);
            }
            else
            {
                float x=Blocker>=0 ? -.42f*blockPoint.x : .23f*Goal.x;
                // Read the set, not the hitter's private shot plan. Defend
                // deeper on an open full swing and close the short court
                // earlier for a tight set behind a committed blocker.
                float wide=Mathf.InverseLerp(.45f,3.4f,Mathf.Abs(Goal.x));
                float tight=High(Need) ? Mathf.InverseLerp(2.2f,.76f,Mathf.Abs(Goal.z)) : .45f;
                float depth=5.22f+.32f*wide-.45f*tight-(Blocker>=0 ? .29f : 0);
                goal=new Vector3(Mathf.Clamp(x,-2.35f,2.35f),0,-depth*s);
            }
            float speed=take || block ? 5.25f : 3.8f;
            // Keep the upper-body follow-through. A grounded setter can
            // already load the first side step after releasing the ball.
            bool yielding=id==1 && setterCover.HasValue;
            if ((Clock<hitAt+.09f && !yieldingPass || Clock<p.setHold && !yielding) && !block) goal=p.feet;
            // Hold the pre-read blocking lane until the set has actually
            // been seen, preserving existing momentum rather than snapping.
            if(!Auto && id==1 && block && Rules.Touches==2 && Clock-hitAt<.15f)
                goal=p.feet+Flat(p.velocity)*.18f;
            if(Need==BeachAction.Hold && Rules.Touches>=3 && team==Rules.LastTeam)goal=p.feet;
            if(pursuing && gap>1.94f)
            {
                // Arrive at a stop in strides. A deflection can still
                // bring the ball back while the player is tracking it.
                float read=Mathf.InverseLerp(.08f,.33f,Clock-hitAt);
                speed*=1-read*Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.94f,3.48f,gap));
            }
            Vector3 desired=Approach(p,goal,speed);
            if(take && High(Need) && !p.Air && (p.landAt<=Clock || p.jumpAt>Clock+.117f) && Until>.34f)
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
            desired=ClearLane(p,desired,take || block);
            Drive(p,desired);
            float turn=take || block || p.action!=BeachAction.Ready && p.action!=BeachAction.Serve ? 0 :
                Mathf.Clamp(Mathf.Atan2((Ball.Position.x-p.feet.x)*s,Mathf.Max(1,Mathf.Abs(Ball.Position.z-p.feet.z)))*Mathf.Rad2Deg,-46,46);
            bool chase=take && Need==BeachAction.Dive || p.action==BeachAction.Dive && Clock-p.meet<.47f;
            p.controlYaw=chase ? p.diveYaw : (s>0 ? 0 : 180)+turn;
            if(!Auto && id==1 && !take && !block && !committed && !p.Air && team==GoalTeam &&
               Rules.LastTeam!=team && Receiver==(id^1) && Until<.56f)
                p.controlYaw=Mathf.LerpAngle(p.controlYaw,BallBearing(p),Mathf.InverseLerp(.56f,.12f,Until));
            if(take && !block && !committed && Rules.LastTeam==team && Rules.Touches==1 &&
                (Need==BeachAction.Set || Need==BeachAction.Pass))
            {
                if(OutsideLane!=0)
                    p.controlYaw=gap>1.94f ? BallBearing(p) : s>0 ? 180 : 0;
                else if(!saving && (Need==BeachAction.Pass || Until>=.96f))
                    p.controlYaw=CoverBearing(p,s);
            }
        }
        private float BallBearing(Runner p)
        {
            var to=Ball.Position-p.feet;
            return Mathf.Atan2(to.x,to.z)*Mathf.Rad2Deg;
        }
        private float CoverBearing(Runner p,float f)
        {
            // Open the hips towards a ball behind the front defender.
            // Reserve enough of the last stride to face the planned
            // platform. FacePlay handles the final turn for an overhead set.
            float net=f>0 ? 0 : 180;
            var reach=Goal-Spot;
            float finish=Need==BeachAction.Set ? p.setYaw :
                Mathf.Atan2(reach.x,reach.z)*Mathf.Rad2Deg;
            float angle=Mathf.DeltaAngle(net,BallBearing(p));
            if(Mathf.Abs(angle)>155)
            {
                // Do not swap shoulders as the ball crosses dead astern.
                float prior=Mathf.DeltaAngle(net,p.yaw);
                if(Mathf.Abs(prior)>20)angle=Mathf.Sign(prior)*Mathf.Abs(angle);
            }
            float open=Mathf.Clamp(angle,-116,116);
            float target=Mathf.DeltaAngle(net,finish);
            float spare=Mathf.Clamp((Until-.19f)*245,0,155);
            return net+target+Mathf.Clamp(open-target,-spare,spare);
        }
        internal bool DiveBehind => Vector3.Angle(Face(Players[0].yaw),Flat(Goal-Players[0].feet))>100;
        internal bool DiveTight => Mathf.Abs(Players[0].feet.z)<1.05f && Face(Players[0].yaw).z*Forward(0)>.42f;
        internal bool DiveAir => Players[0].Air || Players[0].landAt>=Clock-.07f;
        // The standing platform is half a metre in front of the feet.
        // On a fast close the feet may be near that mark while a falling
        // ball is already out of the forearms' reach. Read the low contact.
        // Read the part of a descending flight that passes the defender,
        // not just the point at which it eventually reaches a low platform.
        // Commit once so lifting the hands cannot chase the ball backwards.
        private int frontRead=-1;
        private bool aboveShoulders;
        internal bool HandsHigh => frontRead==Hits && aboveShoulders;
        // Read the arc through the last stride, including a retreat already
        // requested on the keyboard. A click commits to receiving, but the
        // arms don't have to pick a height until the player gathers.
        private void ReadMovingPass(Runner p,MotionInput input)
        {
            bool called=p.turn==Hits;
            if(!Rules.Live || Receiver!=0 || GoalTeam!=0 || Rules.LastTeam==0 || OutsideLane!=0 ||
               (Need!=BeachAction.Pass && Need!=BeachAction.Dive) || p.landAt>Clock || p.recover>Clock ||
               Until>.55f || Until<.055f || Ball.Velocity.y>=0 ||
               called && (p.action!=BeachAction.Pass || frontRead==Hits && Until<.147f))return;
            var velocity=Flat(p.velocity);
            var wish=(Face(MoveYaw)*input.Move.y+Right(MoveYaw)*input.Move.x).normalized*(input.Sprint ? 5.65f : 3.72f);
            var inverse=Quaternion.Euler(0,-p.controlYaw,0);
            var change=wish-velocity;
            float brake=change.magnitude/14.8f;
            float lowCost=float.PositiveInfinity,highCost=float.PositiveInfinity;
            float lowTime=0,highTime=0;
            Vector3 low=default,high=default;
            preview.PredictFrom(Ball);
            for(int i=1;i<=36;i++)
            {
                float t=i*Dt;
                preview.Step(Dt);
                var b=preview.Position;
                if(preview.Landed || b.y<.51f || preview.NetHits!=0)break;
                if(b.y>2.235f || b.z*Forward(0)>0)continue;
                // Integrate the same acceleration cap as Drive. No motion
                // is applied to the body or ball by this forecast.
                float ramp=Mathf.Min(t,brake);
                var drift=velocity*t+change*((t-.5f*ramp)*ramp/Mathf.Max(.001f,brake));
                var local=inverse*(b-p.feet-drift);
                float side=Mathf.Abs(local.x);
                if(local.y>=1.68f)
                {
                    if(local.z<.04f || local.z>.65f || side>.69f)continue;
                    float cost=Mathf.Abs(local.z-.33f)+.54f*side+.30f*Mathf.Abs(local.y-2.04f);
                    if(cost>=highCost || cost>.56f)continue;
                    highCost=cost; highTime=t; high=b;
                }
                else if(local.y<=1.49f && local.z>.28f && local.z<1.05f && side<.56f)
                {
                    float cost=Mathf.Abs(local.z-.61f)+.58f*side+.48f*Mathf.Abs(local.y-1.09f);
                    if(cost>=lowCost || cost>.49f)continue;
                    lowCost=cost; lowTime=t; low=b;
                }
            }
            // An overhead pass is for balls that really stay above the
            // shoulders. Leave time to retreat before raising both hands.
            bool upper=lowTime==0;
            float lead=upper ? highTime : lowTime;
            if(lead<.045f || lead>.25f)return;
            if(upper)
            {
                if(!called && !input.Pass && lead>.13f || called && Until<.15f)return;
                // At face height a retreat can still open a platform.
                // Keep the full preparation time for a high or wide reach.
                if(high.y<1.85f && lead>.17f &&
                    Mathf.Abs(Vector3.Dot(high-p.feet,Right(p.controlYaw)))<.42f)return;
            }
            if(frontRead==Hits && !HandsHigh && (upper || Until<.147f))return;
            frontRead=platformRead=Hits;
            aboveShoulders=upper;
            Goal=upper ? high : low;
            Spot=Flat(Goal)-Face(p.controlYaw)*(upper ? .33f : .53f);
            Need=BeachAction.Pass;
            arrival=Clock+lead;
            if(!called)return;
            p.target=Goal;
            p.meet=arrival;
            if(upper)
            {
                ReachOverhead(p);
                p.action=BeachAction.HighPass;
            }
        }

        // The mouse edge belongs to this incoming flight. A new touch (or
        // the start of another rally) consumes it even if another player
        // got there first. Never use Held to renew the window.
        private int receiveFlight=-1, receiveTick;
        private bool EasyReception => Easy && !Auto && Rules.Live && Rules.LastTeam==1 &&
            receiveFlight==Hits && (Tick-receiveTick)*Dt<=PlayLead(BeachAction.Pass);

        private void ReadEasyReception(Runner p,MotionInput input)
        {
            if(AttackingOverpass || !Easy || Auto || !Rules.Live || Rules.LastTeam!=1 || OutsideLane!=0)return;
            if(input.Pass && !(Mathf.Abs(p.feet.z)<1.18f && p.landAt>Clock && input.Held))
            {
                receiveFlight=Hits;
                receiveTick=Tick;
            }
            if(!EasyReception || frontRead==Hits || p.recover>Clock || p.landAt>Clock ||
                p.turn==Hits && p.action!=BeachAction.Pass || Ball.Position.y>4.5f)return;

            if(!ReadReachPoint(p,out Vector3 mark,out float lead))return;
            Receiver=GoalTeam=0;
            frontRead=platformRead=Hits;
            aboveShoulders=mark.y>1.58f;
            Need=BeachAction.Pass;
            Goal=mark;
            Spot=Flat(mark)-Face(p.controlYaw)*(aboveShoulders ? .30f : .49f);
            arrival=Clock+lead;
            if(p.turn!=Hits && !input.Pass)Prepare(p,BeachAction.Pass,arrival,Goal);
            if(p.turn!=Hits)return;
            p.target=Goal;p.meet=arrival;
            if(aboveShoulders)p.action=BeachAction.HighPass;
        }

        // Independent scratch space so hiding a guide cannot change play.
        private readonly VolleyBall reachTrial=new VolleyBall { Beach=true };
        private bool ReadReachPoint(Runner p,out Vector3 mark,out float lead)
        {
            // Look along the incoming path, not only at the predicted
            // landing or the player's assigned lane. If a short ball
            // reaches the player first, give the runner a chance to brace.
            // This volume selects a pose only. It cannot score a contact.
            var face=Face(p.controlYaw);
            var right=Right(p.controlYaw);
            var velocity=Flat(p.velocity);
            float best=float.PositiveInfinity;
            lead=0;
            mark=default;
            reachTrial.PredictFrom(Ball);
            for(int i=1;i<=33;i++)
            {
                reachTrial.Step(Dt);
                if(reachTrial.Landed || reachTrial.NetHits!=0)break;
                var b=reachTrial.Position;
                if(b.y>2.24f || b.z*Forward(0)>0)continue;
                float t=i*Dt;
                var gap=b-p.feet-velocity*Mathf.Min(t,.16f);
                float x=Mathf.Abs(Vector3.Dot(gap,right)),z=Vector3.Dot(gap,face);
                if(x>.69f || z<-.22f || z>.91f)continue;
                bool high=gap.y>1.58f;
                float cost=x+.72f*Mathf.Abs(z-(high ? .30f : .51f))+
                    .2f*Mathf.Abs(gap.y-(high ? 1.95f : .94f));
                if(cost>=best)continue;
                mark=b;lead=t;best=cost;
            }
            return lead>0;
        }

        private void ReadBodyPass(Runner p,MotionInput input=default)
        {
            if(Easy && Flat(Ball.Velocity).sqrMagnitude>4)
            {
                ReadMovingPass(p,input);
                return;
            }
            if(!Rules.Live || GoalTeam!=0 || Receiver!=0 || Rules.LastTeam==0 ||
               (Need!=BeachAction.Pass && Need!=BeachAction.Dive) || OutsideLane!=0 ||
               p.turn==Hits || p.landAt>Clock || p.recover>Clock || frontRead==Hits ||
               Until>.57f || Until<.055f || Ball.Velocity.y>=0)return;
            var velocity=Flat(p.velocity);
            var inverse=Quaternion.Euler(0,-p.yaw,0);
            var low=inverse*Flat(Goal-p.feet-velocity*Mathf.Min(Until,.14f));
            if(Need==BeachAction.Pass && low.z>.24f && Mathf.Abs(low.x)<.47f &&
                (Until<.22f || Flat(p.velocity).sqrMagnitude<5))return;

            float best=float.PositiveInfinity,lead=0;
            Vector3 pick=default;
            preview.PredictFrom(Ball);
            for(int i=1;i<=17;i++)
            {
                float dt=i*2*Dt;
                preview.Step(2*Dt);
                var b=preview.Position;
                if(preview.Landed || b.y<1.10f || preview.NetHits!=0)break;
                if(b.y>2.235f || b.z*Forward(0)>0 || dt>Until)continue;
                var local=inverse*(b-p.feet-velocity*Mathf.Min(.18f,dt));
                bool high=local.y>=1.63f;
                float z=high ? .33f : .64f;
                if(local.z<(high ? .04f : .26f) || local.z>z+.32f ||
                   Mathf.Abs(local.x)>(high ? Easy ? .69f : .47f : .56f))continue;
                // Don't commit to a waist-high pass at the fringe of the
                // estimate while the receiver is still backpedalling.
                if(!high && dt>.135f && Vector3.Dot(velocity,Face(p.yaw))<-.45f)continue;
                float cost=Mathf.Abs(local.z-z)+.54f*Mathf.Abs(local.x)+
                    .30f*Mathf.Abs(local.y-(high ? 2.04f : 1.22f));
                if(cost>=best)continue;
                best=cost;lead=dt;pick=b;
            }
            if(lead<=0 || best>(Easy && pick.y>=1.63f ? .56f : .45f))return;
            frontRead=platformRead=Hits;
            aboveShoulders=pick.y>=1.63f;
            Goal=pick;
            Spot=Flat(pick)-Face(p.yaw)*(aboveShoulders ? .33f : .51f);
            Need=BeachAction.Pass;
            arrival=Clock+lead;
        }

        private bool RunningRescue(Runner p)
        {
            if(GoalTeam!=0 || Need!=BeachAction.Pass || Until>.32f || Until<-.075f ||
               Ball.Velocity.y>-.65f || Intent.sqrMagnitude<1)return false;
            var line=Flat(Goal-p.feet);
            return line.sqrMagnitude>.76f*.76f && Vector3.Dot(line.normalized,Intent.normalized)>.54f;
        }
        private float holdingRelease;
        private int queuedSave=-1;

        // A running approach and a dive can start with the same click.
        // Reserve the final reach for the low ball. Decide from the remaining
        // step and actual approach velocity, not the current feet alone.
        private bool CanRunThrough(Runner p)
        {
            if(Need!=BeachAction.Pass || Until<-.05f)return false;
            float t=Mathf.Clamp(Until,0,.34f);
            var v=Flat(p.velocity);
            var axis=Face(p.yaw);
            var d=Flat(Goal-p.feet)-v*t;
            float margin=.5f*14.8f*t*t;
            return Vector3.Dot(d,axis)>.05f-margin &&
                Vector3.Dot(d,axis)<.94f+margin &&
                Mathf.Abs(Vector3.Dot(d,Right(p.yaw)))<.53f+margin;
        }

        // A small active hop is possible only while there is still time
        // to load and extend the legs. Do not move a player already airborne.
        private void ReachOverhead(Runner p)
        {
            if(!HandsHigh || p.landAt>Clock-.13f || charging || Until<.178f ||
               Goal.y<2.04f || Flat(p.velocity).sqrMagnitude>10)return;
            float rise=Mathf.Clamp(Goal.y-1.98f,.055f,.145f);
            float load=Mathf.Max(.065f,Until-Mathf.Sqrt(2*rise/9.81f));
            Jump(p,Clock+load,rise);
        }
        private bool IsSecondBall => Rules.Live && GoalTeam==0 && Receiver==0 && OutsideLane==0 &&
            Rules.LastTeam==0 && Rules.LastPlayer==1 && Rules.Touches==1;
        internal bool IsCrownSet(Runner p)
        {
            if(!Easy || Bot(p.id) || !IsSecondBall || Need!=BeachAction.Set)return false;
            var local=Quaternion.Euler(0,-p.yaw,0)*(Goal-p.feet);
            return local.z>-.245f && local.z<.20f && Mathf.Abs(local.x)<.41f && local.y>=1.82f;
        }

        private void Human(Runner p,MotionInput input)
        {
            float s=Forward(0);
            ReadOverpass(p,input);
            ReadBodyPass(p,input);
            ReadEasyReception(p,input);
            ReadPlatform(p);
            if(Rigs?[0]!=null && (p.action!=BeachAction.Pass || p.turn==Hits))
                Rigs[0].lowReceive=Easy && frontRead==Hits && !HandsHigh;
            ReadLook(p,input);
            ReadJump(p,ref input);
            var intent=Movement(p,input);
            if(p.recover>Clock && p.meet<=Clock) intent=Vector3.zero;
            if(Gathering && Until<=.72f && walking)
            {
                // Spend the final part of an approach on braking while
                // the feet are loaded. Never push the player in mid-air.
                var gap=HittingBase(p)-Flat(p.feet);
                var velocity=Flat(p.velocity);
                if(Vector3.Dot(gap-velocity*(.5f*velocity.magnitude/14.8f+.06f),intent)<0)
                    intent=Vector3.zero;
            }
            if(Easy && Receiver==0 && (Need==BeachAction.Pass || Need==BeachAction.Set) &&
               (input.Pass || input.RightClick && IsSecondBall || p.turn==Hits) && Until>0 && Until<=.35f)
            {
                // A committed receiver can brake a retreat or a sprint.
                // Keep the requested direction and normal sand acceleration.
                var run=Flat(p.velocity);
                if((run.sqrMagnitude>4 || input.Sprint) && Vector3.Dot(Spot-p.feet-run*Mathf.Min(.16f,Until),intent)<0)
                    intent=Vector3.zero;
            }
            Drive(p,intent);
            if(!Rules.Live) return;
            bool byNet=Mathf.Abs(p.feet.z)<1.18f;
            // Crossing the vertical plane does not lower hands already held up.
            blocking=byNet && !AttackingOverpass && p.landAt>Clock && Rules.LastTeam==1 &&
                (!Crossed || Blocker==0 || blocking && p.action==BeachAction.Block) && input.Held;
            if(blocking)
            {
                holdingRelease=Clock;
                Vector3 centre=p.feet+s*new Vector3(Trim*.24f,0,.32f)+Vector3.up*2.39f;
                if(p.action!=BeachAction.Block) Prepare(p,BeachAction.Block,Clock+.11f,centre);
                p.turn=Hits;
                p.meet=Mathf.Max(Clock,p.meet);
                p.target=centre;
                return;
            }
            if(charging && byNet && Rules.LastTeam==1 && !Rules.LastServe && input.Held)return;
            if(p.action==BeachAction.Block && !input.Held && Clock-holdingRelease>.02f) p.turn=-1;
            bool queued=queuedSave==Hits && GoalTeam==0 && Receiver==0;
            if((!input.Pass && !input.RightClick && !queued) || p.turn==Hits || p.recover>Clock || (Rules.LastPlayer==0 && Clock-hitAt<.28f)) return;
            bool setting=IsSecondBall;
            if(input.RightClick && !setting && p.landAt<=Clock)return;
            BeachAction act=GoalTeam==0 ? Need : BeachAction.Pass;
            if(!setting && p.landAt>Clock && (Rules.LastTeam==0 && Rules.Touches>=2 || AttackingOverpass || input.RightClick))
                act=input.RightClick ? BeachAction.Tip : BeachAction.Spike;
            else if(High(act)) act=BeachAction.Pass;
            else if (act==BeachAction.Dive || frontRead!=Hits &&
                (queued || input.Sprint && input.Move.sqrMagnitude>.1f) &&
                ((Spot-p.feet).magnitude>1.25f || RunningRescue(p)) && !CanRunThrough(p))
                act=BeachAction.Dive;
            if(act==BeachAction.Dive && (DiveAir || DiveBehind || DiveTight))
            {
                queuedSave=-1;
                return;
            }
            float at=arrival;
            Vector3 target=Goal;
            if(GoalTeam!=0 || (act!=Need && !(High(act)&&High(Need))))
            {
                target=Forecast(Offset(act).y+(High(act) ? .6f : 0),out float dt);
                at=dt+Clock;
            }
            bool local=GoalTeam==0 && Receiver==0 && (Need==act || High(Need) && High(act));
            // Don't consume this entire possession with a click before
            // the player has even started the run-up. A later click can
            // still initiate the intended shot.
            if(GoalTeam==0 && Receiver==0 && !High(act))
            {
                float left=at-Clock;
                if(left>PlayLead(act))return;
                if(act==BeachAction.Dive && left>.34f)
                {
                    queuedSave=Hits;
                    return;
                }
            }
            if(local && Until>PlayLead(act))return;
            queuedSave=-1;
            if(act==BeachAction.Dive)charging=false;
            if(local && High(act) && p.landAt>arrival && p.jumpAt<arrival)
            {
                // Re-read the descending set at this jump's actual hand
                // height. The flight and the player's takeoff stay fixed.
                float air=arrival-p.jumpAt;
                float rise=air*(Mathf.Sqrt(19.62f*p.jumpHeight)-4.905f*air);
                if(rise>.27f)
                {
                    // Leave room for the fingers to close over the ball.
                    // Reaching for the exact arm limit can miss a falling set
                    // even when the player is directly on the approach mark.
                    float palm=Easy && act==BeachAction.Spike ? 2.12f : Offset(act).y;
                    var point=Forecast(palm+rise,out float dt);
                    if(Mathf.Abs(dt-Until)<.058f && dt>.03f)
                    {
                        target=point;
                        at=Clock+dt;
                    }
                }
            }
            bool prepared=local && VisualReady(p);
            float windup=prepared ? (High(act) ? (Easy ? .042f : .052f) : .025f) :
                act==BeachAction.Dive ? .135f : High(act) ? .122f : .091f;
            float when=Mathf.Clamp(at,Clock+windup,Clock+PlayLead(act));
            if(act==BeachAction.Pass && local && frontRead==Hits)
            {
                if(HandsHigh)
                {
                    ReachOverhead(p);
                    act=BeachAction.HighPass;
                }
                // A prepared player is already in the receiving pose.
                when=Mathf.Max(Clock,at);
            }
            Prepare(p,act,when,target);
            p.quickSet=setting && input.RightClick && act==BeachAction.Set;
        }

        internal float Gap(Runner p)
        {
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
        private void Announce(Runner p,string name,float score)
        {
            MissAdvice=null;
            if(returning>=0 && p.id/2!=returning/2)returning=-1;
            LastAction=name;
            hitAt=Impact!=null && Impact.tick==Tick ? Clock-(1-Impact.fraction)*Dt : Clock; Hits++;
            LastActor=p.id; Event=name; Strength=score;
            AppliedTrim=Bot(p.id) ? 0 : Trim;
            AppliedDrive=Bot(p.id) || name!="一传" && name!="扑救" ? 0 : PassDrive;
            Crossed=fullyAcross=false; Trim=PassDrive=0;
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
            // The shoulder alignment constraint on an overhand attack
            // does not require a teammate's set to travel parallel to the net.
            bool advance=set && !Auto && passer==1;
            float ideal=set ? (advance ? .965f : 1.14f) : Mathf.Clamp(1.68f+.073f*(depth-2),1.56f,2.14f);
            var offset=f*Flat(Offset(set ? BeachAction.Spike : BeachAction.Set));
            var wanted=new Vector3(x,0,-ideal*f)-offset;
            var d=wanted-basePos;
            float along=Vector3.Dot(v,d.normalized);
            float prep=set ? .39f : .075f;
            // Account for the distance of the delivery and time to settle.
            // The high serve receive buys the setter time. A short, clean
            // ball can be played earlier than one reaching a retreating mate.
            float haul=Flat(wanted-Players[passer].feet).magnitude;
            float travel=Mathf.InverseLerp(1.1f,6.6f,haul);
            float run=Mathf.InverseLerp(.45f,5.25f,d.magnitude-.22f*along);
            bool high=!set && !dig && Bot(passer);
            bool toPlayer=set && passer==1 && Easy && !Auto;
            if(set) time=(toPlayer ? 1.55f : 1.225f)+.23f*travel+.145f*run;
            else if(high)time=1.78f+.166f*travel+.112f*run;
            else time=(dig ? 1.415f : 1.295f)+.152f*travel+.114f*run;
            if(advance)time+=.065f*run;
            float maxTime=toPlayer ? 2.06f : set ? 1.72f : high ? 2.105f : dig ? 1.82f : 1.74f;
            float range=RangeToStop(time-wait-prep,along,maxSpeed);
            float required=d.magnitude+.19f;
            if(range<required)
            {
                float a=time,b=maxTime;
                for(int i=0;i<8;i++)
                {
                    float mid=(a+b)*.5f;
                    if(RangeToStop(mid-wait-prep,along,maxSpeed)<required)a=mid;
                    else b=mid;
                }
                time=b;
                range=RangeToStop(time-wait-prep,along,maxSpeed);
            }
            // Spend extra hang time before yielding court position. Only a
            // genuinely late partner pulls the meeting point into the backcourt.
            var ball=basePos+Vector3.ClampMagnitude(d,Mathf.Max(0,range-.12f))+offset;
            ball.x=Mathf.Clamp(ball.x,-3.62f,3.62f)+f*steer*(set ? 1.45f : 1.22f);
            ball.z=-f*Mathf.Clamp(-ball.z*f,.85f,7.35f);
            ball.y=set ? 2.842f : 2.08f;
            return ball;
        }

        // A faster set needs an approach the partner can still complete.
        // Keep the wing, give up some depth if necessary, and leave enough
        // time for a planted last step. Never alter a live flight.
        private float QuickTime(Vector3 point,ref Vector3 dest,float high)
        {
            var mate=Players[1];
            float wait=Mathf.Max(.08f,Mathf.Max(mate.recover,mate.landAt)-Clock+.08f);
            var v=Flat(mate.velocity);
            var start=Flat(mate.feet)+v*Mathf.Min(.22f,wait);
            var mark=Flat(dest)-Forward(0)*Flat(Offset(BeachAction.Spike));
            var step=mark-start;
            float along=Vector3.Dot(step.normalized,v);
            float time=.89f+.18f*Mathf.InverseLerp(.6f,5.8f,Flat(dest-point).magnitude);
            while(time<high && RangeToStop(time-wait-.385f,along,4.95f)+.45f<step.magnitude)
                time+=.025f;
            if(time>=high-.06f)return high;
            var correction=Vector3.ClampMagnitude(-step,Mathf.Clamp(step.magnitude+.08f-
                RangeToStop(time-wait-.385f,along,4.95f),0,.53f));
            dest+=correction;
            dest.x=Mathf.Clamp(dest.x,-3.62f,3.62f);
            dest.z=-Forward(0)*Mathf.Clamp(-dest.z*Forward(0),.85f,7.35f);
            return time;
        }

        private Vector3 AttackTarget(Runner p,Vector3 point,bool tip,bool power=false)
        {
            int team=p.id/2;
            float x=point.x;
            if(Bot(p.id))
            {
                float opening=Players[2-2*team].feet.x+Players[3-2*team].feet.x;
                x=Range(0,1)<.52f ? -Mathf.Sign(opening)*Range(1.2f,3.98f) : Range(-3.8f,3.8f);
                if(tip)x=point.x+Mathf.Clamp((x-point.x)*.57f,-2.65f,2.65f);
            }
            float depth=tip ? TrainingOpponent(p) ? Range(3.05f,4.46f) : Range(1.75f,3.25f) :
                Range(4.4f,7.88f);
            if(!Auto && Bot(p.id))
            {
                // Plan a safety margin *before* the shoulder turns. A hitter
                // still has to beat the block and meet the ball cleanly.
                // Keep the same number of random draws for replay.
                float margin=TrainingOpponent(p) ? .68f : .73f;
                x=Mathf.Clamp(x*margin,-2.93f,2.93f);
                if(!tip)depth=Mathf.Lerp(4.12f,TrainingOpponent(p) ? 5.97f : 6.25f,
                    Mathf.InverseLerp(4.4f,7.88f,depth));
                if(power)
                {
                    // Through the near shoulder or inside seam. Pick a
                    // corridor early enough to let a planted blocker read it.
                    x=Mathf.Lerp(Mathf.Clamp(point.x,-3.4f,3.4f),x,.57f);
                    depth+=.87f;
                }
            }
            return new Vector3(x,VolleyBall.Radius,Forward(team)*depth);
        }

        private Vector3 Shot(Runner p,Vector3 point,Vector3 target)
        {
            if(!Bot(p.id))target.x=point.x*.54f+Trim*Forward(p.id/2)*3.1f+Face(p.yaw).x*5.1f;
            return target;
        }

        private void AimSwing(Runner p)
        {
            if(p.action==BeachAction.Serve && Serving && Clock<=p.meet+.001f)
            {
                p.attackTo=ServeLine(p,p.target);
                float heading=Vector3.SignedAngle(Face(p.yaw),Flat(p.attackTo-p.target),Vector3.up);
                p.shotYaw=Mathf.MoveTowards(p.shotYaw,Mathf.Clamp(heading,-24,24),Dt*264);
                return;
            }
            if(!High(p.action) || p.turn!=Hits || Clock>p.meet+.001f)return;
            if(EasySpike(p))p.caution=Mathf.MoveTowards(p.caution,ReachError(p,p.target),Dt*6);
            p.attackTo=Shot(p,p.target,p.attackTo);
            var line=Flat(p.attackTo-p.target);
            float speed=p.action==BeachAction.Tip ? Mathf.Max(4,line.magnitude/(TrainingOpponent(p) ? 1.32f : .8f)) : TrainingOpponent(p) ? (p.powerAttack ? 13.7f : 8f) : 16;
            if(EasySpike(p))speed*=Mathf.Lerp(1,.53f,p.caution);
            var impulse=line.normalized*speed-Flat(Ball.Velocity)*.67f;
            float yaw=Vector3.SignedAngle(Face(p.yaw),impulse,Vector3.up);
            p.shotYaw=Mathf.MoveTowards(p.shotYaw,Mathf.Clamp(yaw,-48,48),Dt*421);
        }

        private void Send(Runner p,ContactEvent contact)
        {
            int id=p.id, team=id/2;
            bool serve=Serving;
            bool served=Rules.LastServe;
            if (serve)
            {
                Vector3 mark=p.Air ? p.takeoff : p.feet;
                if(!Rules.Serve(id,mark.z*Forward(team)>-8.14f || Mathf.Abs(mark.x)>3.9f,Tick/120f)) return;
                if(!ServicePositions(id))return;
            }
            else if(!Rules.Touch(id)) {FaultRebound(contact);return;}
            float s=Forward(team);
            var b=contact.point;
            Vector3 dest;
            float time;
            float steer=Bot(id) ? 0 : p.action==BeachAction.Pass ? p.platformTurn : Trim;
            bool attack=High(p.action) || Rules.Touches>=3;
            string description;
            float impact;
            if(serve)
            {
                dest=ServeLine(p,b);
                time=p.Air ? 1.15f : serviceDuration;
                description="发球"; impact=.38f;
            }
            else if(OutsideLane!=0)
            {
                // Keep the returning arc outside the original antenna.
                // The same impulse limits as a normal pass still apply.
                attack=false;
                float width=Mathf.Max(4.18f,OutsideLane*b.x);
                float depth=Mathf.Max(0,s*b.z);
                float x=Mathf.Max(3.46f,4.48f+(4.48f-width)*2.77f/Mathf.Max(.2f,depth));
                dest=new Vector3(OutsideLane*Mathf.Min(5.6f,x),.91f,-2.77f*s);
                time=Mathf.Clamp(1.42f+.047f*depth,1.42f,1.86f);
                returning=id;
                returnWing=OutsideLane;
                description="绕杆回救"; impact=.7f;
            }
            else if(attack)
            {
                if(served && b.y>2.43f+VolleyBall.Radius) {Rules.Fault(id,"高于网口进攻发球");return;}
                bool tip=p.action==BeachAction.Tip;
                bool hard=High(p.action) && !tip && b.y>2.41f;
                dest=Shot(p,b,High(p.action) ? p.attackTo : AttackTarget(p,b,tip));
                if(High(p.action))p.attackTo=dest;
                time=hard ? Mathf.Clamp((dest-b).magnitude/Range(13,18),.42f,.98f) : tip ? .82f : 1.48f;
                if(TrainingOpponent(p))
                {
                    float span=Flat(dest-b).magnitude;
                    if(hard) time=p.powerAttack ? Mathf.Clamp(span/12.4f,.52f,.77f) :
                        Mathf.Clamp(.86f+span*.025f,.98f,1.20f);
                    if(tip) time=Mathf.Clamp(1.25f+span*.027f,1.33f,1.52f);
                }
                description=hard ? (TrainingOpponent(p) && !p.powerAttack ? "控制球" : "扣球") : tip ? "轻拍" : "处理球";
                impact=hard ? (TrainingOpponent(p) && !p.powerAttack ? .85f : 1.12f) : tip ? .88f : .53f;
            }
            else
            {
                bool set=Rules.Touches==2;
                bool dig=p.action==BeachAction.Dive;
                dest=PartnerTarget(id,set,dig,steer,out time);
                if(!set && !Bot(id) && PassDrive!=0)
                {
                    // Lift and push at contact, never accelerate a ball in flight.
                    // A sprawled player has less available shoulder travel.
                    float drive=PassDrive*(dig ? .64f : 1);
                    time+=.135f*drive;
                    dest.z=-s*Mathf.Clamp(-dest.z*s-.52f*drive,.68f,7.6f);
                }
                float jitter=dig ? .47f : .115f;
                dest+=new Vector3(Range(-jitter,jitter),0,Range(-jitter,jitter));
                bool quick=set && p.quickSet && p.action==BeachAction.Set && contact.hand>=0 &&
                    contact.probe<HandSurface.Wrist && b.y>1.88f;
                if(quick)
                {
                    float high=time;
                    time=QuickTime(b,ref dest,high);
                    quick=time<high;
                }
                p.quickSet=quick;
                if(set && p.action==BeachAction.Set)
                {
                    // A small wrist correction remains possible. A late change
                    // of target cannot send a ball sideways through the shoulders.
                    var line=Flat(dest-b);
                    float heading=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
                    // When the hitter is nearly above the platform, a hand
                    // width of lateral scatter can dominate the heading.
                    // Square up the short set. Longer balls have room for
                    // the wrist to lead without twisting across the body.
                    float freedom=Mathf.Lerp(3,8.4f,Mathf.SmoothStep(0,1,(line.magnitude-.42f)/1.53f));
                    var course=Face(Mathf.MoveTowardsAngle(p.yaw,heading,freedom));
                    dest+=line.magnitude*course-line;
                    p.setHold=Clock+.21f;
                }
                description=dig ? "扑救" : quick ? "快传" : set ? "二传" : "一传";
                impact=dig ? 1.22f : set ? .64f : .54f;
            }
            if (attack || serve)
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
                    if(height>(serve ? 2.89f : p.powerAttack ? 2.59f : 2.66f) || time>1.75f) break;
                    time+=.027f;
                }
            }
            var v=serve && AuditServe.HasValue ? AuditServe.Value : VolleyBall.Aim(b,dest,time,true);
            int priorNet=Ball.NetHits;
            if(p.action==BeachAction.Spike)
            {
                // A fast arm cannot send the ball through its own fingers
                // to hit a short target. Enforce the separating impulse for
                // the normal component. Keep the player's tangential aim.
                float restitution=TrainingOpponent(p) ? (p.powerAttack ? .37f : .18f) : !Auto && p.id==1 ? .36f : .49f;
                float closing=Vector3.Dot(contact.surfaceVelocity-contact.incoming,contact.normal);
                float transfer=(1+restitution)*closing/(1+BeachPose.BallMass/BeachPose.SwingMass);
                float requested=Vector3.Dot(v-contact.incoming,contact.normal);
                v+=Mathf.Max(0,transfer-requested)*contact.normal;
            }
            if(contact.easyReceive)
            {
                var target=v;
                if(!contact.controlled || !SupportShot(contact,p.action,ref v) || v.y<5.7f)
                {
                    v=EasyLift(contact,target);
                    contact.assisted=true;
                }
                contact.controlled=true;
            }
            else if(contact.easySet)
            {
                var target=v;
                if(!contact.controlled || !SupportShot(contact,p.action,ref v) || (target-v).sqrMagnitude>.29f)
                {
                    v=target;
                    contact.assisted=true;
                }
                contact.controlled=true;
            }
            else if(!serve && p.action!=BeachAction.Spike && !SupportShot(contact,p.action,ref v))
            {
                DeflectLimb(contact,priorNet);
                return;
            }
            var spin=contact.hand<0 ?
                PatchSpin(BeachAction.Pass,contact.spinIn,contact.incoming-contact.surfaceVelocity,
                    contact.normal,Vector3.zero,v-contact.incoming,false) :
                DirectedSpin(contact,p.action,v);
            if(p.action==BeachAction.Spike || p.action==BeachAction.Tip)
                FinishStrike(contact,p.action==BeachAction.Tip,ref v,ref spin);
            if(!serve && OutsideLane==0 && EasySpike(p) && contact.hand>=0 && b.z*s<0)
                EaseRelease(p,contact,dest,time,ref v,ref spin);
            if(serve || p.action==BeachAction.Spike)
                Rigs[id].TransferPower(contact.surfaceVelocity,v-contact.incoming,p.shotYaw);
            Release(contact,v,spin);
            if(FirstPlatform() || SoftHand())ResolveGlance(id,b,contact.fraction,priorNet,false);
            p.target=b;
            Announce(p,description,impact);
            if(Rules.RallyOver || CallNetFault())return;
            if(Ball.HitRod){Rules.Fault(id,"触标志杆");return;}
            if(Ball.HitPost){Rules.Fault(id,"触网柱");return;}
            if(Ball.Landed){FloorDecision();return;}
            Plan(attack || serve ? 1-team : team);
            if(!CheckCourt(b,Ball.Position,priorNet!=Ball.NetHits))return;
            if(priorNet!=Ball.NetHits)ReadNet();
            if(attack && Blocker<0)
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
