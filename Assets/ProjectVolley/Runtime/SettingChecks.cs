using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        // Drive the real input path. Sample the flight after release, including
        // the free ball when a player never reaches the low or tight pass.
        private static void VerifySetting(TrainingTrial t)
        {
            TrialReport Play(Drill drill,bool easy,bool active=true,int number=0,bool move=true,int? lead=null,bool quick=false)
            {
                t.Begin(drill,easy,.2f);
                bool jump = drill == Drill.JumpSet || drill == Drill.Dump || drill == Drill.OneSet;
                bool fast = quick || drill == Drill.SetQuick || drill == Drill.LowSet;
                int due = Mathf.RoundToInt((t.Report.predictedTime+.2f)/Dt);
                float early = 0, middle = 0, priorPalm = 0, cushionBottom = 0;
                float releaseSpeed = 0;
                var wrist = t.Body.Root.Find("Right hand");
                var chest = t.Body.Root.Find("Raglan jersey");
                var shoulder = t.Body.Root.Find("Right upper arm");
                var elbow = t.Body.Root.Find("Right forearm");
                float Bend() => Vector3.Angle(elbow.position-shoulder.position,wrist.position-elbow.position);
                var neck = t.Body.Root.Find("Neck");
                var skull = t.Body.Root.Find("Head");
                var finger = wrist.Find("Right middle 1").Find("Right middle 2");
                Quaternion loadedWrist = Quaternion.identity, loadedFinger = Quaternion.identity;
                bool pin = false;
                for (int n=due;n>=-390 && !t.Ball.Landed;--n)
                {
                    bool press = n == (lead ?? (easy ? 30 : 20)) && active;
                    var lastPalm = t.last.r1;
                    var priorSocket = chest.InverseTransformPoint(shoulder.position);
                    float priorBend = Bend();
                    t.Tick(new MotionInput {
                        Move = move && drill == Drill.LowSet && n <= 120 ? Vector2.up : Vector2.zero,
                        Sprint = drill == Drill.LowSet,
                        JumpDown = move && jump && n == 84,
                        JumpUp = move && jump && n == NetRelease,
                        Pass = press && !fast, RightClick = press && fast,
                        SetTarget = n == 10 ? number : 0
                    });
                    if(!move && drill==Drill.OneSet && t.Report.contacted && t.Ball.NetHits==0)
                        throw new InvalidOperationException("Standing reach intercepted the set before the tape");
                    if (jump && t.Report.passed && !t.Player.Grounded && t.Clock-t.Report.contactTime<.16f)
                    {
                        // Check the final pressed pose, including the airborne
                        // mass correction, rather than the intermediate reach.
                        var socket=chest.InverseTransformPoint(shoulder.position);
                        if (socket.y>.483f+.115f || socket.y-priorSocket.y>.012f)
                            throw new InvalidOperationException($"Set shoulder lift {drill}: {priorSocket:F4} to {socket:F4}");
                        if (Mathf.Abs(Bend()-priorBend)>17)
                            throw new InvalidOperationException($"Set elbow snap {drill}: {priorBend:F1} to {Bend():F1}");
                        var collar=chest.TransformPoint(Vector3.up*.526f);
                        var baseOfHead=skull.TransformPoint(new Vector3(0,-.068f,-.025f));
                        if (Vector3.Distance(neck.position,collar)>.0001f ||
                            Vector3.Distance(neck.TransformPoint(Vector3.up),baseOfHead)>.0001f)
                            throw new InvalidOperationException($"Set neck detached {drill} at {t.Clock:F3}");
                    }
                    if (t.Report.passed && t.Ball.Velocity.y<0 && t.Ball.Position.y >= 2.94f &&
                        t.Ball.Position.y < 3.01f && Mathf.Abs(t.Ball.Position.x+3.95f)<.35f) pin=true;
                    if (drill==Drill.LowSet && t.Report.passed && t.Clock-t.Report.contactTime<Dt*.5f)
                        VerifySetPlatform(t);
                    if (drill==Drill.LowSet && t.Report.passed && t.Clock-t.Report.contactTime<.13f)
                    {
                        // At sprint speed the runner can catch up to the
                        // departing pass before it clears forehead height.
                        for (int i=0;i<BodySurface.Radii.Length;i++)
                        {
                            float room = Vector3.Distance(t.Ball.Position,t.last.body.position[i]) -
                                VolleyBall.Radius-BodySurface.Radii[i];
                            if (room<0)
                                throw new InvalidOperationException($"Low set struck body {i} in {t.Report.mode}: {room:F3} m "+
                                    $"at {t.Clock:F3}, hit {t.Report.contactTime:F3}, point={t.Report.contactPoint:F3}, "+
                                    $"ball={t.Ball.Position:F3}, body={t.last.body.position[i]:F3}");
                        }
                    }
                    // Inspect the arm relative to the player's feet on jumps.
                    // On a running low dig the platform is travelling forward,
                    // and the stride can move both forearms down in mid-swing.
                    if (active && move && lead == null && n <= 8 && n >= 3)
                    {
                        float palm = drill == Drill.LowSet ? Vector3.Dot(t.last.Hands,t.Player.Forward) :
                            t.last.r1.y-t.Player.Feet.y;
                        if (n < 8 && palm-priorPalm < .001f)
                            throw new InvalidOperationException($"Set stalled: {drill}/{t.Report.mode} n={n} delta={palm-priorPalm}");
                        priorPalm = palm;
                    }
                    if (drill == Drill.SetHigh && (n == 212 || n == 130 || n == 52))
                    {
                        t.Body.ArmPoints(out var left,out _,out var right,out var hand);
                        if (n == 212) early = hand.y;
                        if (n == 130) middle = hand.y;
                        if (n == 52)
                        {
                            if (middle < early+.15f || hand.y < middle+.15f || hand.y < 1.68f)
                                throw new InvalidOperationException($"Set gather: {early}, {middle}, {hand.y}");
                            var l = left-t.Body.Root.Find("Left shoulder").position;
                            var r = right-t.Body.Root.Find("Right shoulder").position;
                            if (Vector3.Dot(l,t.Player.Forward) < .12f || Vector3.Dot(r,t.Player.Forward) < .12f ||
                                Vector3.Dot(l,t.Player.Right) > -.09f || Vector3.Dot(r,t.Player.Right) < .09f)
                                throw new InvalidOperationException($"Set elbow plane: {l}, {r}");
                            // At the brow the thumb web and part of the back of
                            // each hand must be visible, with soft index joints.
                            var head = t.Body.Root.Find("Head").position;
                            foreach (string prefix in new[] {"Left ", "Right "})
                            {
                                var palm = t.Body.Root.Find(prefix+"hand");
                                var joint = palm.Find(prefix+"index 1").Find(prefix+"index 2");
                                float flex = Quaternion.Angle(Quaternion.identity,joint.localRotation);
                                float back = Vector3.Dot(palm.up,(head-palm.position).normalized);
                                if (back<.42f || flex<10 || flex>25)
                                    throw new InvalidOperationException($"Set gather {prefix} back={back:F2} index={flex:F1}");
                            }
                            if (!t.SetterLocked || t.SetViewYaw(-60) != t.SetViewYaw(60))
                                throw new InvalidOperationException("Setter tracked incoming horizontal motion");
                        }
                    }
                    if (drill == Drill.OneSet && n == 43)
                    {
                        t.Body.ArmPoints(out _,out _,out _,out var hand);
                        if (!t.Player.Grounded || Mathf.Abs(Vector3.Dot(hand-t.Player.Feet,t.Player.Right)) > .18f)
                            throw new InvalidOperationException("Tape reach before takeoff");
                    }
                    if (drill == Drill.SetHigh && t.Report.passed)
                    {
                        float age = t.Clock-t.Report.contactTime;
                        int tick = Mathf.RoundToInt(age/Dt);
                        if (tick==CushionTime) releaseSpeed = (t.last.r1-lastPalm).magnitude/Dt;
                        if (tick==CushionTime+1 && number==0 && !lead.HasValue &&
                            (t.last.r1-lastPalm).magnitude < .25f*releaseSpeed*Dt)
                            throw new InvalidOperationException("Setting hand stopped abruptly on release");
                        if (tick == 2)
                        {
                            cushionBottom = t.last.Hands.y;
                            loadedWrist = wrist.localRotation;
                            loadedFinger = finger.localRotation;
                        }
                        if (tick == CushionTime &&
                            (Quaternion.Angle(wrist.localRotation,loadedWrist)<8 ||
                             Quaternion.Angle(finger.localRotation,loadedFinger)<12))
                            throw new InvalidOperationException("Overhead set lacked independent wrist and finger release");
                        if (tick == CushionTime && t.last.Hands.y-cushionBottom < .042f)
                            throw new InvalidOperationException($"Set arms lagged ball release: rise={t.last.Hands.y-cushionBottom:F3}");
                        if ((age < Dt*.5f && t.Ball.Velocity.y >= 0) ||
                            (age > .055f && age < .09f && t.Ball.Velocity.y <= 0))
                            throw new InvalidOperationException($"Set cushion/release at {age}s");
                    }
                    if (drill == Drill.Dump && t.Report.passed)
                    {
                        float age = t.Clock-t.Report.contactTime;
                        if ((age < .35f && !t.LockView) || (age < .08f && t.SetViewYaw(65) > 6) ||
                            (age > .43f && t.LockView))
                            throw new InvalidOperationException($"Dump follow-through at {age}s");
                    }
                }
                if (active && number==0 && !lead.HasValue &&
                    (drill == Drill.SetHigh || drill == Drill.SetQuick || drill == Drill.JumpSet) && !pin)
                    throw new InvalidOperationException($"Set missed descending attack window: {drill} {t.Report.passApex}");
                return t.Report;
            }

            foreach (bool easy in new[] { true, false })
            foreach (var drill in new[] { Drill.SetHigh,Drill.SetQuick,Drill.JumpSet,Drill.LowSet,Drill.Dump,Drill.OneSet })
            {
                var r = Play(drill,easy);
                if (drill!=Drill.LowSet && (r.earlyRelease || r.supportPulses!=CushionTime ||
                    r.maxSupportGap>.009f || Mathf.Abs(r.releaseTime-r.contactTime-(CushionTime-1)*Dt)>.0001f))
                    throw new InvalidOperationException($"Set support {drill}/{r.mode}: pulses={r.supportPulses} gap={r.maxSupportGap:F4}");
                if (!r.passed || !r.landed || r.outgoing.sqrMagnitude < .1f ||
                    t.NetTarget != (drill == Drill.Dump ? 7 : 4) ||
                    (drill == Drill.SetHigh && (r.passApex < 5f || r.action != "高球")) ||
                    (drill == Drill.SetQuick && (r.passApex < 3.4f || r.passApex >= 4.6f || r.action != "快球")) ||
                    (drill == Drill.OneSet && (r.bodyPart != "右手" || r.contactPoint.z < -.18f || r.contactPoint.z > 0)) ||
                    (drill == Drill.JumpSet && (r.action != "跳传高球" || r.contactPoint.y < 2.42f)) ||
                    (drill == Drill.LowSet && (r.action != "下手调整" || r.contactPoint.y > 1.35f)) ||
                    (drill == Drill.Dump && (Mathf.Abs(r.landingCenter.x) > .6f || r.bodyPart != "双手" ||
                        r.landingCenter.z < 3.6f || r.landingCenter.z > 4.9f || r.landingTime-r.contactTime < 1)))
                    throw new InvalidOperationException($"Setter {drill}/{r.mode}: {r.action} {r.bodyPart} " +
                        $"feet={t.Player.Feet} point={r.contactPoint} gap={r.closestArmGap} " +
                        $"apex={r.passApex} landing={r.landingCenter}");
                var unplayed=Play(drill,easy,active:false);
                if (unplayed.passed || (unplayed.contacted && unplayed.passiveTouches==0))
                    throw new InvalidOperationException($"Automatic set without input: {drill}/{r.mode}");
            }

            foreach (bool easy in new[] {true,false})
            {
                // #25: a recoverable 30 cm shuffle must not push both elbows
                // to the same side of the chest halfway through preparation.
                t.Begin(Drill.SetHigh,easy,0);
                for (int n=Mathf.RoundToInt(t.Report.predictedTime/Dt);n>=60;n--)
                {
                    t.Tick(new MotionInput { Move = n<=174 && n>149 ? Vector2.left : Vector2.zero });
                    if (n>102) continue;
                    foreach (string side in new[] {"Left ", "Right "})
                    {
                        var elbow = t.Body.Root.Find(side+"forearm").localPosition;
                        var shoulder = t.Body.Root.Find(side+"shoulder").localPosition;
                        float span = (elbow.x-shoulder.x)*(side=="Left " ? -1 : 1);
                        if (span<.10f || span>.20f || t.settingForm!=SettingForm.Overhead)
                            throw new InvalidOperationException($"Set shuffle arm {side} at {n}: {span}");
                    }
                }
                foreach (int lead in new[] {1, easy ? 30 : 20})
                {
                    var standing = Play(Drill.Dump,easy,move:false,lead:lead);
                    if (!standing.passed || t.Ball.NetHits>0 || standing.landingCenter.z<3.6f)
                        throw new InvalidOperationException($"Standing dump {standing.action} {standing.contactPoint} landed {standing.landingCenter}");
                }
                foreach (int number in new[] {3,4})
                foreach (bool quick in new[] {false,true})
                {
                    var ground = Play(Drill.SetHigh,easy,number:number,quick:quick);
                    var jump = Play(Drill.JumpSet,easy,number:number,quick:quick);
                    float height = number==3 ? (quick ? 3.40f : 4.57f) : quick ? 3.80f : 5.43f;
                    if (Mathf.Abs(ground.passApex-height)>.025f || Mathf.Abs(jump.passApex-height)>.025f)
                        throw new InvalidOperationException($"Set apex on {number} quick={quick} {ground.passApex} vs {jump.passApex}");
                    if (number==4 && !quick && (jump.outgoing.y>=ground.outgoing.y ||
                        Mathf.Abs(jump.outgoing.x)>=Mathf.Abs(ground.outgoing.x) ||
                        jump.landingCenter.x<ground.landingCenter.x+.16f))
                        throw new InvalidOperationException($"Outside jump set overran: {ground.outgoing} vs {jump.outgoing}, "+
                            $"landing x={ground.landingCenter.x:F2}/{jump.landingCenter.x:F2}");
                }
            }
            foreach (int number in new[] { 1,6 })
            {
                var back = Play(Drill.SetHigh,false,number:number);
                if (!back.passed || back.landingCenter.z > -2.5f || back.landingCenter.z < -3f)
                    throw new InvalidOperationException($"Set behind the line: #{number}, {back.landingCenter}");
            }
            if (Play(Drill.LowSet,true,move:false).contacted)
                throw new InvalidOperationException("Standing reach rescued a distant low pass");
            // The high ball is unreachable without a jump. It clips the
            // tape, leaves the mesh, then brushes the stationary foot.
            // Preserve that passive rebound without granting a set.
            var missed=Play(Drill.OneSet,true,move:false);
            if(missed.passed || missed.jumps!=0 || !missed.contacted || missed.passiveTouches!=1 ||
                t.Ball.NetHits!=1 || missed.contactSurface!="右脚" ||
                missed.contactTime<missed.predictedTime+.18f ||
                missed.contactPoint.y<VolleyBall.Radius || missed.contactPoint.y>.19f ||
                missed.incoming.y>=0 || missed.incoming.z>=0 || missed.outgoing.z<=0)
                throw new InvalidOperationException($"Stationary set: {missed.action} {missed.contactSurface} " +
                    $"time={missed.contactTime:F3} height={missed.contactPoint.y:F3} net={t.Ball.NetHits}");
            // #46: a runner braking before the drifting ball arrives. No
            // pre-feed start, no injected transform, no changing an early
            // low platform to a high set just because it passes the brow.
            t.Begin(Drill.LowSet,true,0);
            for (int i=0;i<204 && !t.Report.contacted;i++)
            {
                t.Tick(new MotionInput { Move=i<92 ? Vector2.up : Vector2.zero,
                    Sprint=i<92, Pass=i==91 });
                if (i>=91 && t.settingForm!=SettingForm.Platform)
                    throw new InvalidOperationException($"Low chase raised hands at tick {i}");
            }
            if (!t.Report.passed || t.Report.action!="下手调整" || t.Report.bodyPart!="前臂")
                throw new InvalidOperationException($"Low chase {t.Report.action}: feet={t.Player.Feet:F3} " +
                    $"gap={t.Report.closestArmGap:F3}, click={t.Report.clickTime:F3}, start={t.swingStart:F3}");
            VerifySetPlatform(t);
            // If the setter anticipates the same shank and moves before the
            // feed, the high intercept is still a real two-handed option.
            t.Begin(Drill.LowSet,false,1.8f);
            for (int i=0;i<450 && !t.Report.contacted;i++)
            {
                var delta = t.browPoint-t.Player.Feet-.265f*t.Player.Forward;
                var run = new Vector2(Vector3.Dot(delta,t.Player.Right)/4.5f,
                    Vector3.Dot(delta,t.Player.Forward)/3.2f)*6f;
                t.Tick(new MotionInput { Move=run, Pass=t.SetterLocked && t.Report.presses==0 });
            }
            if (!t.Report.passed || t.Report.bodyPart!="双手")
                throw new InvalidOperationException($"Early setter lost overhead option {t.browPoint} at {t.Player.Feet} gap={t.Report.closestArmGap}");
            foreach (int lead in new[] {34,38,44,55})
            foreach (bool easy in new[] {true,false})
            {
                var timing = Play(Drill.SetHigh,easy,lead:lead);
                bool expected = lead<=38 || easy && lead==44;
                if (timing.passed!=expected || (expected && !timing.contacted) ||
                    (!expected && timing.contacted && timing.passiveTouches==0))
                    throw new InvalidOperationException($"Setter timing Easy={easy} lead={lead} expected={expected} " +
                        $"click={timing.clickTime:F3} start={timing.scheduledActionTime:F3} hit={timing.contacted} " +
                        $"at={timing.contactTime:F3} action={timing.action} part={timing.bodyPart} gap={timing.closestArmGap:F4}");
            }
            if (Play(Drill.SetQuick,false,lead:-5).action == "快球")
                throw new InvalidOperationException("Late click under the forehead still set a quick ball");
            Debug.Log("SET passed: 6 drills in Easy and Pro, front pin, rear landing, overpass and miss cases");
        }

        private static void VerifySetPlatform(TrainingTrial t)
        {
            Transform root = t.Body.Root;
            float Opening(string side)
            {
                var shoulder = root.Find(side+"upper arm").position;
                var elbow = root.Find(side+"forearm").position;
                return Vector3.Angle(shoulder-elbow,root.Find(side+"hand").position-elbow);
            }
            float left = Opening("Left "), right = Opening("Right ");
            float separation = Vector3.Distance(root.Find("Left hand").position,root.Find("Right hand").position);
            if (Mathf.Min(left,right)<150 || Mathf.Abs(left-right)>15 || separation<.05f || separation>.09f)
                throw new InvalidOperationException($"Low platform folded: elbows={left:F1}/{right:F1} wrists={separation:F3}");
        }
    }
}
