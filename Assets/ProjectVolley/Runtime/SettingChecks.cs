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
                bool pin = false;
                for (int n=due;n>=-390 && !t.Ball.Landed;--n)
                {
                    bool press = n == (lead ?? (easy ? 30 : 20)) && active;
                    t.Tick(new MotionInput {
                        Move = move && drill == Drill.LowSet && n <= 120 ? Vector2.up : Vector2.zero,
                        Sprint = drill == Drill.LowSet,
                        JumpDown = move && jump && n == 84,
                        JumpUp = move && jump && n == 39,
                        Pass = press && !fast, RightClick = press && fast,
                        SetTarget = n == 10 ? number : 0
                    });
                    if (t.Report.passed && t.Ball.Velocity.y<0 && t.Ball.Position.y >= 2.94f &&
                        t.Ball.Position.y < 3.01f && Mathf.Abs(t.Ball.Position.x+3.95f)<.35f) pin=true;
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
                        if (tick == 2) cushionBottom = t.last.Hands.y;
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
                if (Play(drill,easy,active:false).contacted)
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
                }
            }
            foreach (int number in new[] { 1,6 })
            {
                var back = Play(Drill.SetHigh,false,number:number);
                if (!back.passed || back.landingCenter.z > -2.5f || back.landingCenter.z < -3f)
                    throw new InvalidOperationException($"Set behind the line: #{number}, {back.landingCenter}");
            }
            if (Play(Drill.LowSet,true,move:false).contacted ||
                Play(Drill.OneSet,true,move:false).contacted)
                throw new InvalidOperationException("Preparing or standing still must not rescue an unreachable pass");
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
            if (!Play(Drill.SetHigh,true,lead:34).passed ||
                Play(Drill.SetHigh,false,lead:34).contacted ||
                Play(Drill.SetHigh,true,lead:55).contacted)
                throw new InvalidOperationException("Setter timing correction exceeded its window");
            if (Play(Drill.SetQuick,false,lead:-5).action == "快球")
                throw new InvalidOperationException("Late click under the forehead still set a quick ball");
            Debug.Log("SET passed: 6 drills in Easy and Pro, front pin, rear landing, overpass and miss cases");
        }
    }
}
