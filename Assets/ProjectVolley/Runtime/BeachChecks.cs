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

        internal static void Verify()
        {
            BeachRules.Verify();
            var game=new BeachMatch {Auto=true};
            game.VerifyTargets();
            int rallies=0, hits=0, longest=0, serves=0, swaps=0;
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
            if(serves!=rallies || longest<5 || swaps<2 || !counts.ContainsKey("扣球"))
                throw new InvalidOperationException("No beach attack sequence");
        }
    }
}
