using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectVolley
{
    // Reproducible checks through the same Tick, motor, skeleton and ball as live play.
    // Number zero is reserved for scripted inputs. It is never a user's submission.
    public static partial class PreviewSmokeTest
    {
        private static string MotionCuts(string requests,bool suite,bool gait)
        {
            var cuts = new List<string>();
            if (requests.Length>0) cuts.Add(requests);
            if (gait)
                for (int i=1;i<=9;i++) cuts.Add($"RUN-{i:D2}:0:0:151:2");
            if (suite)
                foreach (var item in SkillCatalog.All)
                    if (item.Playable) cuts.Add(item.Id+":0:0:181:3");
            return string.Join(",",cuts);
        }

        private static int ReadAuditBias(string[] flags)
        {
            int i=Array.IndexOf(flags,"-auditBias");
            if (i<0) return 0;
            if (i+1>=flags.Length || !int.TryParse(flags[i+1],out int n) || n < -2 || n > 2)
                throw new ArgumentException("-auditBias requires -2, -1, 0, 1 or 2");
            return n;
        }

        // Only offline examples enter here. Vary the timing of real input
        // edges, never the motor, launch speed, travel time or contact tests.
        // Positive bias is late. ±1 moves the click by four 120 Hz ticks;
        // ±2 moves it by eight and moves the jump release by five.
        private static void VaryExample(TrainingTrial t,string drill,int i,bool run,int bias,
            ref MotionInput m)
        {
            int offset=bias*4;
            int lift=bias/2*5;
            if (run)
            {
                // Vary the stride phase at a brake, turn, sprint or jump.
                var other=RunExample(drill,i-offset);
                switch (drill)
                {
                    case "RUN-02": m.Sprint=m.Move!=Vector2.zero && other.Sprint; break;
                    case "RUN-03": if (i>=90 && i<122) m.Move=other.Move; break;
                    case "RUN-06": m.Mouse=other.Mouse; break;
                    case "RUN-07": if (i>=100) m.Mouse=other.Mouse; break;
                    case "RUN-08":
                    case "RUN-09": m.JumpUp=other.JumpUp; break;
                    case "RUN-10":
                    case "RUN-11":
                    case "RUN-12":
                    case "RUN-13":
                    case "RUN-14":
                    case "RUN-15":
                    case "RUN-16":
                    case "RUN-17":
                        // Keep the entry speed and jump command fixed. Move
                        // only the subsequent brake, cut or look input.
                        if (i>=68)
                        {
                            m.Move=other.Move;
                            m.Sprint=other.Sprint;
                            m.Mouse=other.Mouse;
                        }
                        break;
                    default:
                        if (i>=180) { m.Move=other.Move; m.Sprint=other.Sprint; }
                        break;
                }
                return;
            }
            var d=t.Drill;
            if (t.IsServe)
            {
                // Keep the original toss; only the player's second click and
                // optional takeoff move relative to its predicted descent.
                if (!t.WaitingServe)
                {
                    m.Pass=t.Report.presses==0 && t.Remaining+offset*TrainingTrial.Dt<=TrainingTrial.ServeLead;
                    if (t.ServeJump) m.JumpDown=t.AuditServeJump(lift);
                }
                return;
            }
            if (t.IsDive)
            {
                // Keep the whole chord together, including space on a dive.
                m=SkillExample(t,i-offset);
                return;
            }
            int n=Mathf.RoundToInt(t.Remaining/TrainingTrial.Dt);
            if (t.IsAttack)
            {
                var swing=TrainingTrial.AttackExample(n+offset,d==Drill.Tip,t.Easy);
                m.Pass=swing.Pass;
                m.RightClick=swing.RightClick;
                m.JumpUp=TrainingTrial.AttackExample(n+lift,d==Drill.Tip,t.Easy).JumpUp;
                return;
            }
            if (t.IsNet)
            {
                bool jump=!t.IsSet || d==Drill.JumpSet || d==Drill.Dump || d==Drill.OneSet;
                bool fast=d==Drill.SetQuick || d==Drill.LowSet;
                int lead=t.Easy ? 30 : 20;
                m.Pass=!fast && n+offset==lead;
                m.RightClick=fast && n+offset==lead;
                m.Held=!t.IsSet && n+offset<=lead && n>=-20;
                m.JumpUp=jump && n+lift==TrainingTrial.NetRelease;
                return;
            }
            // Passive body collisions stay untouched as a control group.
            if (d!=Drill.Chest && d!=Drill.Head) m.Pass=n+offset==21;
        }

        private static void StartExample(TrainingTrial t,Drill task,string name,bool easy,bool run)
        {
            if (run)
            {
                t.Player.Reset();
                t.Player.Feet.z = name=="RUN-04" ? -3 : -11.6f;
                t.Begin(Drill.Front,easy,60,false);
                return;
            }
            bool save = task>=Drill.Lunge && task<=Drill.OutOfReach;
            bool net = task>=Drill.Spike && task<=Drill.OneSet;
            bool serve = task>=Drill.UnderServe && task<=Drill.JumpPower;
            t.Begin(task,easy,save ? 0 : net || serve ? .2f : .6f);
        }

        // -auditGait -auditFirst -auditLookDown checks the collar, sleeves
        // and shoes at maximum downward pitch, then returns to level. Keep
        // yaw and the actual run, turn, brake or jump inputs unchanged.
        private static void LookDownExample(int i,ref MotionInput input)
        {
            if (i>=4 && i<26) input.Mouse.y=-35;
            if (i>=179 && i<209) input.Mouse.y=24;
        }

        private static MotionInput RunExample(string name,int i)
        {
            var m = new MotionInput();
            bool moving = i>=22 && i<207;
            switch (name)
            {
                case "RUN-01": if (moving) m.Move=Vector2.up; break;
                case "RUN-02":
                    if (moving) { m.Move=Vector2.up; m.Sprint=i>=82; }
                    break;
                case "RUN-03": if (moving) m.Move=i<106?Vector2.left:Vector2.right; break;
                case "RUN-04": if (moving) m.Move=Vector2.down; break;
                case "RUN-05":
                    if (moving) { m.Move=Vector2.one; m.Sprint=true; }
                    break;
                case "RUN-06":
                    if (moving) m.Move=Vector2.up;
                    if (i>=76 && i<168) m.Mouse.x=9.35f;
                    break;
                case "RUN-07":
                    if (i>=45 && i<127) m.Mouse.x=-11;
                    break;
                case "RUN-08":
                    m.JumpDown=i==61;
                    m.JumpUp=i==70;
                    break;
                case "RUN-09":
                    if (i>=22 && i<120) { m.Move=Vector2.up; m.Sprint=true; }
                    m.JumpDown=i==91;
                    m.JumpUp=i==108;
                    break;
                // Explicit -auditMotion RUN-10:0:0:211:2 through RUN-17 only.
                // These edge cases never extend the default nine film cuts.
                case "RUN-10": // Full sprint, then immediately hold reverse.
                    if (i>=22 && i<260)
                    {
                        m.Move=i<139 ? Vector2.up : Vector2.down;
                        m.Sprint=true;
                    }
                    break;
                case "RUN-11": // Repeated side shuffles with short neutral gaps.
                    if (i>=22 && i<92 || i>=190 && i<259) m.Move=Vector2.left;
                    if (i>=101 && i<176 || i>=271 && i<311) m.Move=Vector2.right;
                    break;
                case "RUN-12": // Oblique chase into an opposite-side retreat.
                    if (i>=22 && i<250)
                    {
                        m.Move=i<131 ? new Vector2(-1,1) : new Vector2(1,-1);
                        m.Sprint=true;
                    }
                    break;
                case "RUN-13": // A quick 180 degree mouse turn, W held throughout.
                    if (i>=22 && i<244) { m.Move=Vector2.up; m.Sprint=true; }
                    if (i>=122 && i<138) m.Mouse.x=180f/(16*.105f);
                    break;
                case "RUN-14": // Reverse the input well after toe-off.
                case "RUN-15": // Turn the view in flight, move on landing.
                    if (i>=22 && i<253)
                    {
                        m.Move=i>=138 && name=="RUN-14" ? Vector2.down : Vector2.up;
                        m.Sprint=true;
                    }
                    m.JumpDown=i==91;
                    m.JumpUp=i==108;
                    if (name=="RUN-15" && i>=138 && i<158) m.Mouse.x=-180f/(20*.105f);
                    break;
                case "RUN-16": // Full stop, a short restart, then a lateral push.
                    if (i>=22 && i<130 || i>=215 && i<242) { m.Move=Vector2.up; m.Sprint=true; }
                    if (i>=254 && i<299) m.Move=Vector2.right;
                    break;
                case "RUN-17": // Hard right-angle cut followed by a second cut.
                    if (i>=22 && i<254)
                    {
                        m.Move=i<115 ? Vector2.up : i<181 ? Vector2.right : Vector2.down;
                        m.Sprint=true;
                    }
                    break;
                default: throw new ArgumentException("Unknown movement "+name);
            }
            return m;
        }

        // Exercise the real adjustment window with a short mouse stroke.
        // Never inject these controls into feedback or ordinary training.
        private static void ShapeExample(TrainingTrial t,ref MotionInput input,bool reverse)
        {
            if (t.Easy || !t.LockView || !t.Tracking) return;
            int n=Mathf.RoundToInt(t.Remaining/TrainingTrial.Dt);
            if (n>12 || n<6) return;
            float sign=reverse ? -1 : 1;
            var d=t.Drill;
            var mouse=Vector2.zero;
            if (d==Drill.Push) mouse.y=.84f;
            else if (d==Drill.Brake) mouse.y=-.82f;
            else if (d==Drill.Steer) mouse.x=.66f;
            else if (d==Drill.MoveBlock) mouse.x=.47f;
            else if (d==Drill.Block) mouse.x=-.31f;
            else if (t.IsAttack && d!=Drill.Line) mouse.x=d==Drill.Small ? .13f : d==Drill.Cross ? .18f : -.21f;
            else if (t.IsSet && d!=Drill.Dump) mouse.x=.35f;
            else if (t.IsServe) mouse.x=-.22f;
            input.Mouse+=mouse*(sign*185f/7);
        }

        private static MotionInput SkillExample(TrainingTrial t,int i)
        {
            var d=t.Drill;
            if (t.IsServe) return TrainingTrial.ServeExample(t);
            if (t.IsDive)
            {
                Vector2 aim=d==Drill.RollLeft ? Vector2.left : d==Drill.RollRight ? Vector2.right : Vector2.up;
                int steps=d==Drill.Lunge ? 0 : aim.x!=0 ? 16 : 22;
                bool moving=i>=65-steps && i<=65;
                return new MotionInput {
                    Move=moving ? aim:Vector2.zero, Pass=i==65, Sprint=moving,
                    JumpDown=d==Drill.Dive && i==65, JumpUp=d==Drill.Dive && i==81
                };
            }
            int n=Mathf.RoundToInt(t.Remaining/TrainingTrial.Dt);
            if (t.IsAttack) return TrainingTrial.AttackExample(n,d==Drill.Tip,t.Easy);
            if (t.IsNet)
            {
                bool jump=!t.IsSet || d==Drill.JumpSet || d==Drill.Dump || d==Drill.OneSet;
                bool fast=d==Drill.SetQuick || d==Drill.LowSet;
                bool click=n==(t.Easy?30:20);
                return new MotionInput {
                    Move=d==Drill.LowSet && n<=120 && !t.Report.contacted ? Vector2.up :
                        d==Drill.MoveBlock && i<59 ? Vector2.right : Vector2.zero,
                    Sprint=d==Drill.LowSet,
                    Pass=click && !fast, RightClick=click && fast,
                    Held=!t.IsSet && n<=(t.Easy?30:20) && n>=-20,
                    JumpDown=jump && n==84, JumpUp=jump && n==TrainingTrial.NetRelease
                };
            }
            int side=d==Drill.Left || d==Drill.StepLeft ? -1 :
                d==Drill.Right || d==Drill.StepRight ? 1 : 0;
            return new MotionInput {
                Move=d==Drill.Short && i<98 ? Vector2.up : i<(d==Drill.Left||d==Drill.Right?59:41) ?
                    Vector2.right*side : Vector2.zero,
                Pass=d!=Drill.Chest && d!=Drill.Head && n==21
            };
        }
    }

    internal sealed partial class TrainingTrial
    {
        internal bool AuditServeJump(int shift)
        {
            // An off-tempo push takes several steps before Report.jumps
            // increments. Send a single key-down edge on the crossing.
            float interval=ServeCommandLead-Remaining-shift*Dt;
            return Report.jumps==0 && !Player.Pushing && interval>=0 && interval<Dt;
        }
    }
}
