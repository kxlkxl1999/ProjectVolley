using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private enum SettingForm { Overhead, Platform, Single }
        private SettingForm settingForm;
        private float setForward, setLateral;
        private float lastSetPoseTime, setImpactHeight;
        private Vector3 setReach;
        private bool leftSettingHand;
        private float browTime;
        private Vector3 browPoint;

        // Only a standing overhead set has spare leg drive. Keep a running
        // rescue or an actual jump entirely under control of the motor.
        private float SettingCrouch
        {
            get
            {
                // The pass may move in and out of overhead reach while the
                // setter is still running. Do not switch off a loaded knee
                // for one frame when ReadSet changes the hand selection.
                if (!Player.Grounded || Player.Charging || Report.jumpLanded ||
                    browTime != Report.predictedTime || browPoint.y > 2.4f)
                    return Player.Crouch;
                float gather = Mathf.SmoothStep(0,1,(.53f-Remaining)/.34f);
                // The setter loads while reading the pass. A late click
                // must not start the loading phase on the release tick.
                float drive = Report.presses == 0 ? 1 :
                    Mathf.SmoothStep(1,0,(Clock-swingStart-.04f)/.175f);
                float recover = Mathf.SmoothStep(1,0,(-Remaining-.04f)/.23f);
                return Mathf.Max(Player.Crouch,.14f*gather*drive*recover);
            }
        }

        // The compliant contact lasts six ticks. Use the same incoming
        // velocity and quadratic transition as ReleaseOverhead. Follow the
        // integrated vertical motion up to release, then finish the reach.
        private float FingerDrive(float age, out float compression)
        {
            float u = Mathf.Clamp01(age/(CushionTime*Dt));
            float down = Mathf.Max(.1f,-.22f*Report.incoming.y);
            float up = Mathf.Max(.1f,Report.outgoing.y);
            float bottom = Mathf.Sqrt(down/(up+down));
            float load = Mathf.Min(u,bottom);
            float depth = load*(down-(up+down)*load*load/3);
            float push = Mathf.InverseLerp(bottom,1,u);
            float send = push*push;
            compression = depth*(CushionTime*Dt)/.049f*(1-send);
            return .72f*send+.28f*Mathf.SmoothStep(0,1,(age-CushionTime*Dt)/.072f);
        }

        // Keep the last-third input switch. The eyes can look up without
        // chasing the incoming ball from side to side as it crosses the brow.
        internal float SetViewBlend => Mathf.SmoothStep(0, 1,
            (Clock-Report.predictedTime*(2f/3f))/.36f);

        internal float SetViewYaw(float ballYaw)
        {
            // Along the net for front-row routes. For a back set keep
            // looking down the same axis rather than turning through 180°.
            float axis = -90f;
            if (NetTarget == 1 || NetTarget == 6)
            {
                var line = new Vector3(NetTarget == 1 ? 3.30f : 0,0,-2.75f)-Report.trialStart;
                axis = Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
            }
            float offset = Mathf.DeltaAngle(Player.Yaw,axis);
            if (Mathf.Abs(offset) > 90f) offset = Mathf.DeltaAngle(Player.Yaw,axis+180f);
            offset = Mathf.Clamp(offset,-65,65);
            if (NetTarget != 7 || !Report.passed) return offset;
            float follow = Mathf.SmoothStep(0,1,(Clock-Report.contactTime)/.38f);
            return offset + follow*Mathf.Clamp(ballYaw-offset,-42,42);
        }

        private void BeginSetting(Drill drill, out Vector3 start, out float yaw, out float seconds)
        {
            // Facing the left antenna puts the net on the setter's right. The
            // nominal descending contact is above and just in front of the brow.
            yaw = -90;
            seconds = 1.97f;
            settingForm = SettingForm.Overhead;
            leftSettingHand = false;
            lastSetPoseTime = Clock;
            setReach = new Vector3(0,.055f,.26f);
            start = new Vector3(1.15f,0,-.94f);
            Report.feedOrigin = new Vector3(-1.16f,1.15f,-5.65f);
            bool jump = drill == Drill.JumpSet || drill == Drill.Dump;
            if (drill == Drill.Dump) start.z = -.68f;
            netFeedPoint = start + new Vector3(-.265f,jump ? 2.49f : 2.09f,0);
            if (drill == Drill.OneSet)
            {
                // Without a jump this ball carries to the tape or over it.
                start.z = -.665f;
                netFeedPoint = new Vector3(.91f,2.47f,-.132f);
            }
            else if (drill == Drill.LowSet)
            {
                // A flat first pass runs away along the net. A late setter has
                // to keep running to get the forearms under it.
                seconds = 1.12f;
                start = new Vector3(1.65f,0,-2.2f);
                Report.feedOrigin = new Vector3(-.18f,1.24f,-6.1f);
                netFeedPoint = start + new Vector3(-4.55f,1.085f,0);
            }
            // Find where a running setter could still take a low pass overhead.
            // The intended demonstration never forces the technique.
            browPoint = netFeedPoint;
            browTime = seconds;
            if (netFeedPoint.y >= 1.65f) return;
            var feed = VolleyBall.Aim(Report.feedOrigin,netFeedPoint,seconds,true);
            float lo = seconds*.4f, hi = seconds;
            for (int i=0;i<14;i++)
            {
                browTime = (lo+hi)*.5f;
                VolleyBall.Weights(browTime,true,out float b,out float c);
                browPoint = Report.feedOrigin + b*feed - Vector3.up*(9.81f*c);
                if (browPoint.y > 2.09f) lo = browTime;
                else hi = browTime;
            }
        }

        // Base the choice of technique on the player's real approach, the
        // projected descending point and the remaining height, not on the key
        // or the drill. A late player can still try to bump the dropping ball.
        private void ReadSet()
        {
            Vector3 offset = browPoint-Player.Feet;
            float f = Vector3.Dot(offset,Player.Forward);
            float s = Vector3.Dot(offset,Player.Right);
            bool nearTape = netFeedPoint.z > -.22f && netFeedPoint.y > 2.43f;
            bool aboveBrow = f >= -.025f && f <= .45f && Mathf.Abs(s) <= .245f;
            bool tooLow = Ball.Velocity.y < 0 && Ball.Position.y - Player.Feet.y < 1.86f;
            if (nearTape && (!aboveBrow || Mathf.Abs(s) > .16f))
            {
                settingForm = SettingForm.Single;
                leftSettingHand = s < 0;
                setForward = Mathf.Clamp(f,.08f,.43f);
                setLateral = Mathf.Clamp(s-(leftSettingHand ? -.201f : .201f),-.44f,.44f);
            }
            // Keep the elbows open while a small shuffle can still repair
            // the line. Only commit to a platform once the pass is out of
            // overhead reach, or when it is clearly travelling away.
            else if (!tooLow && browPoint.y >= 1.86f && (aboveBrow ||
                (Remaining > .20f && Mathf.Abs(f-.25f) < .7f && Mathf.Abs(s) < .66f)))
            {
                settingForm = SettingForm.Overhead;
                setForward = Mathf.Clamp(f,.17f,.4f);
                setLateral = Mathf.Clamp(s,-.17f,.17f)*Mathf.SmoothStep(1,0,Remaining/.42f);
                if (Remaining < .14f && aboveBrow)
                {
                    // A moving setter leans and turns. Measured from the
                    // feet, the target can sit a palm-width off the middle
                    // of the hands. Frame the pass from the shoulder line.
                    float centre = Mathf.SmoothStep(0,1,(.14f-Remaining)/.13f);
                    float late = Mathf.SmoothStep(0,1,-Remaining/.016f);
                    var meet = Vector3.Lerp(browPoint,Ball.Position+Ball.Velocity*Dt,late);
                    var arm = Body.SetWindow(meet);
                    setForward = Mathf.Lerp(setForward,Mathf.Clamp(arm.z+.056f,.17f,.4f),centre);
                    setLateral = Mathf.Lerp(setLateral,Mathf.Clamp(arm.x,-.17f,.17f),centre);
                }
            }
            else
            {
                settingForm = SettingForm.Platform;
                f = Vector3.Dot(netFeedPoint-Player.Feet,Player.Forward);
                s = Vector3.Dot(netFeedPoint-Player.Feet,Player.Right);
                // A high ball keeps drifting during the drop from forehead to
                // forearms. Do not stretch the hands to its original intercept.
                if (Ball.Velocity.y < -2 && Remaining < .37f)
                {
                    float v = -Ball.Velocity.y;
                    float drop = Mathf.Max(0,Ball.Position.y-Player.Feet.y-1.08f);
                    float dt = Mathf.Min(.48f,(Mathf.Sqrt(v*v+19.62f*drop)-v)/9.81f);
                    Vector3 low = Ball.Position + Ball.Velocity*(dt*(1-.11f*dt))-Player.Feet;
                    f = Vector3.Dot(low,Player.Forward);
                    s = Vector3.Dot(low,Player.Right);
                }
                setForward = Mathf.Clamp(f,.44f,.72f);
                setLateral = Mathf.Clamp(s,-.32f,.32f);
            }
        }

        private const float SetLead = .16f;
        private float SetSwingStart()
        {
            float meet = settingForm == SettingForm.Overhead ? browTime : Report.predictedTime;
            // A grounded setter meets a jump-height feed later in the drop.
            if (Player.Grounded && !Player.Charging && settingForm == SettingForm.Overhead &&
                netFeedPoint.y > 2.4f) meet += .045f;
            return ActionTiming.Start(Clock,meet,SetLead,Easy);
        }

        private void SettingPose()
        {
            var r = Report;
            if (!r.contacted) ReadSet();
            float age = Clock-swingStart;
            float since = r.contacted ? Clock-r.contactTime : -1;
            // Keep gathering while an early press is buffered.
            float prepare = Mathf.SmoothStep(0,1,Clock/r.predictedTime);
            // Aim for contact on the rising part of the stroke. An untouched
            // ball gets the same movement through the window and a recovery,
            // never an extended pose waiting for the collision solver.
            float rise = Mathf.SmoothStep(0,1,age/.22f)*Mathf.SmoothStep(1,0,(age-.22f)/.12f);
            handWeight = Mathf.SmoothStep(0,1,age/.09f)*Mathf.SmoothStep(1,0,(age-.18f)/.04f);
            float hold = r.contacted ? Mathf.SmoothStep(1,0,(since-.123f)/.328f)
                : Mathf.SmoothStep(1,0,(-Remaining-.14f)/.19f);
            if (hold <= 0) return;
            float dt = Mathf.Max(0,Clock-lastSetPoseTime);
            lastSetPoseTime = Clock;
            bool platform = settingForm == SettingForm.Platform;
            bool single = settingForm == SettingForm.Single;
            float compress = 0;
            float release = !platform && r.contacted ? FingerDrive(since,out compress) : 0;
            if (platform) compress = ContactPulse();
            float wrist = compress-.60f*release;
            // Keep a compact two-hand window through the loading step. The
            // near-tape arm only reaches sideways after the actual takeoff.
            float airborne = Player.Grounded ? 0 : Mathf.SmoothStep(0,1,(Clock-r.jumpTime)/.135f);
            float reach = single ? airborne : 1;
            if (r.contacted) reach = 1;
            float y;
            if (platform)
            {
                // Load below the dropping ball, then carry the forearms up
                // immediately. Only an overhead set takes the wrist cushion.
                float load = Mathf.SmoothStep(0,1,(.43f-Remaining)/.25f);
                float liftTime = Mathf.Clamp01(since/.13f);
                y = r.contacted
                    ? Mathf.Lerp(setImpactHeight,-.34f,liftTime*(1+liftTime*(1-liftTime)))
                    : -.385f-.14f*load+.086f*rise;
            }
            else
            {
                y = r.contacted
                    ? Mathf.Lerp(setImpactHeight-.049f*compress,single ? .712f : .687f,release)
                    : .436f+(.178f*rise+(single ? .025f : 0))*reach;
            }
            float forward = setForward-.056f-(platform ? 0 : .024f*compress);
            float lateral = setLateral;
            if (!platform && release > 0)
            {
                // The two-handed set-over stays in the same triangle as a
                // normal set, then both hands send the ball to the right.
                Vector3 outDir = Vector3.ProjectOnPlane(r.outgoing,Vector3.up).normalized;
                forward += .105f*release*Vector3.Dot(outDir,Player.Forward);
                lateral += .145f*release*Vector3.Dot(outDir,Player.Right);
            }
            // Crossing the reach threshold should not teleport the hands
            // from the forehead to the waist in one physics tick. This also
            // bounds the reachable contact when a late set turns into a dig.
            setReach = Vector3.MoveTowards(setReach,new Vector3(lateral,y,forward),7f*dt);
            // Raise from the neutral low stance over the whole incoming arc.
            // No frozen collar pose or sudden step to a fully extended arm.
            float gather = hold*Mathf.SmoothStep(0,1,Clock/(r.predictedTime*.68f));
            float lift = Mathf.Lerp(.025f,setReach.y,prepare);
            float front = Mathf.Lerp(.26f,setReach.z,prepare);
            float side = setReach.x*prepare;
            if (platform)
            {
                Body.RaiseArms(gather,gather,front,side,lift,HandShape.Platform,compress);
            }
            else if (single)
            {
                Body.RaiseArms(gather,gather,.21f,0,Mathf.Lerp(.025f,.436f,prepare),HandShape.Set,setter:true);
                float weight = gather*reach;
                Body.RaiseArms(leftSettingHand ? weight : 0,leftSettingHand ? 0 : weight,
                    front,side,lift,HandShape.Set,wrist);
            }
            else
            {
                Body.RaiseArms(gather,gather,front,side,lift,HandShape.Set,wrist,setter:true);
            }
        }

        private void SettingContact(Vector3 start, ArmPose now)
        {
            if (handWeight < .5f || Ball.Velocity.y >= 0 || start.z > 0 || Ball.NetHits != 0) return;
            bool single = settingForm == SettingForm.Single;
            bool low = settingForm == SettingForm.Platform;
            if (single && Player.Grounded) return;
            float left = !single || leftSettingHand ? PalmTime(start,last.l1,now.l1) : float.PositiveInfinity;
            float right = !single || !leftSettingHand ? PalmTime(start,last.r1,now.r1) : float.PositiveInfinity;
            float time = Mathf.Min(left,right);
            if (float.IsInfinity(time)) return;
            Vector3 p = Vector3.Lerp(start,Ball.Position,time);
            if (p.z > 0) return;
            if (low && p.y-Player.Feet.y > 1.35f) return;
            if (!low && !single)
            {
                var relative = p-Player.Feet;
                float f = Vector3.Dot(relative,Player.Forward);
                float side = Vector3.Dot(relative,Player.Right);
                if (relative.y < 1.86f || f < -.045f || f > .48f || Mathf.Abs(side) > .27f) return;
            }

            var r = Report;
            setImpactHeight = setReach.y;
            Record(p,Ball.Velocity,single ? leftSettingHand ? "左手" : "右手" : low ? "前臂" : "双手");
            bool over = NetTarget == 7 && !low;
            if (over) followThroughUntil = Clock + .40f;
            bool quick = isRightAction && !low && !over;
            r.action = over ? "二次进攻" : low ? "下手调整" :
                (single ? "单手挑" : Player.Grounded ? "" : "跳传") + (quick ? "快球" : NetTarget==3 ? "半高球" : "高球");
            r.aimD90 = low ? .82f : single ? .57f : .26f;
            if (low && NetTarget == 7) NetTarget = 4;
            var velocity = SetFlight(p,NetTarget,quick,low,r.mouseAdjustment.x,r.randomSeed,r.aimD90);
            r.passed = true;
            r.result = r.action;
            r.outgoing = velocity;
            DidPass = true;
            // Use the same short compliant hand contact as an overhead
            // reception. The ball settles with the wrists before it leaves.
            if (!low) cushionTicks = CushionTime;
            Ball.Strike(p,low ? velocity : r.incoming*.22f,Vector3.zero);
        }

        private Vector3 SetFlight(Vector3 p,int target,bool quick,bool low,float trim,int seed,float d90)
        {
            var rng = new System.Random(seed);
            double radius = CalibrationMath.SigmaFromD90(d90)*Math.Sqrt(-2*Math.Log(1-rng.NextDouble()));
            double angle = 2*Math.PI*rng.NextDouble();
            var adjustment = new Vector3(trim*.68f+(float)(radius*Math.Cos(angle)),0,(float)(radius*Math.Sin(angle)));
            if (target == 7)
                return SetOver(p,new Vector3(0,VolleyBall.Radius,4.25f)+adjustment);
            if (target == 1 || target == 6)
            {
                // This distance describes where an untouched back-row set
                // falls, not the earlier point at which a hitter meets it.
                var floor = new Vector3(target == 1 ? 3.30f : 0,VolleyBall.Radius,-2.75f);
                return low ? VolleyBall.Aim(p,floor+adjustment,1.94f,true) :
                    AimSetArc(p,floor+adjustment,quick ? 3.80f : 5.43f);
            }
            float x = target == 4 ? -3.95f : target == 3 ? 0 : 3.95f;
            var window = new Vector3(x,2.95f,-.80f)+adjustment;
            if (low) return VolleyBall.Aim(p,window,1.70f,true);
            // Reduce the excess height above the attack window for a middle.
            float apex = target == 3 ? (quick ? 3.4f : 4.57f) : quick ? 3.80f : 5.43f;
            return AimSetArc(p,window,apex);
        }

        // During the first five cushion ticks ReleaseOverhead blends the
        // incoming and outgoing velocities. The sixth starts free flight.
        // Encode those five displacements as basePoint + outgoing * carry.
        private Vector3 SetRelease(Vector3 point,out float carry)
        {
            VolleyBall.Weights(Dt,true,out float b,out float c);
            carry = 0;
            for (int i=1;i<CushionTime;i++)
            {
                float u = i/(float)CushionTime;
                carry += b*u*u;
                point += Report.incoming*(.22f*b*(1-u*u))-Vector3.up*(9.81f*c);
            }
            return point;
        }

        private static Vector3 ReleaseVelocity(Vector3 delta,float carry,float seconds)
        {
            VolleyBall.Weights(seconds,true,out float b,out float c);
            return (delta+Vector3.up*(9.81f*c))/(carry+b);
        }

        // Pick the descending solution with the specified apex. Raising the
        // setter changes ascent time, but not the hitter's descending window.
        private Vector3 AimSetArc(Vector3 point,Vector3 window,float apex)
        {
            Vector3 start = SetRelease(point,out float carry);
            float lo = .62f, hi = 2.45f;
            for (int i=0;i<16;i++)
            {
                float t = .5f*(lo+hi);
                float vy = ReleaseVelocity(window-start,carry,t).y;
                double k = VolleyBall.Drag;
                double top = start.y + vy*carry + (vy - 9.81/k*Math.Log(1+k*vy/9.81))/k;
                if (top < apex) lo = t;
                else hi = t;
            }
            return ReleaseVelocity(window-start,carry,.5f*(lo+hi));
        }

        // For a standing dump, lengthen the arc until the approaching
        // edge of the ball clears the tape. Preserve the intended landing.
        private Vector3 SetOver(Vector3 point,Vector3 goal)
        {
            Vector3 start = SetRelease(point,out float carry);
            for (float t=1.16f;t<2.36f;t+=.025f)
            {
                Vector3 velocity = ReleaseVelocity(goal-start,carry,t);
                Vector3 release = start+velocity*carry;
                float b = Mathf.Max(0,-release.z-.055f)/Mathf.Max(.01f,velocity.z);
                double k = VolleyBall.Drag;
                double c = (-Math.Log(1-k*b)/k-b)/k;
                if (release.y + velocity.y*b - 9.81*c > 2.43f+VolleyBall.Radius+.035f)
                    return velocity;
            }
            return ReleaseVelocity(goal-start,carry,2.36f);
        }

        private string SettingHint()
        {
            string route = NetTarget == 7 ? "二次进攻" : NetTarget+"号位";
            if (Drill == Drill.LowSet && Vector3.Dot(netFeedPoint-Player.Feet,Player.Forward) > .8f)
                return "来球即刻 Shift + W 追球 · 在身前垫高";
            if (NetTarget == 7) return "可站传或跳传 · 点左键吊到对场中央";
            if (netFeedPoint.y > 2.4f && Player.Grounded && Report.jumps == 0)
            {
                if (Remaining <= .33f) return "二传小跳 · 松开空格起跳";
                if (Remaining <= .75f) return "按住空格准备小跳";
                return Drill == Drill.OneSet ? route+" · 球贴网，准备起跳单手抢传" : route+" · 准备跳传";
            }
            if (!SetterLocked) return route+" · 数字键或滚轮选目标";
            if (Remaining > .30f) return route+" · 等球接近";
            if (settingForm == SettingForm.Platform) return "来球偏远 · 左右键均垫高球";
            if (NetTarget == 3) return "3号位 · 左键半高，右键快球";
            return route+" · 左键高球，右键平快";
        }
    }

    public sealed partial class AthleteView
    {
        internal Vector3 SetWindow(Vector3 point)
        {
            var shoulderLine = trunk.localPosition+trunk.localRotation*new Vector3(0,.483f,0);
            return root.InverseTransformPoint(point)-shoulderLine;
        }
    }
}
