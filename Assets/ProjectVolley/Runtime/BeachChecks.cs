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

        internal static void Verify()
        {
            BeachRules.Verify();
            new BeachMatch().VerifySetTurn();
            var game=new BeachMatch {Auto=true};
            game.VerifyTargets();
            int rallies=0, hits=0, longest=0, serves=0, swaps=0;
            int sets=0;
            float maxYawError=0;
            var counts=new System.Collections.Generic.Dictionary<string,int>();
            for (int j=0;j<4;j++)
            {
                game.Begin(j!=3,true,j,100+j);
                while (!game.Rules.MatchOver)
                {
                    if(++rallies>480) throw new InvalidOperationException("Beach match did not finish");
                    for(int i=0;i<120*100 && !game.Rules.RallyOver;i++)
                    {
                        game.Step(default);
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
                    if(!game.Rules.RallyOver) throw new InvalidOperationException("Endless beach rally");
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
