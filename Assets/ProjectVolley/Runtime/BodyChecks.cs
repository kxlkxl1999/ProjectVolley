using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        // Check every piece of a deflected flight, not the chord between two
        // end-of-tick positions on opposite sides of a second contact.
        private static float BlockClearance(ArmPose before,ArmPose after,Vector3 p,Vector3 q,float from,float to)
        {
            float gap=float.PositiveInfinity;
            for (int side=0;side<2;side++)
            {
                var a=(side==0 ? before.left : before.right).centres;
                var b=(side==0 ? after.left : after.right).centres;
                for (int k=0;k<HandSurface.Wrist;k++)
                {
                    var x=p-Vector3.Lerp(a[k],b[k],from);
                    var y=q-Vector3.Lerp(a[k],b[k],to);
                    var near=Closest(Vector3.zero,x,y);
                    gap=Mathf.Min(gap,near.magnitude-VolleyBall.Radius-HandSurface.radii[k]);
                }
            }
            return gap;
        }

        // Shift the held block, with and without also delaying take-off.
        // The ball can meet both index fingers as they close together.
        private static void VerifyLateBlocks(TrainingTrial t)
        {
            foreach (var drill in new[] {Drill.Block,Drill.MoveBlock})
            foreach (bool shiftJump in new[] {false,true})
            {
                int blocks=0,patches=0,brushes=0;
                float worst=float.PositiveInfinity;
                for (int delay=7;delay<=16;delay++)
                {
                    t.Begin(drill,false,.2f);
                    var r=t.Report;
                    int due=Mathf.RoundToInt((r.predictedTime+.2f)/Dt);
                    int jump=shiftJump ? delay : 0;
                    for (int frame=0;frame<due+18;frame++)
                    {
                        var previous=t.last;
                        var start=t.Ball.Position;
                        int events=r.rebounds?.Length ?? 0;
                        int n=due-frame;
                        t.Tick(new MotionInput {
                            Move=drill==Drill.MoveBlock && frame<59 ? Vector2.right : Vector2.zero,
                            JumpDown=n==84-jump, JumpUp=n==NetRelease-jump, Pass=n==20-delay, Held=n<=20-delay
                        });
                        if (!r.passed) continue;
                        float from=0;
                        if (t.Clock==r.contactTime)
                        {
                            blocks++;
                            if (r.blockContacts>1) patches++;
                            start=r.contactPoint;
                            from=1-r.contactTailSeconds/Dt;
                            float first=Vector3.Dot(r.outgoing-r.surfaceVelocity,r.surfaceNormal);
                            float normal=Vector3.Dot(r.outgoing-r.blockVelocity,r.blockNormal);
                            float closing=Vector3.Dot(r.blockVelocity-r.incoming,r.blockNormal);
                            var spin=events<(r.rebounds?.Length ?? 0) ? r.rebounds[events].spinBefore : t.Ball.Spin;
                            float energy=(r.outgoing-r.blockVelocity).sqrMagnitude+
                                (2f/3)*VolleyBall.Radius*VolleyBall.Radius*spin.sqrMagnitude;
                            if (first<-.001f || closing<=0 || Mathf.Abs(normal-.66f*closing)>.001f ||
                                energy>(r.incoming-r.blockVelocity).sqrMagnitude+.001f)
                                throw new InvalidOperationException($"Block {drill} +{delay} jump={shiftJump} " +
                                    $"separation={first:F3} normal={normal:F3}/{closing:F3} energy={energy:F3}");
                        }
                        for (;events<(r.rebounds?.Length ?? 0);events++)
                        {
                            var e=r.rebounds[events];
                            float to=Mathf.Clamp(1+(e.time-t.Clock)/Dt,from,1);
                            worst=Mathf.Min(worst,BlockClearance(previous,t.last,start,e.point,from,to));
                            start=e.point+e.normal*.001f;
                            from=to;
                            brushes++;
                        }
                        worst=Mathf.Min(worst,BlockClearance(previous,t.last,start,t.Ball.Position,from,1));
                        if (worst<-.0015f)
                            throw new InvalidOperationException($"Block penetration {drill} +{delay} " +
                                $"jump={shiftJump} t={t.Clock:F4} gap={worst*1000:F2} mm");
                    }
                }
                if (blocks==0 || patches==0)
                    throw new InvalidOperationException($"No late multi-finger block {drill} jump={shiftJump}");
                Debug.Log($"Late block {drill} jump={shiftJump} contacts={blocks} patches={patches} " +
                    $"brushes={brushes} minimum gap={1000*worst:F2} mm");
            }
        }

        internal static void VerifyBody(TrainingTrial t)
        {
            VerifyTakeoffTiming(t);
            VerifyStrikeLimits();
            VerifyLateBlocks(t);
            // Use the actual posed joints to launch a short feed, never the
            // collision samples. Tick the complete drill with no action input.
            Transform Ready(Drill drill,string joint)
            {
                t.Begin(drill,false,0);
                for (int n=0;n<12;n++) t.Tick(default);
                return t.Body.Root.Find(joint);
            }
            void Brush(Vector3 target,Vector3 outward,string expected)
            {
                t.Ball.Launch(target+.405f*outward,-12f*outward,Vector3.zero,true);
                for (int n=0;n<7 && !t.Report.contacted;n++) t.Tick(default);
                var r=t.Report;
                float approach=Vector3.Dot(r.incoming-r.surfaceVelocity,r.surfaceNormal);
                float rebound=Vector3.Dot(r.outgoing-r.surfaceVelocity,r.surfaceNormal);
                if (!r.contacted || r.passed || r.presses!=0 || r.passiveTouches!=1 ||
                    r.bodyPart!=expected || approach>=0 || rebound<=0 ||
                    Mathf.Abs((r.contactPoint-r.surfacePoint).magnitude-VolleyBall.Radius)>.002f)
                    throw new InvalidOperationException($"Unplayed {t.Drill} targeting {expected}: " +
                        $"{r.bodyPart}/{r.contactSurface} incoming={approach:F2} outgoing={rebound:F2} " +
                        $"target={target:F3} hit={r.contactPoint:F3}");
            }
            Brush(Ready(Drill.Spike,"Head").position,Vector3.up,"头部");
            var hand=Ready(Drill.Block,"Right hand");
            Brush(hand.Find("Right middle 1").position,Vector3.right,"右手");
            var chest=Ready(Drill.SetHigh,"Raglan jersey");
            Brush(chest.TransformPoint(0,.31f,0),-t.Player.Forward,"躯干");
            Brush(Ready(Drill.Front,"Right upper arm").position,Vector3.right,"右上臂");
            Brush(Ready(Drill.Front,"Shorts").position,Vector3.back,"髋部");
            Brush(Ready(Drill.Front,"Thigh").TransformPoint(0,.60f,0),Vector3.left,"左大腿");
            Brush(Ready(Drill.Front,"Calf and knee pad").TransformPoint(0,.55f,0),Vector3.left,"左小腿");

            // Two balls due to hit the floor in this very step. Start the
            // second just 6 cm farther out so the floor beats the shoe.
            foreach (bool toeFirst in new[] {true,false})
            {
                var shoe=Ready(Drill.Front,"Court shoe");
                var start=shoe.TransformPoint(0,0,toeFirst ? .306f : .366f);
                start.y=VolleyBall.Radius+.008f;
                t.Ball.Launch(start,-12*shoe.forward-1.6f*Vector3.up,Vector3.zero,true);
                t.Tick(default);
                var r=t.Report;
                // The shoe itself now supplies friction. Any spin inherited
                // from the discarded floor event breaks this impulse balance.
                var expected=-1.5f/VolleyBall.Radius*Vector3.Cross(r.surfaceNormal,r.outgoing-r.incoming);
                expected*=Mathf.Exp(-.13f*r.contactTailSeconds);
                if (r.contacted!=toeFirst || r.passed || (toeFirst ?
                    r.bodyPart!="左脚" || r.passiveTouches!=1 || r.incoming.y>=0 ||
                    r.contactPoint.y<=VolleyBall.Radius || r.outgoing.y<=0 || r.landed ||
                    (t.Ball.Spin-expected).sqrMagnitude>1e-6f :
                    !r.landed || r.passiveTouches!=0))
                    throw new InvalidOperationException($"Shoe vs floor, toeFirst={toeFirst}: " +
                        $"{r.contactSurface} at {r.contactPoint:F4} v={r.outgoing:F3} landed={r.landed}");
                if (!toeFirst)
                {
                    // The same ball must still rebound off the shoe AFTER
                    // landing, without crediting the player for a save.
                    var landing=r.landingCenter;
                    var outcome=r.result;
                    float time=r.landingTime;
                    float at=t.Clock-Dt+time;
                    for (int n=0;n<4;n++) t.Tick(default);
                    if (r.afterLandingRebounds==null || r.afterLandingRebounds.Length==0 ||
                        r.afterLandingRebounds[0].surface!="左脚" || r.afterLandingRebounds[0].time<at ||
                        !r.landed || !t.Ball.Landed || r.contacted || r.passed || r.passiveTouches!=0 ||
                        r.landingCenter!=landing || t.Ball.FirstLanding!=landing || r.landingTime!=time ||
                        t.Ball.LandTime!=time || r.result!=outcome)
                        throw new InvalidOperationException($"After-landing shoe brush {r.result} " +
                            $"touches={r.passiveTouches} loose={r.afterLandingRebounds?.Length ?? 0}");
                }
            }

            // A clean miss must stay completely untouched, even when a
            // different drill would have offered a hand at that height.
            t.Begin(Drill.MoveBlock,false,0);
            for (int i=0;i<420 && !t.Ball.Landed;i++) t.Tick(default);
            if (t.Report.contacted || t.Report.passiveTouches!=0 || !t.Report.landed)
                throw new InvalidOperationException("Stationary player reached a distant moving block");

            foreach (var drill in new[] {Drill.UnderServe,Drill.OverServe,Drill.FloatServe,Drill.JumpFloat,Drill.JumpPower})
            {
                t.Begin(drill,false,0);
                t.Tick(new MotionInput {Pass=true});
                for (int n=0;n<60 && t.Clock<.18f;n++) t.Tick(default);
                if (t.Clock<.18f || t.Report.contacted || t.Report.passiveTouches!=0 || t.Ball.Velocity.y<=0)
                    throw new InvalidOperationException($"Toss failed to separate: {drill} " +
                        $"surface={t.Report.contactSurface} age={t.Clock:F3} v={t.Ball.Velocity:F2}");
            }
        }
    }
}
