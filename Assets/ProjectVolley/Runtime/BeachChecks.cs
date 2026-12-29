using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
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

        private void VerifyCourtRules()
        {
            void Check(bool ok,string name)
            {
                if(!ok) throw new InvalidOperationException("Beach court: "+name);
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
                Check(Rules.Touch(receiver) && Rules.Touch(receiver^1),"two touches");
                sideOfBall=1-side;
                Check(!CheckCourt(new Vector3(3.95f,3.7f,.1f*f),new Vector3(3.95f,3.7f,-.1f*f),false) &&
                    Rules.Winner==side,"partial outside second hit");
            }
        }

        internal static void Verify()
        {
            BeachRules.Verify();
            VerifyLimbContact();
            new BeachMatch().VerifyCourtRules();
            new BeachMatch().VerifySetTurn();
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
                    for(int i=0;i<120*100 && !game.Rules.RallyOver;i++)
                    {
                        game.Step(default);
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
                                    maxYawError=Mathf.Max(maxYawError,Vector3.Angle(Face(p.yaw),line));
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
                        int loser=Mathf.Abs(mark.x)>4 || Mathf.Abs(mark.z)>8 || mark.z==0 ?
                            actor/2 : ((mark.z<0)!=rules.Swapped ? 0 : 1);
                        if(loser==priorWinner)
                            throw new InvalidOperationException("Beach landing ownership at point "+rallies);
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
    }
}
