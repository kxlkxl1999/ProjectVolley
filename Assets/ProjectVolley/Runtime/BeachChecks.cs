using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        // Legacy captures start at the first input of a particular rally.
        // Restore the tournament's RNG cursor before service selection.
        internal void SeekCheckDraw(int cursor)
        {
            if(Tick!=0 || draws!=0 || cursor<0 || cursor>1000000)
                throw new InvalidOperationException("Invalid beach input RNG cursor");
            while(draws<cursor)Range(0,1);
            OpeningDraw=draws;
        }

        // Use a genuine serve / pass / set rule state for each assignment.
        // The offset is relative to the technique's base, not the ball.
        private void ArrangePlayer(BeachAction act,bool easy,float side,float time)
        {
            Begin(true,easy,2);
            if(!Rules.Serve(2) || act==BeachAction.Set && !Rules.Touch(1) ||
                act==BeachAction.Spike && (!Rules.Touch(0) || !Rules.Touch(1)))
                throw new InvalidOperationException("Player outreach setup");
            Hits=act==BeachAction.Pass ? 1 : act==BeachAction.Set ? 2 : 3;
            GoalTeam=sideOfBall=Receiver=0;
            Need=act;
            arrival=time;
            Goal=new Vector3(-1.4f,High(act) ? 2.842f : Offset(act).y,-2.45f);
            Spot=Stance(Goal,act,0);
            attackBase=Players[1].feet;
            if(act==BeachAction.Set)SetStance();
            Players[0].feet=Spot+Vector3.right*side;
            Players[2].action=BeachAction.Ready;
            var from=Goal+Vector3.up*.83f+Vector3.forward*.29f;
            Ball.Launch(from,VolleyBall.Aim(from,Goal,time,true),Vector3.zero,true);
        }

        // Repeat the same incoming path with and without a deliberate
        // receive. Use the live skeleton and solver, including the cases
        // where starting the gesture changes the first contacting limb.
        internal void ProbeEasyReceive(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"receive.csv"));
            log.WriteLine("side,height,run,mode,press,tick,hand,probe,directed,assist,vy,exit,age,region");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,false);
            int touched=0,lifted=0,body=0;
            foreach(float side in new[]{-.42f,-.22f,0,.22f,.42f})
            foreach(float y in new[]{.18f,.46f,.8f,1.12f,1.44f,1.68f,1.91f})
            foreach(int run in new[]{-1,0,1})
            {
                int first=0;
                foreach(string mode in new[]{"watch","easy","last","late","pro"})
                {
                    ArrangePlayer(BeachAction.Pass,mode!="pro",0,.24f);
                    var p=Players[0];
                    var move=new Vector2(run,0);
                    p.velocity=Vector3.right*run*2;
                    var target=p.feet+new Vector3(side+run*.6f,y,.14f);
                    var from=target+new Vector3(0,.82f,1.88f);
                    Ball.Launch(from,VolleyBall.Aim(from,target,.21f,true),Vector3.zero,true);
                    Goal=Forecast(.91f,out arrival); Spot=Stance(Goal,Need,0);
                    for(int j=0;j<4;j++)Rigs[j].Reset(Players[j].feet,Players[j].yaw);
                    PoseStep();
                    int press=mode=="watch" ? -1 : mode=="last" ? first : mode=="late" ? first+1 : 7;
                    while(Tick<50 && !Rules.RallyOver && Impact==null)
                        Step(new MotionInput{Move=move,Pass=Tick+1==press});
                    var c=Impact;
                    bool hit=c!=null && c.player==0;
                    if(mode=="watch")first=hit ? Tick : 60;
                    bool liftedNow=hit && c.controlled && Ball.Velocity.y>0;
                    if((mode=="last" || mode=="easy") && first<=50 && !liftedNow)
                        throw new InvalidOperationException($"Lost reachable receive {mode} x={side}, h={y}, run={run}");
                    if(mode=="easy" && hit)
                    {
                        touched++;if(liftedNow)lifted++;if(c.hand<0)body++;
                    }
                    if(hit && ((press>Tick || press<0) && c.controlled || mode=="pro" && c.easyReceive))
                        throw new InvalidOperationException("Receive without eligible click");
                    string region=!hit ? "none" : c.hand<0 ? BodySurface.Region(c.probe) : "arm";
                    log.WriteLine(FormattableString.Invariant($"{side},{y},{run},{mode},{press},{(hit ? Tick : -1)},{c?.hand},{c?.probe},{c?.controlled},{c?.assisted},{c?.outgoing.y},{Ball.Velocity.y},{p.meet-Clock},{region}"));
                }
            }
            Debug.Log($"Beach receive sweep {lifted}/{touched} rising, body {body}");
        }

        private void VerifyReceiveChoices()
        {
            foreach(bool easy in new[]{true,false})
            foreach(bool high in new[]{false,true})
            {
                ArrangePlayer(BeachAction.Pass,easy,0,.38f);
                var p=Players[0];
                p.yaw=0;
                var at=p.feet+new Vector3(.07f,high ? 2.06f : 1.29f,high ? .33f : .58f);
                Goal=p.feet+Vector3.up*.91f;
                Ball.Launch(at+new Vector3(0,.36f,1.1f),new Vector3(0,-3,-11),Vector3.zero,true);
                ReadBodyPass(p);
                if(frontRead!=Hits || HandsHigh!=high || Until>.19f || p.turn==Hits)
                    throw new InvalidOperationException("Shoulder-height pass read or uncommanded touch");
            }
            ArrangePlayer(BeachAction.Pass,true,0,.26f);
            frontRead=Hits;
            aboveShoulders=true;
            Goal=Players[0].feet+new Vector3(0,2.12f,.32f);
            ReachOverhead(Players[0]);
            if(Players[0].jumpAt<=Clock || Players[0].landAt<=arrival || Players[0].jumpHeight>.15f)
                throw new InvalidOperationException("High pass hop must load first and stay small");
            ArrangePlayer(BeachAction.Pass,true,0,.08f);
            frontRead=Hits;
            aboveShoulders=true;
            Goal=Players[0].feet+new Vector3(0,2.12f,.32f);
            ReachOverhead(Players[0]);
            if(Players[0].landAt>Clock)throw new InvalidOperationException("Late high pass hop");

            ArrangePlayer(BeachAction.Spike,true,0,.71f);
            GoalTeam=1;
            Receiver=2;
            Need=BeachAction.Pass;
            var cover=Players[3];
            cover.turn=Hits;
            cover.feet=Spot=new Vector3(-1,0,1.12f);
            Goal=Spot+Offset(Need);
            Players[2].feet=new Vector3(1,0,5);
            cover.landAt=Clock+.15f;
            ReadShortBall();
            if(Receiver!=2)throw new InvalidOperationException("Airborne cover");
            cover.landAt=Clock;
            ReadShortBall();
            if(Receiver!=3 || cover.turn==Hits)throw new InvalidOperationException("Unclaimed short ball");
        }

        private void VerifyPlayerReach()
        {
            foreach(bool easy in new[]{true,false})
            foreach(int wing in new[]{-1,1})
            foreach(var act in new[]{BeachAction.Pass,BeachAction.Set,BeachAction.Spike})
            {
                bool attack=High(act);
                float time=attack ? .74f : .35f;
                ArrangePlayer(act,easy,wing*.43f,time);
                var p=Players[0];
                var start=p.feet;
                if(!PlayableNow)throw new InvalidOperationException("Unrecognised player stance "+act);
                SetManualView(true);
                // No click, no step. A held direction still belongs to the
                // player, including the tick the player asks for the ball.
                if(Movement(p,default)!=Vector3.zero ||
                    Movement(p,new MotionInput{Pass=true,Move=Vector2.right})!=Intent ||
                    AssistedMove!=Vector3.zero)
                    throw new InvalidOperationException("Beach step without consent");
                int end=Mathf.RoundToInt(time/Dt);
                for(int k=1;k<=end;k++)
                {
                    var input=new MotionInput {JumpDown=attack && k==1,JumpUp=attack && k==30,
                        Pass=k==(attack ? end-42 : 1)};
                    Step(input);
                }
                float error=Flat(p.feet-Spot).magnitude;
                if(p.turn!=Hits || p.action!=act || Mathf.Abs(p.meet-arrival)>.062f ||
                    error>.145f || Vector3.Dot(start-p.feet,Vector3.right)*wing<=.25f ||
                    p.controlYaw!=0 || LookAssist!=0 || attack && !p.Air)
                    throw new InvalidOperationException($"Player step {act} easy={easy} side={wing} residual={error:F3}");
                // A click far outside the short step must still miss.
                ArrangePlayer(act,easy,wing*1.41f,time);
                start=p.feet;
                Step(new MotionInput{Pass=!attack,JumpDown=attack});
                if(PlayableNow || AssistedMove!=Vector3.zero || p.feet!=start)
                    throw new InvalidOperationException("Beach remote correction "+act);
            }
        }

        // Wait after the cue, then issue a short tap. A second independent
        // delay precedes the intentional mouse click. No input on release
        // may start a second jump or turn a tap into a small hop.
        private void VerifyPressJump()
        {
            foreach(bool easy in new[]{true,false})
            foreach(var act in new[]{BeachAction.Pass,BeachAction.Set,BeachAction.Spike})
            {
                float at=-1,height=-1;
                foreach(int release in new[]{-1,0,8,23})
                {
                    ArrangePlayer(act,easy,0,.70f);
                    for(int i=0;i<45;i++)
                        Step(new MotionInput {JumpDown=i==0,JumpUp=i==release});
                    var p=Players[0];
                    if(p.jumpAt<=0 || p.landAt<=Clock || at>0 && (at!=p.jumpAt || height!=p.jumpHeight))
                        throw new InvalidOperationException($"Press jump {act}/{easy}, release={release}");
                    at=p.jumpAt;
                    height=p.jumpHeight;
                }
            }
        }

        private void VerifyReactionCues()
        {
            foreach(int frames in new[]{11,15,21})
            foreach(bool tip in new[]{false,true})
            {
                ArrangePlayer(BeachAction.Spike,true,.14f,1.23f);
                var p=Players[0];
                int prompt=-1;
                if(!StandardPosition || PressForAttack)
                    throw new InvalidOperationException("Expected a positioning cue before takeoff");
                for(int i=0;i<146;i++)
                {
                    if(prompt<0 && PressForAttack)prompt=i;
                    int tap=prompt<0 ? -1 : i-prompt-2*frames;
                    bool hit=tap==2*frames+8;
                    if(tap==0 && !PressForAttack)throw new InvalidOperationException("Short jump prompt");
                    Step(new MotionInput {JumpDown=tap==0,JumpUp=tap==8,Pass=hit && !tip,RightClick=hit && tip});
                    if(tap>=0 && PressForAttack)throw new InvalidOperationException("Duplicate jump prompt");
                    if(Rules.RallyOver)break;
                }
                if(prompt<0 || !p.Air || p.jumpHeight<.65f || p.turn!=Hits ||
                    p.action!=(tip ? BeachAction.Tip : BeachAction.Spike))
                    throw new InvalidOperationException($"Tap reaction {frames} tip={tip} {p.action}");
            }
            ArrangePlayer(BeachAction.Spike,false,0,.83f);
            Step(new MotionInput{JumpDown=true});
            if(PressForAttack || Gathering)throw new InvalidOperationException("No Pro automatic gather");
            for(int i=0;i<20;i++)Step(default);
            if(Players[0].landAt<=Clock)throw new InvalidOperationException("Press without release must take off");
            ArrangePlayer(BeachAction.Set,true,.46f,.35f);
            if(!StandardPosition)throw new InvalidOperationException("Adjustable set outside green range");
            ArrangePlayer(BeachAction.Set,true,.83f,.35f);
            if(!StandardPosition)throw new InvalidOperationException("Reachable last set step outside green range");
            ArrangePlayer(BeachAction.Set,true,1.25f,.35f);
            if(StandardPosition)throw new InvalidOperationException("Unreachable set indicated green");
        }

        private void VerifyMovingSet()
        {
            // A running setter meets the ball on the left middle fingertip.
            // Only the neighbouring index/middle pads support the release.
            // This loaded but off-centre case used to fail the .925 gate.
            ArrangePlayer(BeachAction.Set,true,0,.35f);
            var p=Players[0];
            p.turn=Hits;
            p.action=BeachAction.Set;
            p.yaw=76;
            var c=new ContactEvent {
                player=0,hand=0,probe=23,
                point=p.feet+Quaternion.Euler(0,p.yaw,0)*new Vector3(-.257f,2.095f,.134f),
                normal=new Vector3(-.338f,.874f,-.349f).normalized,
                surfaceVelocity=new Vector3(2.29f,1.73f,2.55f),
                incoming=new Vector3(-1.02f,-8.26f,1.56f)
            };
            var support=new Vector3(-.293f,.951f,-.097f).normalized;
            var desired=new Vector3(2.47f,7.80f,.636f);
            var v=desired;
            if(!SetInPlane(c,ref v) || ReleaseSet(c,support,false,ref v) ||
                !ReleaseSet(c,support,SupportedReach(c,p.action),ref v) ||
                v.y<6 || v.y>=desired.y || v.x<1.5f || Vector3.Angle(Flat(v),Flat(desired))>.1f)
                throw new InvalidOperationException("Moving one-sided set");
            var impulse=v-c.incoming;
            if(impulse.sqrMagnitude>1.95f*Vector3.Dot(c.surfaceVelocity-c.incoming,impulse)+.001f ||
                Vector3.Dot(v-c.surfaceVelocity,c.normal)<=0 ||
                ReleaseSet(c,Vector3.left,true,ref v))
                throw new InvalidOperationException("Unloaded or separating set");
            p.turn=-1;
            if(SupportedReach(c,p.action))throw new InvalidOperationException("Set without command");
            p.turn=Hits;
            c.hand=-1;
            if(SupportedReach(c,p.action))throw new InvalidOperationException("Directed body contact");
        }

        private void VerifyTargets()
        {
            Begin(true,true);
            for (int side=0;side<2;side++)
            {
                int id=2*side;
                float f=Forward(side);
                var mate=Players[id+1];
                mate.feet=new Vector3(3*f,0,-3*f);
                var pass=PartnerTarget(id,false,false,0,out var normal);
                var set=PartnerTarget(id,true,false,0,out _);
                mate.feet.z=-7.84f*f;
                var deep=PartnerTarget(id,false,false,0,out var high);
                mate.velocity=Vector3.forward*f*3.7f;
                var coming=PartnerTarget(id,false,false,0,out _);
                mate.velocity=-Vector3.forward*f*3.7f;
                var going=PartnerTarget(id,false,false,0,out _);
                mate.velocity=Vector3.zero;
                mate.feet.x=-3*f;
                var opposite=PartnerTarget(id,true,false,0,out _);
                Debug.Log($"Beach check targets side={side} pass={pass:F2} set={set:F2} back={deep:F2} advancing={coming:F2} retreating={going:F2}");
                if(pass.x*f<=.5f || pass.x*f>2 || Mathf.Abs(pass.z)>2.3f || set.x*f<2.75f ||
                    opposite.x*f>-2.75f || high<=normal || Mathf.Abs(deep.z)>4.4f ||
                    Mathf.Abs(coming.z)>=Mathf.Abs(going.z) || Mathf.Abs(going.z)>=7.5f)
                    throw new InvalidOperationException("Beach partner target or movement budget");
            }
        }

        private void VerifySetTurn()
        {
            for(int side=0;side<2;side++)
            for(int wing=-1;wing<=1;wing+=2)
            {
                Begin(true,wing>0);
                float f=Forward(side);
                Receiver=side*2;
                Need=BeachAction.Set;
                arrival=1;
                Goal=new Vector3(0,2.08f,-1.8f*f);
                var p=Players[Receiver];
                Players[Receiver^1].feet=new Vector3(wing*2.8f,0,-2.72f*f);
                SetStance();
                p.feet=Spot;
                p.action=BeachAction.Ready;
                Vector3 line=Flat(PartnerTarget(p.id,true,false,0,out _)-Goal);
                for(Tick=0;Tick<=120;Tick++)
                {
                    float previous=p.yaw;
                    FacePlay(p);
                    if(Mathf.Abs(Mathf.DeltaAngle(previous,p.yaw))>3.1f)
                        throw new InvalidOperationException("Setter snapped toward the target");
                }
                if(Vector3.Angle(Face(p.yaw),line)>1 || SetLook(p.id)<.99f ||
                    Vector3.Angle(Flat(Goal-p.feet),line)>1)
                    throw new InvalidOperationException("Set stance not square to the attack");
                if(side==0)
                {
                    Human(p,new MotionInput {Move=Vector2.up});
                    if(Vector3.Dot(p.velocity.normalized,Vector3.forward)<.999f)
                        throw new InvalidOperationException("Set pivot changed keyboard direction");
                }
            }
        }

        // A deterministic shank immediately after first contact. This
        // fixture enters only through the local Windows test switch. No
        // synthetic contacts or scores are added to a live match.
        internal void StartChaseTest(int team,int wing,float flight)
        {
            int a=team*2;
            float f=Forward(team);
            var at=new Vector3(wing*4.39f,1.04f,-.91f*f);
            var to=new Vector3(wing*5.56f,.91f,1.42f*f);
            Players[a].Reset(new Vector3(wing*3.58f,0,-.98f*f),f>0 ? 0 : 180);
            Players[a+1].Reset(new Vector3(wing*4.47f,0,-1.85f*f),f>0 ? 0 : 180);
            Players[2-a].Reset(new Vector3(-wing*.72f,0,5*f),f>0 ? 180 : 0);
            if(!Rules.Serve(2-a) || !Rules.Touch(a))throw new InvalidOperationException("Invalid chase setup");
            sideOfBall=team;
            Hits=2;
            hitAt=0;
            Tossed=true;
            Ball.Launch(at,VolleyBall.Aim(at,to,flight,true),Vector3.zero,true);
            Plan(team);
        }

        // Begin just after a first defensive contact. Use the same
        // incoming ball for either team on either edge of the net.
        internal void StartPoleTest(int team,int wing,int height)
        {
            int a=team*2;
            if(!Rules.Serve(2-a) || !Rules.Touch(a))
                throw new InvalidOperationException("Invalid post test setup");
            bool post=height==0;
            float f=Forward(team);
            Players[2-a].action=BeachAction.Ready;
            sideOfBall=GoalTeam=team;
            Hits=2;
            hitAt=0;
            Tossed=true;
            var from=new Vector3(wing*(post ? 4.765f : 3.976f),
                post ? 2.318f : height==1 ? 2.648f : 3.142f,-1.2f*f);
            Ball.Launch(from,Vector3.forward*(13.65f*f),Vector3.zero,true);
            Plan(team);
        }

        // Repeat a front-row read from the same set with two
        // different distances between the blocker and the net.
        internal void StartBandTest(float gap,bool strict)
        {
            StrictNetTest=strict;
            if(!Rules.Serve(0) || !Rules.Touch(2) || !Rules.Touch(3))
                throw new InvalidOperationException("Invalid block test setup");
            Players[0].Reset(Vector3.back*gap,0);
            Hits=3;
            front=0;
            sideOfBall=GoalTeam=1;
            hitAt=0;
            Tossed=true;
            var at=new Vector3(.1f,2.12f,1.75f);
            var to=new Vector3(.1f,2.842f,1.15f);
            Ball.Launch(at,VolleyBall.Aim(at,to,.87f,true),Vector3.zero,true);
            Plan(1);
        }
        internal static MotionInput BandInput(int k) => new MotionInput {
            JumpDown=k==1,JumpUp=k==19,Held=k>=21 && k<=92
        };
        internal static bool ChaseResult(bool chased,bool returned,float flight,BeachRules rules,int hits)
        {
            // A short shank can beat the runner. With a full approach
            // the same player must be able to go around the post and
            // give the partner a legal third touch on the way back.
            return chased && rules.RallyOver && (flight<1.62f || returned && hits>=4 &&
                !(hits==4 && rules.Reason=="四次击球"));
        }

        private void VerifyDiveAndRandomState()
        {
            Begin(true,true,2,1533);
            if(OpeningDraw!=0)throw new InvalidOperationException("Beach first point RNG");
            for(int i=0;i<11;i++)Range(0,1);
            Reset();
            var stream=new System.Random(1533);
            for(int i=0;i<11;i++)stream.NextDouble();
            if(OpeningDraw!=11 || Range(0,1)!=(float)stream.NextDouble())
                throw new InvalidOperationException("Beach opening RNG cursor");

            // A teammate deflects the ball back to the defender who is
            // already 33 ms from the end of their first diving reach.
            var actor=Players[3];
            Tick=1161;
            Hits=4;
            Receiver=3;
            Blocker=-1;
            GoalTeam=1;
            if(!Rules.Serve(2) || !Rules.Touch(0) || !Rules.Touch(1) || !Rules.Touch(2))
                throw new InvalidOperationException("Dive recovery setup");
            Need=BeachAction.Dive;
            Goal=actor.feet+Forward(1)*Vector3.forward*1.1f+Vector3.up*.29f;
            Spot=Stance(Goal,Need,1);
            arrival=Clock+.31f;
            actor.action=BeachAction.Dive;
            actor.diveYaw=actor.yaw;
            actor.turn=3;
            float prior=actor.meet=Clock+.033f;
            actor.recover=actor.meet+1.16f;
            Think(actor);
            if(actor.meet!=prior || actor.turn!=3 || actor.action!=BeachAction.Dive)
                throw new InvalidOperationException("A deflection restarted an unsupported dive");
        }

        private void VerifyChase()
        {
            foreach(int team in new[]{0,1})
            foreach(int wing in new[]{-1,1})
            foreach(float flight in new[]{1.25f,1.62f,1.97f})
            {
                Begin(true,true,2-2*team,348);
                StartChaseTest(team,wing,flight);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                bool chased=false,returned=false;
                for(int k=0;k<12000 && !Rules.RallyOver;k++)
                {
                    Step(default);
                    chased|=OutsideLane==wing && Rules.Touches==1;
                    returned|=chased && OutsideLane==0 && Rules.Touches==2 && Rules.LastTeam==team;
                }
                if(!ChaseResult(chased,returned,flight,Rules,Hits))
                    throw new InvalidOperationException($"External chase team={team} wing={wing} flight={flight} hits={Hits} reason={Rules.Reason}");
            }
            Debug.Log("Beach chase verified both teams, both wings and three flight times");
        }

        private void VerifyNetApproach()
        {
            foreach(bool swapped in new[]{false,true})
            foreach(int team in new[]{0,1})
            foreach(var act in new[]{BeachAction.Block,BeachAction.Spike,BeachAction.Set})
            {
                Begin(true,false,0,348,swapped);
                var p=Players[team*2];
                float f=Forward(team);
                p.Reset(Vector3.back*(f*1.76f),f>0 ? 0 : 180);
                p.action=act;
                p.meet=2;
                var run=Vector3.forward*(5.25f*f);
                p.velocity=run;
                bool jump=act!=BeachAction.Set;
                if(jump)Jump(p,.09f,.64f);
                for(Tick=1;Tick<=180;Tick++)
                {
                    float z=p.feet.z;
                    float speed=p.velocity.z;
                    bool flying=p.takenOff && p.landAt>Clock;
                    Drive(p,run);
                    Move(p);
                    if(flying && (Mathf.Abs(p.velocity.z-speed)>.001f ||
                        Mathf.Abs(p.feet.z-z-speed*Dt)>.0001f))
                        throw new InvalidOperationException("Midair braking on "+act);
                }
                float clearance=act==BeachAction.Block ? .65f : jump ? 1.03f : .75f;
                if(jump && !p.takenOff || p.Air || -p.feet.z*f<clearance || Mathf.Abs(p.velocity.z)>.01f)
                    throw new InvalidOperationException("Net approach on "+act);
            }
        }

        private void VerifyBandTest()
        {
            bool prior=Auto;
            Auto=false;
            foreach(bool strict in new[]{true,false})
            foreach(float gap in new[]{.27f,.97f})
            {
                Begin(true,false,0,348);
                StartBandTest(gap,strict);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                for(int k=1;k<=82 && Rules.Live;k++)Step(BandInput(k));
                var n=NetTouch;
                Debug.Log($"Beach mesh test strict={strict} gap={gap:F3} tick={Tick} hit={n?.player}/{n?.hand}/{n?.probe} action={Players[0].action} result={Rules.Reason}");
                bool intended=strict && gap<.36f;
                if((n!=null)!=intended || (intended ? Rules.Winner!=1 || n.player!=0 || n.antenna :
                    !Rules.Live || Players[0].action!=BeachAction.Block))
                    throw new InvalidOperationException("Block vs net at "+gap);
            }
            Auto=prior;
        }

        private void VerifyOrderAndFacing()
        {
            Begin(true,false,0);
            StrictNetTest=true;
            if(!Rules.Serve(0))throw new InvalidOperationException("Net order setup");
            Tick=26;
            var p=Players[1];
            float heading=p.yaw;
            p.controlYaw=heading+142;
            p.feet.y=.32f;
            p.action=BeachAction.Block;
            p.landAt=Clock+Dt;
            for(int i=0;i<17;i++)FacePlay(p);
            if(p.yaw!=heading)throw new InvalidOperationException("Airborne pivot without impulse");
            p.feet.y=0;
            FacePlay(p);
            float first=Mathf.Abs(Mathf.DeltaAngle(heading,p.yaw));
            if(first==0 || first>3)throw new InvalidOperationException("Grounded heading restart");

            // The incoming ball would land 48% of the way through this
            // tick, ahead of a sleeve touching the net at 65%.
            Ball.Launch(new Vector3(1,VolleyBall.Radius+.012f,3),Vector3.down*3,Vector3.zero,true);
            Ball.Step(Dt);
            var sleeve=new NetEntry{tick=Tick,player=2,fraction=.65f};
            pendingNet=sleeve;
            if(!BeforeNet(.14f) || BeforeNet(.74f) || CallNetFault() || NetTouch!=null)
                throw new InvalidOperationException("A later net touch displaced the floor");
            // Now an earlier dig replaces the downward part. It counts,
            // and play is still live when the blocker reaches the net.
            if(!Ball.BeforeFloor(.14f) || !Rules.Touch(3))
                throw new InvalidOperationException("Early dig setup");
            Impact=new ContactEvent{tick=Tick,player=3,fraction=.14f,radius=.04f};
            Ball.PlayStrike(new Vector3(1,.116f,3),Vector3.up*4,Vector3.zero);
            Ball.ContinueStrike(.86f*Dt);
            pendingNet=sleeve;
            if(!CallNetFault() || Rules.Winner!=0 || NetTouch!=sleeve || Rules.LastPlayer!=3 || CallNetFault())
                throw new InvalidOperationException("Dig and net contact order");
        }

        private void VerifyCourtRules()
        {
            void Check(bool ok,string name)
            {
                if(!ok) throw new InvalidOperationException("Beach court: "+name);
            }
            {
                var p=new BeachTape.Point();
                var a=new ContactEvent{tick=1,fraction=.036174f,radius=.03f};
                var b=new ContactEvent{tick=1,fraction=.27f,radius=.02f};
                var c=new ContactEvent{tick=1,fraction=.98f,radius=.02f};
                p.Append(new BeachTape.Frame{tick=0});
                p.Append(new BeachTape.Frame{tick=1,impact=a,brushes=new[]{b,c}});
                p.Append(new BeachTape.Frame{tick=2});
                p.marks.Add(1);
                Check(p.ContactOrder(a)=="  1/3" && p.ContactOrder(b)=="  2/3" &&
                    p.ContactOrder(c)=="  3/3","distinguish impacts within a step");
                Check(p.NextMark(0,1)==a.Time && p.NextMark(a.Time,1)==b.Time &&
                    p.NextMark(b.Time,1)==c.Time && p.NextMark(c.Time,1)==p.End &&
                    p.NextMark(Dt,-1)==c.Time && p.NextMark(c.Time,-1)==b.Time &&
                    p.NextMark(b.Time,-1)==a.Time && p.NextMark(a.Time,-1)==0,"substep marks");
                Check(p.StepTime(a.Time,-1)==0 && p.StepTime(c.Time,1)==Dt &&
                    p.StepTime(Dt,-1)==0 && p.StepTime(Dt,1)==p.End &&
                    p.StepTime(0,-1)==0 && p.StepTime(p.End,1)==p.End,"substep arrows");
            }
            {
                var probe=new VolleyBall { Beach=true };
                probe.Launch(new Vector3(1,VolleyBall.Radius+.004f,3),Vector3.down*3,Vector3.zero,true);
                probe.Step(Dt);
                Check(probe.FloorSpeed>2.95f,"sand event");
                probe.PlayStrike(probe.Position,Vector3.up*2,Vector3.zero);
                probe.ContinueStrike(Dt*.1f);
                Check(probe.FloorSpeed>2.95f,"same-step floor then shoe");
                probe.Step(Dt);
                probe.PlayStrike(probe.Position,Vector3.up*2,Vector3.zero);
                probe.ContinueStrike(Dt*.5f);
                Check(probe.Landed && probe.FloorSpeed==0,"shoe alone is not sand");
                probe.Launch(new Vector3(1,VolleyBall.Radius+.004f,3),Vector3.down*3,Vector3.zero,true);
                probe.Step(Dt);
                Check(probe.BeforeFloor(.02f) && probe.FloorSpeed==0,"earlier save cancels sand");
                foreach(float x in new[]{-17f,17f,11f})
                {
                    probe.Launch(new Vector3(x,1,3),new Vector3(0,-8,3),Vector3.right*12,true);
                    probe.Step(.125f);
                    Check(probe.Landed && probe.FirstLanding.y==VolleyBall.Radius,"unaltered first landing");
                    if(x==11)Check(!probe.InSea && probe.Velocity.y>0,"sand rebounds");
                    else
                    {
                        Check(probe.InSea && probe.Position.y<VolleyBall.Radius && probe.Velocity.y<0,
                            "enter water before buoyancy");
                        var first=probe.Splash;
                        probe.Step(1.5f);
                        Check(probe.Splash==first && probe.Velocity.magnitude<.06f &&
                            probe.Position.y>.06f && probe.Position.y<.09f &&
                            probe.Spin.magnitude<.07f,"float and damp below original waterline");
                    }
                }
                probe.Launch(new Vector3(12.0f,VolleyBall.Radius+.002f,3),
                    new Vector3(4,-.25f,0),Vector3.back*(4/VolleyBall.Radius),true);
                probe.Step(.05f);
                var sand=probe.FirstLanding;
                Check(probe.Landed && !probe.InSea && probe.Velocity.y==0,"roll on sand first");
                for(int i=0;i<150 && !probe.InSea;i++)probe.Step(Dt);
                Check(probe.InSea && probe.FirstLanding==sand && probe.Splash.x>sand.x &&
                    VolleyBall.Offshore(probe.Position),"roll past the shore without changing the point");
                probe.Launch(new Vector3(1,VolleyBall.Radius,4),new Vector3(1.39f,.017f,-2.67f),
                    Vector3.zero,true);
                probe.Step(.125f);
                Check(probe.Position.z<3.86f && probe.Landed && probe.Velocity.y==0,
                    "a tiny upwards nudge must not lock horizontal rolling");
            }
            {
                Begin(false,true,0,349);
                Check(Rules.Serve(0) && Rules.Touch(2) && Rules.Touch(3),"wide set");
                Players[0].feet=new Vector3(1.5f,0,-1.1f);
                Players[2].feet=new Vector3(3.03f,0,.95f);
                Ball.Launch(new Vector3(3.846106f,1.163227f,2.083054f),
                    new Vector3(1.564466f,8.505394f,-2.11285f),
                    new Vector3(-4.77561f,-2.52154f,-3.307338f),true);
                Plan(1);
                Check(outsideForecast && Blocker<0,"no jump outside the antenna");
            }
            // A low pass can still have positive forward speed when the
            // net is loading. Follow the pocket through its release before
            // assigning the next touch. Run this from both court ends.
            for(int team=0;team<2;team++)
            {
                int feeder=2-2*team;
                Begin(true,true,feeder);
                int passer=2*team+1;
                Check(Rules.Serve(feeder) && Rules.Touch(passer),"short shank");
                sideOfBall=team;
                float f=Forward(team);
                Ball.Launch(new Vector3(.459f,1.614f,-.132f*f),
                    new Vector3(1.31f,-.484f,5.161f*f),Vector3.zero,true);
                Ball.Step(Dt);
                Check(Ball.NetHits==1 && Ball.Velocity.z*f>0 && Ball.OnMesh,"net loading");
                ReadNet();
                Check(GoalTeam==team && Receiver==2*team && Goal.z*f<0,"recover our own rebound");
                Check(Rules.Touch(passer^1) && Rules.Touch(passer),"third touch");
                ReadNet();
                Check(Receiver<0 && Blocker<0 && Rules.Live,"let a trapped third ball fall");
            }

            // Replay from the last sample before the centre passed beneath
            // the net. As in Step, the landing tick goes straight to scoring.
            void LowLanding(int player,int count,Vector3 start,Vector3 velocity,Vector3 spin,int ticks,float z)
            {
                int team=player/2, feeder=2-2*team;
                Begin(true,true,feeder);
                Check(Rules.Serve(feeder) && (count==1 || Rules.Touch(player^1)) && Rules.Touch(player),
                    "low landing setup");
                sideOfBall=GoalTeam=team;
                Ball.Launch(start,velocity,spin,true);
                for(int i=1;i<=ticks;i++)
                {
                    var prior=Ball.Position;
                    Ball.Step(Dt);
                    if(i<ticks)Check(!Ball.Landed && CheckCourt(prior,Ball.Position,false) &&
                        Rules.Live && sideOfBall==team && !Crossed,"partial lower ball remains live");
                }
                Check(Ball.Landed && Mathf.Abs(Ball.FirstLanding.z-z)<.0005f,"first sand contact under net");
                FloorDecision();
                Check(Rules.Winner!=team && Rules.RallyOver &&
                    Rules.Reason==(Mathf.Abs(z)>VolleyBall.Radius ? "从网下穿过" : "网下球落沙"),
                    "lower route at first sand contact");
            }
            // Beach111 legacy1 t462, A057 t1130 and B081 t1549.
            LowLanding(0,1,new Vector3(-2.957747f,.206443f,-.009095f),new Vector3(-.82359f,-4.114992f,5.242978f),
                new Vector3(-4.82196f,-21.52531f,19.80841f),3,.11653f);
            LowLanding(0,2,new Vector3(.080055f,.385926f,-.011307f),new Vector3(1.024083f,-7.008317f,1.87862f),
                new Vector3(-2.628725f,9.262217f,-4.593768f),5,.06199f);
            LowLanding(3,1,new Vector3(-1.592872f,.324014f,.005686f),new Vector3(-.165108f,-9.119122f,-.966191f),
                new Vector3(3.825295f,-16.20498f,12.57331f),3,-.01726f);

            // Crossing the plane above or below the mesh is legal.
            foreach(float side in new[]{-1f,1f})
            {
                bool Mesh(float x,float y,out bool rod) =>
                    VolleyBall.NetEntry(new Vector3(x,y,.09f*side),new Vector3(x,y,-.09f*side),
                        .012f,out _,out rod);
                Check(!Mesh(0,2.46f,out _) && !Mesh(0,1.41f,out _) &&
                    !Mesh(4.15f,2.20f,out _) && Mesh(0,2.27f,out _) &&
                    Mesh(0,2.435f,out _) && Mesh(4,2.74f,out var rod) && rod,
                    "player reach around tape and antenna");
            }
            for(int side=0;side<2;side++)
            {
                int server=2*side, receiver=2-2*side;
                float f=side==0 ? 1 : -1;
                void Serve()
                {
                    Begin(true,true,server);
                    Check(Rules.Serve(server),"setup");
                    GoalTeam=1-side;
                }
                bool Cross(float x,float height,float z) => CheckCourt(
                    new Vector3(x,height,-.12f*f),new Vector3(x,height,z*f),false);

                Serve();
                Players[receiver].feet=new Vector3(-4,0,8*f);
                Check(ServicePositions(server),"line belongs to court");
                Players[receiver].feet.z=8.04f*f;
                Check(!ServicePositions(server) && Rules.Winner==side,"receiver outside court");
                Serve();
                Players[server^1].feet.x=4.12f;
                Check(!ServicePositions(server) && Rules.Winner!=side,"partner outside court");
                Serve();
                Check(Cross(3.88f,3.9f,.13f) && Crossed,"legal high serve");
                Serve();
                Check(!Cross(-3.94f,3.9f,.13f) && Rules.Winner!=side,"partial outside serve");
                Serve();
                Check(!Cross(3.98f,2.87f,.13f) && Rules.Reason=="触标志杆","swept antenna");
                Serve();
                Check(Cross(0,.9f,.045f) && !Crossed && Rules.Live,"under net still playable");
                Check(!CheckCourt(new Vector3(0,.9f,.045f*f),new Vector3(0,.9f,.16f*f),false) &&
                    Rules.Winner!=side,"ball completely underneath");
                Serve();
                Check(Rules.Touch(receiver) && Rules.Touch(server) && Cross(0,.4f,.035f) &&
                    Rules.Touch(server^1) && CheckCourt(new Vector3(0,.4f,.035f*f),
                    new Vector3(0,.52f,-.06f*f),false) && Rules.Live && !Crossed,"recover partial lower ball");
                foreach(bool block in new[]{false,true})
                {
                    Serve();
                    Check(Rules.Touch(receiver) && Rules.Touch(server,block) && Cross(0,2.8f,.16f),
                        "legal route above tape");
                    Ball.Launch(new Vector3(0,.11f,.018f*f),Vector3.down*2,Vector3.zero,true);
                    Ball.Step(Dt);
                    Check(Ball.Landed,"drift back close to net");
                    FloorDecision();
                    Check(Rules.Winner==side && Rules.Reason==(block ? "拦网得分" : "界内落地"),
                        "legal near-net winner");
                }
                Serve();
                Check(Cross(0,.16f,.094f),"partial lower ball before bounce");
                Ball.Launch(new Vector3(0,.108f,.094f*f),new Vector3(0,-3,5*f),Vector3.zero,true);
                Ball.Step(Dt);
                Check(Ball.Landed && Ball.FirstLanding.z*f<VolleyBall.Radius &&
                    Ball.Position.z*f>VolleyBall.Radius,"only the bounce clears the plane");
                FloorDecision();
                Check(Rules.Winner==1-side && Rules.Reason=="网下球落沙","ignore crossing after sand");
                Serve();
                Check(Rules.Touch(receiver) && Rules.Touch(receiver^1),"two touches");
                sideOfBall=1-side;
                Check(!CheckCourt(new Vector3(3.95f,3.7f,.1f*f),new Vector3(3.95f,3.7f,-.1f*f),false) &&
                    Rules.Winner==side,"partial outside second hit");
                foreach(int wing in new[]{-1,1})
                {
                    for(int height=0;height<3;height++)
                    {
                        Begin(true,true,receiver);
                        StartPoleTest(side,wing,height);
                        for(int n=0;n<16 && Rules.Live;n++)
                        {
                            var old=Ball.Position;
                            Ball.Step(Dt);
                            CheckCourt(old,Ball.Position,false);
                        }
                        Check(Rules.Winner==1-side && Rules.Reason==(height==0 ? "触网柱" : "触标志杆"),
                            "deflection at post or antenna");
                    }
                    void First(bool block=false)
                    {
                        Serve();
                        if(block)Check(Rules.Touch(receiver) && Rules.Touch(server,true),"block setup");
                        else Check(Rules.Touch(server==0 ? 2 : 0),"first setup");
                        sideOfBall=Rules.LastTeam;
                        GoalTeam=sideOfBall;
                    }
                    bool Across(float x,bool outwards)
                    {
                        float sign=Forward(Rules.LastTeam)*(outwards ? 1 : -1);
                        return CheckCourt(new Vector3(x,3.72f,-.15f*sign),new Vector3(x,3.72f,.15f*sign),false);
                    }
                    // A low ball outside the sideline but between the posts
                    // is playable until its trailing edge has gone through.
                    for(int hit=1;hit<=3;hit++)
                    {
                        First();
                        for(int j=1;j<hit;j++)Check(Rules.Touch(Rules.LastPlayer^1),"lower setup");
                        Vector3 Low(float distance) => new Vector3(wing*4.35f,.8f,-distance*f);
                        Check(CheckCourt(Low(-.08f),Low(.04f),false) && Rules.Live &&
                            !Crossed && OutsideLane==0,"partial lower crossing in side strip");
                        Check(!CheckCourt(Low(.04f),Low(.12f),false) && Rules.Winner==side &&
                            Rules.Reason=="从网下穿过","complete lower crossing in side strip");
                    }
                    First();
                    Check(CheckCourt(new Vector3(wing*5.24f,.8f,.14f*f),
                        new Vector3(wing*5.24f,.8f,-.14f*f),false) && OutsideLane==wing,
                        "low shank beyond post remains external");
                    First();
                    Check(Across(wing*5.23f,true) && OutsideLane==wing && Rules.Live &&
                        GoalTeam==Rules.LastTeam,"outward chase");
                    Check(Rules.Touch(receiver^1) && Across(wing*3.94f,false) && OutsideLane==0 &&
                        Rules.Touch(receiver) && Across(wing*1.4f,true),"same-side rescue and third hit");
                    First();
                    Check(Across(wing*3.94f,true) && Rules.Touch(receiver^1) && !Across(0,false) &&
                        Rules.Winner==side,"rescue returned between antennae");
                    First(true);
                    Check(Across(wing*5.5f,true) && Rules.Touch(server) && !Across(-wing*5.2f,false) &&
                        Rules.Winner!=side,"post cannot change sides");
                    First(true);
                    Check(Cross(wing*1.1f,4.75f,.021f) &&
                        CheckCourt(new Vector3(wing*4.96f,3.61f,.005f*f),new Vector3(wing*5.01f,3.6f,-.003f*f),false) &&
                        Rules.Live && sideOfBall==side && OutsideLane==0,"partial block comes back outside");
                }
            }
        }

        internal static void Verify()
        {
            BeachRules.Verify();
            VerifyLimbContact();
            new BeachMatch().VerifyCourtRules();
            new BeachMatch().VerifyOrderAndFacing();
            new BeachMatch().VerifyNetApproach();
            new BeachMatch().VerifySetTurn();
            new BeachMatch().VerifyReceiveChoices();
            new BeachMatch().VerifyPlayerReach();
            new BeachMatch().VerifyReactionCues();
            new BeachMatch().VerifyPressJump();
            new BeachMatch().VerifyMovingSet();
            new BeachMatch {Auto=true}.VerifyTargets();
        }
        // Use the actual articulated bodies and contact solver even for
        // long service-order simulations. A distance-only fallback changes
        // rally lengths and can conceal both misses and accidental contacts.
        internal static void VerifyMatches(Shader shader)
        {
            var root=new GameObject("Temporary match checks");
            try
            {
                var game=new BeachMatch {Auto=true,Rigs=new BeachPose[4]};
                for(int i=0;i<4;i++)game.Rigs[i]=new BeachPose(root.transform,shader,i);
                game.PoseStep=()=>BeachCourt.PoseRigs(game,false);
                game.VerifyBandTest();
                game.VerifyChase();
                game.VerifyDiveAndRandomState();
                Simulate(game);
            }
            finally {UnityEngine.Object.DestroyImmediate(root);}
        }
        private static void Simulate(BeachMatch game)
        {
            int rallies=0, hits=0, longest=0, serves=0, swaps=0;
            int sets=0;
            float maxYawError=0;
            var counts=new System.Collections.Generic.Dictionary<string,int>();
            for (int j=0;j<4;j++)
            {
                game.Begin(j!=3,true,j,100+j);
                var previousServer=new[]{-1,-1};
                int priorSet=0,priorWinner=-1,priorTeam=-1;
                while (!game.Rules.MatchOver)
                {
                    if(++rallies>480) throw new InvalidOperationException("Beach match did not finish");
                    for(int i=0;i<4;i++)game.Rigs[i].Reset(game.Players[i].feet,game.Players[i].yaw);
                    game.PoseStep();
                    var rules=game.Rules;
                    int server=rules.Server,team=server/2;
                    if(priorSet!=rules.SetNumber)
                    {
                        priorSet=rules.SetNumber;
                        previousServer[0]=previousServer[1]=-1;
                    }
                    else if(team!=priorWinner || (previousServer[team]>=0 &&
                        server!=(priorTeam==team ? previousServer[team] : previousServer[team]^1)))
                        throw new InvalidOperationException("Beach service order at point "+rallies);
                    previousServer[team]=server;
                    int us=rules.Points(0),them=rules.Points(1),actor=-1,touches=0,seen=0;
                    bool blocked=false;
                    // Reconstruct the crossing from consecutive
                    // positions, independently of the live ruling.
                    bool outsidePath=false,lowerPath=false;
                    for(int i=0;i<120*100 && !game.Rules.RallyOver;i++)
                    {
                        var prior=game.Ball.Position;
                        game.Step(default);
                        var current=game.Ball.Landed ? game.Ball.FirstLanding : game.Ball.Position;
                        if((prior.z<0)!=(current.z<0))
                        {
                            var crossing=Vector3.Lerp(prior,current,-prior.z/(current.z-prior.z));
                            lowerPath=crossing.y<1.43f && Mathf.Abs(crossing.x)<4.8f;
                            if(!lowerPath && Mathf.Abs(crossing.x)+VolleyBall.Radius>4)outsidePath=!outsidePath;
                        }
                        if(game.LastActor>=0)
                        {
                            int id=game.LastActor;
                            var hit=game.Impact;
                            if(hit==null || hit.tick!=game.Tick || hit.player!=id || hit.fraction<0 || hit.fraction>1 ||
                                Vector3.Dot(hit.incoming-hit.surfaceVelocity,hit.normal)>=0 ||
                                Vector3.Distance(hit.point,Vector3.Lerp(hit.surfaceFrom,hit.surfaceTo,hit.fraction)) >
                                    hit.radius+VolleyBall.Radius+.0002f)
                                throw new InvalidOperationException("Invalid sweep at point "+rallies);
                            if(actor<0)
                            {
                                if(id!=server || !rules.LastServe)
                                    throw new InvalidOperationException("Beach rally started without serve");
                            }
                            else
                            {
                                if(id==actor && !blocked)
                                    throw new InvalidOperationException("Uncalled consecutive hit");
                                touches=actor/2==id/2 ? touches+1 : 1;
                            }
                            blocked=game.Event=="拦网";
                            actor=id;
                            if(++seen!=game.Hits || actor!=rules.LastPlayer || touches>3 ||
                                rules.Touches!=touches || blocked!=rules.LastBlock)
                                throw new InvalidOperationException("Beach contact accounting at point "+rallies);
                        }
                        if(game.Event!=null)
                        {
                            counts.TryGetValue(game.Event,out int n);
                            counts[game.Event]=n+1;
                            if(game.Event=="二传" && game.Players[game.LastActor].action==BeachAction.Set)
                            {
                                var p=game.Players[game.LastActor];
                                var line=Flat(game.Ball.Velocity);
                                if(line.sqrMagnitude>.01f)
                                {
                                    float error=Vector3.Angle(Face(p.yaw),line);
                                    if(error>9.1f)
                                    {
                                        var c=game.Impact;
                                        var local=Quaternion.Euler(0,-p.yaw,0)*(c.point-p.feet);
                                        Debug.LogWarning($"Beach set heading {j}/{game.PointNumber}/{game.Tick}/{p.id} angle={error:F2} facing={p.yaw:F2} hand={c.hand}/{c.probe} local={local:F3} in={c.incoming:F3} arm={c.surfaceVelocity:F3} normal={c.normal:F3} out={c.outgoing:F3} next={game.Ball.Velocity:F3} brushes={game.Brushes?.Length}");
                                    }
                                    maxYawError=Mathf.Max(maxYawError,error);
                                    sets++;
                                }
                            }
                        }
                        if(!float.IsFinite(game.Ball.Position.y)) throw new InvalidOperationException("Invalid flight");
                    }
                    if(!game.Rules.RallyOver) throw new InvalidOperationException($"Endless beach rally seed={100+j} point={game.PointNumber} hits={seen} last={game.hitAt} y={game.Ball.Position.y} velocity={game.Ball.Velocity}");
                    priorWinner=rules.Winner;
                    priorTeam=team;
                    if(rules.Points(0)!=us+1-priorWinner || rules.Points(1)!=them+priorWinner ||
                        seen!=game.Hits || string.IsNullOrEmpty(rules.Reason))
                        throw new InvalidOperationException("Beach scoring at point "+rallies);
                    if(game.Ball.Landed && actor>=0)
                    {
                        var mark=game.Ball.FirstLanding;
                        if(outsidePath!=(game.OutsideLane!=0) &&
                            Mathf.Abs(mark.z)>.01f && !game.Ball.HitPost)
                            throw new InvalidOperationException($"Beach crossing path at {rallies} {mark:F4}, external={outsidePath}");
                        int loser=outsidePath || lowerPath || Mathf.Abs(mark.x)>4 || Mathf.Abs(mark.z)>8 || mark.z==0 ?
                            actor/2 : ((mark.z<0)!=rules.Swapped ? 0 : 1);
                        if(loser==priorWinner)
                            throw new InvalidOperationException($"Beach landing ownership at point {rallies}, seed {100+j}, rally {game.PointNumber}, t{game.Tick}: {rules.Reason}, actor {actor}, last {rules.LastPlayer}, {seen} contacts, swapped={rules.Swapped} mark={mark:F6}, winner={rules.Winner}, previous={game.Impact?.tick}, outside={game.OutsideLane}");
                    }
                    if(game.Rules.SideChanged) swaps++;
                    hits+=game.Hits;
                    if(game.Hits>0) serves++;
                    longest=Mathf.Max(longest,game.Hits);
                    game.Reset();
                }
            }
            Debug.Log($"Beach check simulated points={rallies} serves={serves} hits={hits} longest={longest} swaps={swaps} events={string.Join(", ",counts)}");
            Debug.Log($"Beach check overhead sets={sets} max release yaw error={maxYawError:F2} degrees");
            if(sets==0 || maxYawError>9.1f) throw new InvalidOperationException("Beach setter release direction");
            if(serves!=rallies || longest<5 || swaps<2 || !counts.ContainsKey("扣球"))
                throw new InvalidOperationException("No beach attack sequence");
        }

        // An earlier successful dig changes the rest of a replay. Restart
        // at the last approach step to isolate these plays from team tactics.
        internal void ProbeNetApproach(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"plant.csv"));
            log.WriteLine("scene,shift,launch,at,x,z,vx,vz,arrival,ballX,ballZ,hit,hand,probe,controlled,v,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            foreach(int scene in new[]{1,2,3})
            foreach(float shift in new[]{0f,-.1f,.1f})
            {
                bool turn=scene==2;
                Begin(true,true,2,519,!turn);
                if(!Rules.Serve(2) || !Rules.Touch(0) || !Rules.Touch(1))
                    throw new InvalidOperationException("Plant setup");
                Hits=3;Tick=300;
                sideOfBall=0;
                var p=Players[0];
                if(scene==1)
                {
                    p.Reset(new Vector3(4.86f+shift,0,2.18f),223.8f);
                    p.velocity=new Vector3(-3.91f,0,-4.08f);
                    Ball.Launch(new Vector3(2.68f,5.59f,1.34f),new Vector3(2.02f,-4.08f,-.39f),new Vector3(4.47f,-.07f,-.06f),true);
                }
                else if(turn)
                {
                    p.Reset(new Vector3(4.48f+shift,0,-2.26f),-42.8f);
                    p.velocity=new Vector3(-3.29f,0,4.29f);
                    Ball.Launch(new Vector3(2.84f,5.46f,-1.41f),new Vector3(1.63f,-3.66f,1.08f),new Vector3(-3.25f,-.11f,-2.01f),true);
                }
                else
                {
                    p.Reset(new Vector3(-3.98f+shift,0,2.16f),159.65f);
                    p.velocity=new Vector3(1.29f,0,-3.49f);
                    Ball.Launch(new Vector3(-2.09f,5.94f,1.2f),new Vector3(-2.12f,-2.22f,-.41f),new Vector3(-4.56f,-.54f,-.77f),true);
                }
                ResetControl();
                Players[1].Reset(new Vector3(scene==3?-1.67f:2.07f,0,turn?-2.35f:2.58f),turn?0:180);
                Plan(0);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                float eta=Until;
                var goal=Goal;
                int at=-1;
                Vector3 mark=default,carry=default;
                while(Tick<420 && Rules.Live && Impact==null)
                {
                    int age=Tick-300;
                    int first=scene==1?13:6;
                    bool swing=age==first || age==(scene==1?34:turn?28:29);
                    var move=age<(scene==1?34:turn?30:27) ? Vector2.up : Vector2.zero;
                    if(turn && age>=20 && age<30)move.x=-1;
                    Step(new MotionInput{JumpDown=age==0,Move=move,Sprint=scene!=3 && age<34,Pass=swing,Held=age>=first});
                    if(p.Air && at<0){at=Tick-300;mark=p.feet;carry=p.velocity;}
                }
                var c=Impact;
                string shot=LastAction;
                for(int j=0;j<20 && Rules.Live && Impact==c;j++)Step(default);
                log.WriteLine(FormattableString.Invariant($"{scene},{shift:F2},{at},{c?.tick-300},{mark.x:F2},{mark.z:F2},{carry.x:F3},{carry.z:F3},{eta:F3},{goal.x:F3},{goal.z:F3},{shot},{c?.hand},{c?.probe},{c?.controlled},{c?.outgoing.magnitude:F2},{Rules.Reason}"));
            }
        }

        // Re-start at the deflection. No bot input is scripted after the
        // rebound. Test both sorts of block, late landings and mirrored ends.
        internal void ProbeSecondEffort(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"recovery.csv"));
            log.WriteLine("side,easy,own,case,initial,plan,landing,hitter,after,hand,probe,control,action,touches,y,vy,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            using var runs=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"recoverySteps.csv"));
            runs.WriteLine("own,case,age,receive,plan,action,ready,x,z,yaw,gx,gz,targetY,leftY,rightY,bx,by,bz,net,lx,lz,rx,rz,phase");
            foreach(int side in new[]{1,-1})
            foreach(bool easy in new[]{true,false})
            foreach(bool own in new[]{true,false})
            foreach(string scene in new[]{"front","step","short","tooFast","player","opposite","roll"})
            {
                int serve=own?0:2;
                int first=own?3:1;
                Begin(true,easy,serve,449,side<0);
                if(!Rules.Serve(serve) || !Rules.Touch(first) || !Rules.Touch(first^1) ||
                    !Rules.Touch(first) || !Rules.Touch(own?1:3,true))
                    throw new InvalidOperationException("Rebound setup");
                Hits=5;Tick=300;hitAt=Clock;
                // This fixture begins after separation from the block.
                // No earlier skin contact is stored for a continuous brush.
                releasedHit=Hits;
                sideOfBall=0;
                Crossed=fullyAcross=!own;
                int yaw=side>0 ? 0 : 180;
                var mate=Players[1];
                bool claim=scene=="player";
                Players[0].Reset((claim ? new Vector3(.47f,0,-1.23f) : new Vector3(-2.4f,0,-4.92f))*side,yaw);
                Players[2].Reset(new Vector3(-1.7f,0,4.1f)*side,180-yaw);
                Players[3].Reset(new Vector3(2.3f,0,2.9f)*side,180-yaw);
                mate.Reset(new Vector3(claim ? -1.1f:0,0,own?-.71f:-1.13f)*side,yaw);
                mate.jumpHeight=own ? .64f : .71f;
                float fall=scene=="tooFast" ? .38f:own?.31f:.25f;
                mate.landAt=Clock+fall;
                mate.jumpAt=mate.landAt-2*Mathf.Sqrt(2*mate.jumpHeight/9.81f);
                mate.feet.y=fall*(Mathf.Sqrt(19.62f*mate.jumpHeight)-4.905f*fall);
                mate.takenOff=true;
                mate.turn=Hits-(own?1:2);
                Wind(mate,own ? BeachAction.Block : BeachAction.Spike,Clock-(own?0:.11f),new Vector3(0,2.67f,-side*.23f));
                float lateral=scene=="step" ? .91f : scene=="short" ? -.49f :
                    scene=="opposite" ? -.83f : scene=="roll" ? .34f : claim?.49f:.26f;
                var from=new Vector3(lateral*side,2.72f,-.17f*side);
                var target=new Vector3(lateral*side,.92f,(scene=="short"?-.21f:-.72f)*side);
                float time=scene=="tooFast" ? .16f:scene=="short"?.53f:.72f;
                if(scene=="roll")
                    Ball.Launch(new Vector3(lateral*side,2.61f,-.14f*side),
                        new Vector3(0,-.97f,.96f*side),Vector3.zero,true);
                else Ball.Launch(from,VolleyBall.Aim(from,target,time,true),Vector3.zero,true);
                ResetControl();Plan(0);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                int initial=Receiver;
                var planned=Need;
                while(Tick<467 && Rules.Live && Impact==null)
                {
                    Step(new MotionInput{Pass=claim && Tick==366});
                    if(side>0 && easy)
                        runs.WriteLine(FormattableString.Invariant($"{own},{scene},{Tick-300},{Receiver},{Need},{mate.action},{mate.turn==Hits},{mate.feet.x:F3},{mate.feet.z:F3},{mate.yaw:F1},{Spot.x:F3},{Spot.z:F3},{mate.target.y:F3},{Rigs[1].LeftHand.y:F3},{Rigs[1].RightHand.y:F3},{Ball.Position.x:F3},{Ball.Position.y:F3},{Ball.Position.z:F3},{Ball.NetHits},{Rigs[1].LeftHand.x:F3},{Rigs[1].LeftHand.z:F3},{Rigs[1].RightHand.x:F3},{Rigs[1].RightHand.z:F3},{Clock-mate.meet:F3}"));
                }
                var c=Impact;
                log.WriteLine(FormattableString.Invariant($"{side},{easy},{own},{scene},{initial},{planned},{fall:F2},{c?.player},{Tick-300},{c?.hand},{c?.probe},{c?.controlled},{LastAction},{Rules.Touches},{Ball.Position.y:F3},{Ball.Velocity.y:F3},{Rules.Reason}"));
            }
        }

        internal void ProbePartner(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"partner.csv"));
            log.WriteLine("side,easy,scene,leave,claimed,hitter,tick,action,probe,controlled,x,y,z,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            foreach(int side in new[]{1,-1})
            foreach(bool easy in new[]{true,false})
            foreach(string scenario in new[]{"long","near","inside","return","call","wide"})
            {
                bool volunteer=scenario=="call" || scenario=="wide";
                bool bump=scenario=="return" || volunteer;
                Begin(true,easy,0,1048,side<0);
                if(!Rules.Serve(0) || !Rules.Touch(3) || !bump && (!Rules.Touch(2) || !Rules.Touch(3)))
                    throw new InvalidOperationException("Coverage setup");
                Hits=bump ? 2 : 4;
                Tick=300;
                sideOfBall=1;
                int yaw=side>0 ? 0 : 180;
                Players[0].Reset((bump ? new Vector3(1.61f,0,-.85f) : new Vector3(.42f,0,-.66f))*side,yaw);
                Players[1].Reset((bump ? new Vector3(-.3f,0,-5.11f) : new Vector3(-.54f,0,-4.73f))*side,yaw);
                Players[2].Reset(new Vector3(2.3f,0,3.4f)*side,yaw+180);
                Players[3].Reset(new Vector3(-2.5f,0,3.6f)*side,yaw+180);
                if(bump)
                {
                    Ball.Launch(new Vector3(-1.25f*side,1.11f,1.29f*side),new Vector3(.70f*side,9.83f,-1.55f*side),
                        new Vector3(1.76f*side,-15.48f,17.26f*side),true);
                }
                else
                {
                    float speed=scenario=="long" ? 9.88f : scenario=="near" ? 9.56f : 8.14f;
                    Ball.Launch(new Vector3(1.69f*side,2.86f,1.08f*side),new Vector3(.61f*side,2.86f,-speed*side),
                        new Vector3(-12.05f*side,-.54f,1.57f*side),true);
                }
                ResetControl();
                Plan(bump ? 1 : 0);
                if(volunteer)Players[0].Reset((scenario=="wide" ? new Vector3(.05f,0,-2.29f) : new Vector3(-.36f,0,-1.55f))*side,yaw);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                bool leave=false,claimed=false;
                while(Tick<597 && Rules.Live && Impact==null)
                {
                    leave|=PartnerLeavesOut;
                    bool call=volunteer && !claimed && Crossed && Until<.20f;
                    Step(new MotionInput{Pass=call});
                    claimed|=call;
                }
                var c=Impact;
                var at=c?.point ?? Ball.FirstLanding;
                log.WriteLine(FormattableString.Invariant($"{side},{easy},{scenario},{leave},{claimed},{c?.player},{Tick-300},{LastAction},{c?.probe},{c?.controlled},{at.x:F2},{at.y:F2},{at.z:F2},{Rules.Reason}"));
            }
        }

        internal void ProbeOverpass(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"overpass.csv"));
            log.WriteLine("side,easy,serve,delay,choice,tick,action,shot,hand,control,ballY,velZ,landed,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            foreach(int side in new[]{1,-1})
            foreach(bool easy in new[]{true,false})
            foreach(int delay in new[]{2,15,24,31})
            foreach(int choice in new[]{0,1,2,3})
            {
                Begin(true,easy,2,381,side==1);
                bool serve=choice==3;
                if(!Rules.Serve(2) || !serve && (!Rules.Touch(0) || !Rules.Touch(3)))
                    throw new InvalidOperationException("Overpass setup");
                Hits=serve ? 1 : 3;
                Tick=300;
                sideOfBall=0;
                Players[0].Reset(new Vector3(.04f,0,.62f)*side,side>0?187:7);
                Players[1].Reset(new Vector3(-.4f,0,4.25f)*side,side>0?180:0);
                Ball.Launch(new Vector3(.5f*side,4.72f,.29f*side),
                    new Vector3(-1.298f*side,-4.28f,.7734f*side),
                    new Vector3(2.032f*side,1.983f,-2.422f*side),true);
                Crossed=fullyAcross=true;
                Plan(0);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                while(Tick<400 && Rules.Live && Impact==null)
                {
                    int age=Tick-300;
                    bool press=age==delay;
                    Step(new MotionInput{JumpDown=age==0,JumpUp=age==12,Pass=press && (choice==1 || serve),
                        RightClick=press && choice==2,Held=(choice==1 || serve) && age>=delay && age<34});
                    if(serve && AttackingOverpass)throw new InvalidOperationException("Attacked a serve");
                }
                string move=Players[0].action.ToString(),shot=LastAction;
                int at=Tick;
                var c=Impact;
                float height=Ball.Position.y,speed=Ball.Velocity.z*side;
                while(Tick<535 && Rules.Live && Impact==c)Step(default);
                log.WriteLine(FormattableString.Invariant($"{side},{easy},{serve},{delay},{choice},{at-300},{move},{shot},{c?.hand},{c?.controlled},{height:F3},{speed:F3},{Ball.Landed},{Rules.Reason}"));
            }
        }

        // Replay a cross-shoulder pass at the brow in isolation.
        internal void ProbeOverheadWindow(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"setting.csv"));
            log.WriteLine("mirror,shift,key,tap,green,tick,hand,probe,control,kind,vy,follow,delay,tip,apex,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            foreach(int wing in new[]{1,-1})
            foreach(float shift in new[]{0,-.09f,.09f})
            foreach(int key in new[]{1,2,0})
            foreach(int tap in new[]{53,65,71,74,77})
            {
                if(key==0 && tap!=71)continue;
                Begin(true,true,2,903,true);
                if(!Rules.Serve(2) || !Rules.Touch(1))throw new InvalidOperationException("Overhead setup");
                Hits=2;
                sideOfBall=0;
                var p=Players[0];
                p.Reset(new Vector3(.22f*wing,0,1.47f+shift),-99*wing);
                p.controlYaw=-50*wing;
                Players[1].Reset(new Vector3(-1.73f*wing,0,3.80f),180);
                Ball.Launch(new Vector3(-.1985f*wing,5.7f,2.928f),new Vector3(.5166f*wing,-2.4775f,-1.869f),
                    new Vector3(5.016f,4.693f*wing,3.726f*wing),true);
                Plan(0);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                bool green=false;
                while(Tick<130 && Rules.Live && Impact==null)
                {
                    bool press=Tick+1==tap;
                    if(press)green=StandardPosition;
                    Step(new MotionInput{Pass=press && key==1,RightClick=press && key==2});
                }
                var c=Impact;
                string first=LastAction;
                float peak=Ball.Position.y;
                while(c!=null && Tick<330 && Rules.Live && Impact==c)
                {
                    Step(default);
                    peak=Mathf.Max(peak,Ball.Position.y);
                }
                bool follow=Impact!=c && Impact?.player==1;
                if(key==0 ? c?.controlled==true : c?.player!=0 || !c.controlled || !green ||
                    first!=(key==2 ? "快传" : "二传") || !follow)
                    throw new InvalidOperationException($"Overhead response wing={wing}, z={shift}, key={key}, tick={tap}");
                log.WriteLine(FormattableString.Invariant($"{wing},{shift},{key},{tap},{green},{c?.tick},{c?.hand},{c?.probe},{c?.controlled},{first},{c?.outgoing.y:F3},{follow},{(follow ? Tick-c.tick : 0)},{LastAction},{peak:F3},{Rules.Reason}"));
            }
        }

        // The same high set, with real footwork and hand contacts. Vary the
        // decision seed and defensive timing, not the outcome of the block.
        internal void ProbePowerBlocks(string folder,int samples)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"power.csv"));
            log.WriteLine("seed,easy,reaction,gap,attacker,kind,committed,hit,hand,h,v,vz,vy,netHeight,block,blockedAt,end,lag,faultHand,faultProbe,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,true);
            int powers=0,blocked=0,fourthHits=0;
            for(int n=0;n<samples;n++)
            {
                int seed=1342+n;
                bool easy=(n&1)==0;
                Begin(true,easy,0,seed);
                float gap=.49f+n%4*.07f;
                StartBandTest(gap,false);
                int id=Receiver;
                var hitter=Players[id];
                hitter.Reset(Spot+Vector3.forward*.91f,180);
                Players[id^1].Reset(new Vector3(-2.45f,0,1.68f),180);
                for(int i=0;i<4;i++)Rigs[i].Reset(Players[i].feet,Players[i].yaw);
                PoseStep();
                int reaction=n%3==0 ? 22 : n%3==1 ? 30 : 42;
                int jump=26+reaction;
                int hit=0,block=0,hand=-2;
                bool power=false;
                float net=0,height=0;
                string kind="";
                Vector3 v=default;
                while(Tick<165 && Rules.Live)
                {
                    Step(new MotionInput{JumpDown=Tick==jump, Held=Tick>=jump+5});
                    if(hit==0 && LastActor==id)
                    {
                        hit=Tick;
                        kind=Event;
                        height=Ball.Position.y;
                        power=hitter.powerAttack;
                        hand=Impact?.hand ?? -2;
                        v=Ball.Velocity;
                    }
                    if(hit==0)continue;
                    if(net==0 && Ball.Position.z<=0)net=Ball.Position.y;
                    if(LastActor==0 && Event=="拦网")block=Tick;
                    if(LastActor>=0 && Tick>hit || Ball.Position.z< -1.45f)break;
                }
                if(power) powers++;
                if(block>0 && power) blocked++;
                if(Rules.Reason=="四次击球")fourthHits++;
                log.WriteLine(FormattableString.Invariant($"{seed},{easy},{reaction},{gap:F2},{id},{kind},{power},{hit},{hand},{height:F3},{v.magnitude:F3},{v.z:F3},{v.y:F3},{net:F3},{block>0},{block},{Tick},{strikeTurn.magnitude:F3},{Brushes?[0].hand},{Brushes?[0].probe},{Rules.Reason}"));
            }
            Debug.Log($"Power attack sample {powers}/{samples}, blocks {blocked}, fourth hits {fourthHits}");
            if(samples>=90 && (powers<.18f*samples || powers>.42f*samples || blocked<.25f*powers || fourthHits>0))
                throw new InvalidOperationException("Power attacks or blocks out of range");
        }

        internal void ProbeEasySetAndSpike(string folder)
        {
            using var log=new System.IO.StreamWriter(System.IO.Path.Combine(folder,"position.csv"));
            log.WriteLine("mode,action,wing,dx,dz,input,jumpTick,jumpGreen,clickTick,clickGreen,actor,tick,seconds,hand,probe,region,controlled,assisted,speed,vy,exitSpeed,blocker,crossed,blocked,freeX,freeZ,freeIn,reason");
            Auto=false;
            PoseStep=()=>BeachCourt.PoseRigs(this,false);
            var free=new VolleyBall{Beach=true};
            var digits=new[]{"拇指","食指","中指","无名指","小指"};
            var links=new[]{"根部","中段","末节","指尖"};
            string Region(ContactEvent hit)
            {
                if(hit==null)return "";
                if(hit.hand<0)return BodySurface.Region(hit.probe);
                string side=hit.hand==0 ? "左" : "右";
                int i=hit.probe-HandSurface.PadCount;
                if(i<0)return side+"手掌";
                if(hit.probe<HandSurface.Wrist)return side+digits[i/4]+links[i%4];
                int j=hit.probe-HandSurface.Wrist;
                return side+(j<2 ? "手腕" : j<9 ? "前臂" : "肘");
            }
            foreach(bool easy in new[]{true,false})
            foreach(var act in new[]{BeachAction.Pass,BeachAction.Set,BeachAction.Spike})
            foreach(int wing in new[]{-1,1})
            foreach(bool lateral in new[]{true,false})
            foreach(float distance in new[]{-1.41f,-.83f,-.75f,-.6f,-.45f,-.25f,0,.25f,.45f,.6f,.75f,.83f,1.41f})
            foreach(bool press in new[]{true,false})
            {
                if(!lateral && distance==0)continue;
                bool attack=High(act);
                // Allow the setter to turn via FacePlay before the click.
                float time=attack ? .74f : act==BeachAction.Set ? .65f : .35f;
                ArrangePlayer(act,easy,0,time);
                if(wing>0)
                {
                    for(int j=1;j<4;j++)Players[j].feet.x*=-1;
                    attackBase=Players[1].feet;
                    Goal.x*=-1;
                    Spot=Stance(Goal,act,0);
                    if(act==BeachAction.Set)SetStance();
                    var from=Ball.Position;
                    from.x*=-1;
                    Ball.Launch(from,VolleyBall.Aim(from,Goal,time,true),Vector3.zero,true);
                }
                var offset=(lateral ? Vector3.right : Vector3.forward)*distance;
                Players[0].feet=Spot+offset;
                if(attack)Plan(0); // Include live blocker assignment and approach.
                int defender=Blocker;
                for(int j=0;j<4;j++)Rigs[j].Reset(Players[j].feet,Players[j].yaw);
                PoseStep();
                int click=Mathf.Max(1,Mathf.RoundToInt(time/Dt)-42);
                bool? jumpGreen=null,clickGreen=null;
                while(Tick<180 && !Rules.RallyOver && Impact==null)
                {
                    int k=Tick+1;
                    if(press && attack && k==1)jumpGreen=StandardPosition;
                    if(press && k==click)clickGreen=StandardPosition;
                    Step(new MotionInput{JumpDown=press && attack && k==1,
                        JumpUp=press && attack && k==30,Pass=press && k==click});
                }
                var c=Impact;
                float? exit=c==null ? (float?)null : Ball.Velocity.magnitude;
                bool? crossed=null,blocked=null,inside=null;
                float? x=null,z=null;
                if(attack && c?.player==0)
                {
                    // Fork at release before any defender can change the flight.
                    free.PreviewFrom(Ball);
                    for(int j=0;j<540 && !free.Landed;j++)free.Step(Dt);
                    if(free.Landed)
                    {
                        var mark=free.FirstLanding;
                        x=mark.x;z=mark.z;
                        inside=Mathf.Abs(mark.x)<=4 && mark.z>0 && mark.z<=8;
                    }
                    crossed=blocked=false;
                    while(Tick<c.tick+540 && Rules.Live)
                    {
                        Step(default);
                        if(Crossed)crossed=true;
                        if(Impact==c)continue;
                        // Announce clears Crossed on a same-tick block or dig.
                        if(Impact!=null && Impact.player>=2)
                        {
                            crossed=true;
                            blocked=Impact.block;
                        }
                        break;
                    }
                }
                if(easy && press && Mathf.Abs(distance)<=.83f && (attack ? jumpGreen : clickGreen)!=true)
                    throw new InvalidOperationException($"Reachable position not green {act}, wing {wing}, offset {offset}");
                if(easy && press && (attack ? jumpGreen : clickGreen)==true &&
                    (c?.player!=0 || !c.controlled || (attack ? inside!=true : c.outgoing.y<4.5f)))
                    throw new InvalidOperationException($"Unplayable green {act}, wing {wing}, offset {offset}");
                if(easy && !press && c!=null && c.player==0 && c.assisted)
                    throw new InvalidOperationException($"Assisted without input {act}, offset {offset}");
                log.WriteLine(FormattableString.Invariant($"{(easy ? "easy" : "pro")},{act},{wing},{offset.x},{offset.z},{press},{(jumpGreen.HasValue ? 1 : -1)},{jumpGreen},{(clickGreen.HasValue ? click : -1)},{clickGreen},{c?.player},{c?.tick},{c?.Time:F5},{c?.hand},{c?.probe},{Region(c)},{c?.controlled},{c?.assisted},{c?.outgoing.magnitude:F3},{c?.outgoing.y:F3},{exit:F3},{defender},{crossed},{blocked},{x:F3},{z:F3},{inside},{Rules.Reason}"));
            }
        }
    }
}
