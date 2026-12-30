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
        private float browTime, setterLockTime, setLoadTime, platformHeading, platformReady;
        private Vector3 browPoint;
        private bool lowCommitted, platformAttempt;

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
        private float FingerDrive(float age, out float compression, bool highPass=false)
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
            // Carry release velocity into the follow-through. Match the
            // speed of the push at the separation instant, then let it
            // decay as the arms reach full extension.
            const float thrust = .60f;
            if (highPass)
            {
                // On a high reception the elbows start closer to extension
                // than on a full set. Start easing off during the last pad
                // contact. Continue from the same height and tangent over
                // a finite braking arc, including the first free frames.
                float duration=CushionTime*Dt;
                float at=1-1f/CushionTime;
                if (age>=at*duration && bottom<at-.04f)
                {
                    float u0=Mathf.InverseLerp(bottom,1,at);
                    float height=thrust*u0*u0;
                    float rate=2*thrust*u0/((1-bottom)*duration);
                    float width=2*(1-height)/rate;
                    float left=1-Mathf.Clamp01((age-at*duration)/width);
                    float factor=1-(1-u0*u0)*left*left*left;
                    compression=depth*duration/.049f*(1-factor);
                    return 1-(1-height)*left*left;
                }
            }
            float residual = 1-thrust;
            float speed = 2*thrust/(CushionTime*Dt*Mathf.Max(.2f,1-bottom));
            float coast = Mathf.Max(0,age-CushionTime*Dt);
            return thrust*send+residual*(1-Mathf.Pow(1+coast*speed/(1.5f*residual),-1.5f));
        }

        // Keep the last-third input switch. The eyes can look up without
        // chasing the incoming ball from side to side as it crosses the brow.
        internal float SetViewBlend => Mathf.SmoothStep(0, 1,
            (Clock-setterLockTime)/(settingForm==SettingForm.Platform ? .36f : .282f));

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
            if (settingForm==SettingForm.Single)
                offset+=(leftSettingHand ? -17 : 17)*Ease(Remaining,.405f,.152f);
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
            lowCommitted = platformAttempt = false;
            setLoadTime = platformHeading = platformReady = 0;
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
                // Keep the running line and forearm-height intercept. A
                // slightly taller arc gives the setter time to see the shank.
                seconds = 1.235f;
                start = new Vector3(1.65f,0,-2.2f);
                Report.feedOrigin = new Vector3(-.18f,1.42f,-6.1f);
                netFeedPoint = start + new Vector3(-4.55f,1.085f,0);
                settingForm = SettingForm.Platform;
            }
            // Find where a running setter could still take a low pass overhead.
            // The intended demonstration never forces the technique.
            browPoint = netFeedPoint;
            browTime = seconds;
            setterLockTime = seconds*(2f/3f);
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
            bool aboveBrow = InSetWindow(f,s);
            bool tooLow = Ball.Velocity.y < 0 && Ball.Position.y - Player.Feet.y < 1.86f;
            bool overhead = aboveBrow ||
                (Remaining > .20f && Mathf.Abs(f-.25f) < .7f && Mathf.Abs(s) < .66f);
            if (browTime < Report.predictedTime)
            {
                // A runner can pass close to the forehead line on the way
                // to a low pass without ever getting under the high ball.
                // Extrapolate momentum to brow height, then allow only the
                // correction that acceleration can supply in that interval.
                float dt = Mathf.Clamp(browTime-Clock,0,.48f);
                var drift = Vector3.ProjectOnPlane(Player.Velocity,Vector3.up)*dt;
                var error = offset-drift-.225f*Player.Forward;
                float correction = Mathf.Min(.24f,.5f*profile.acceleration*dt*dt);
                bool linedUp = Mathf.Abs(Vector3.Dot(error,Player.Forward)) <= .225f+correction &&
                    Mathf.Abs(Vector3.Dot(error,Player.Right)) <= .245f+correction;
                float decision = browTime*(2f/3f);
                if (!lowCommitted && Clock >= decision && !linedUp)
                {
                    lowCommitted = true;
                    // Tracking must cover the preparation for the earlier
                    // of the two possible contact planes on a chase.
                    setterLockTime = Mathf.Min(setterLockTime,decision);
                    Report.adjustmentStart = (float)CalibrationMath.AdjustmentStart(setterLockTime,Report.predictedTime);
                }
                overhead = linedUp && !lowCommitted;
            }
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
            else if (!tooLow && browPoint.y >= 1.86f && overhead)
            {
                settingForm = SettingForm.Overhead;
                float span=Easy ? .22f : .17f;
                float near=Easy ? .125f : .17f;
                float far=Easy ? .445f : .4f;
                setForward = Mathf.Clamp(f,near,far);
                setLateral = Mathf.Clamp(s,-span,span)*Mathf.SmoothStep(1,0,Remaining/.42f);
                if (Remaining < .14f && aboveBrow)
                {
                    // A moving setter leans and turns. Measured from the
                    // feet, the target can sit a palm-width off the middle
                    // of the hands. Frame the pass from the shoulder line.
                    float centre = Mathf.SmoothStep(0,1,(.14f-Remaining)/.13f);
                    float late = Mathf.SmoothStep(0,1,-Remaining/.016f);
                    var meet = Vector3.Lerp(browPoint,Ball.Position+Ball.Velocity*Dt,late);
                    var arm = Body.SetWindow(meet);
                    setForward = Mathf.Lerp(setForward,Mathf.Clamp(arm.z+.056f,near,far),centre);
                    setLateral = Mathf.Lerp(setLateral,Mathf.Clamp(arm.x,-span,span),centre);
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
                    Vector3 low = Ball.Position + VolleyBall.FeedTravel(Ball.Velocity,dt,Ball.Air)-Player.Feet;
                    f = Vector3.Dot(low,Player.Forward);
                    s = Vector3.Dot(low,Player.Right);
                }
                setForward = Mathf.Clamp(f,.44f,.72f);
                setLateral = Mathf.Clamp(s,-.32f,.32f);
            }
        }

        // For a runner heading straight into a shanked pass, start the last
        // braking step only once a coasting approach can reach the low ball.
        // Stopping from full sprint may take much longer than the drop. Let
        // the motor carry all remaining velocity through and past contact.
        private void BrakeForLowPass(ref MotionInput input)
        {
            if (!Easy || !Player.Grounded || browTime>=Report.predictedTime ||
                !lowCommitted || Remaining<=0 || Remaining>.35f ||
                input.Move.y<.5f || Mathf.Abs(input.Move.x)>.23f) return;
            var relative = netFeedPoint-Player.Feet;
            if (Mathf.Abs(Vector3.Dot(relative,Player.Right))>.38f) return;
            float speed = Vector3.Dot(Player.Velocity,Player.Forward);
            if (speed < 1) return;
            float time = Mathf.Min(Remaining,speed/brakeRate);
            float coast = time*(speed-.5f*brakeRate*time);
            // At a sprint the torso comes upright through the pass. Let
            // the feet carry the platform a palm-width farther before
            // braking so the ball lands on the forearms, not the thumbs.
            float platform = .735f-.085f*Mathf.SmoothStep(0,1,(speed-3.5f)/2.2f);
            if (Vector3.Dot(relative,Player.Forward)-platform <= coast)
                input.Move.y = 0;
        }

        // Meet a low adjustment from the legs. With high hips the platform
        // slopes steeply towards the floor and a glancing blow cannot lift
        // the ball back up to a teammate.
        private float PlatformDrop()
        {
            if (platformReady<=0 || Player.Charging || Player.Pushing) return 0;
            // Read a low pass before the last running step. Enter that
            // step already lowering the hips, rather than diving through
            // the floor as the outside foot accepts the player's weight.
            float down=Ease(Remaining,.558f,.086f)*Ease(Remaining,-.237f,.064f);
            float effort=Ease(Player.Speed,1.3f,5.4f);
            return Mathf.Lerp(.228f,.165f,effort)*down*Ease(platformReady,0,1);
        }

        private void LoadPlatform() => Body.LowerPlatform(PlatformDrop());

        private const float SetLead = .16f;
        private float SetBuffer => Easy ? .40f : .33f;
        private float SetSwingStart()
        {
            platformAttempt = settingForm==SettingForm.Platform;
            float meet = settingForm == SettingForm.Overhead ? browTime : Report.predictedTime;
            // A grounded setter meets a jump-height feed later in the drop.
            if (Player.Grounded && !Player.Charging && settingForm == SettingForm.Overhead &&
                netFeedPoint.y > 2.4f) meet += .045f;
            // An early command on the run starts the plant, followed by the
            // same short lift as a standing adjustment. A late press starts
            // the lift at once. Never wait at the top for a descending ball.
            float braking = Mathf.Min(.18f,Player.Speed/brakeRate);
            setLoadTime = settingForm == SettingForm.Platform && Easy ?
                Mathf.Clamp(meet-Clock-SetLead,0,braking) : 0;
            // A timely press can be queued during the gather. Once that
            // window is missed, play the stroke out and let it expire.
            float ideal = meet-SetLead-setLoadTime;
            if (meet-Clock-setLoadTime<=SetBuffer)
                return Mathf.Max(ideal,Clock-(Easy ? .060f : .044f));
            return ActionTiming.Start(Clock,meet,SetLead+setLoadTime,Easy);
        }

        private void SettingPose()
        {
            var r = Report;
            if (!r.contacted) ReadSet();
            float age = Clock-swingStart-setLoadTime;
            float since = r.contacted ? Clock-r.contactTime : -1;
            // Keep gathering while an early press is buffered.
            float prepare = Mathf.SmoothStep(0,1,Clock/r.predictedTime);
            // Aim for contact on the rising part of the stroke. An untouched
            // ball gets the same movement through the window and a recovery,
            // never an extended pose waiting for the collision solver.
            float rise = Mathf.SmoothStep(0,1,age/.22f)*Mathf.SmoothStep(1,0,(age-.22f)/.12f);
            handWeight = Mathf.SmoothStep(0,1,age/.09f)*Mathf.SmoothStep(1,0,(age-.18f)/.04f);
            bool platform = settingForm == SettingForm.Platform;
            bool single = settingForm == SettingForm.Single;
            bool quick = r.passed && !platform && !single && NetTarget!=7 && isRightAction;
            float hold = r.contacted ? Ease(since,quick ? .405f : .451f,quick ? .088f : .123f)
                : Mathf.SmoothStep(1,0,(-Remaining-.14f)/.19f);
            if (hold <= 0) return;
            float dt = Mathf.Max(0,Clock-lastSetPoseTime);
            lastSetPoseTime = Clock;
            platformReady = Mathf.MoveTowards(platformReady,platform ? 1 : 0,dt*7);
            float compress = 0;
            float release = !platform && r.passed ? FingerDrive(since,out compress) : 0;
            if (platform) compress = ContactPulse();
            // Wrist and finger joints take the first load while the elbows
            // are still rising. Peak extension precedes release, followed by
            // a short flexion and a return to the open-hand position.
            float wrist = compress-.60f*release;
            if (!platform && !single && r.passed)
            {
                float u = since/(CushionTime*Dt);
                float give = Mathf.SmoothStep(0,1,u/.40f)*Mathf.SmoothStep(1,0,(u-.40f)/.49f);
                float snap = Mathf.SmoothStep(0,1,(u-.44f)/.69f)*Mathf.SmoothStep(1,0,(u-1.13f)/1.45f);
                wrist = .69f*give-.49f*snap;
            }
            // Keep a compact two-hand window through the loading step. The
            // near-tape arm only reaches sideways after the actual takeoff.
            float airborne = Player.Grounded ? 0 : Mathf.SmoothStep(0,1,(Clock-r.jumpTime)/.135f);
            float reach = single ? airborne : 1;
            if (r.passed) reach = 1;
            float y;
            if (platform)
            {
                // Load below the dropping ball, then carry the forearms up
                // immediately. Only an overhead set takes the wrist cushion.
                float load = Mathf.SmoothStep(0,1,(.43f-Remaining)/.25f);
                float liftTime = Mathf.Clamp01(since/.13f);
                y = r.passed
                    ? Mathf.Lerp(setImpactHeight,-.34f,liftTime*(1+liftTime*(1-liftTime)))
                    : -.385f-.14f*load+.086f*rise;
            }
            else
            {
                // A lone hand reaches full extension sooner. Let the elbow
                // start yielding as the fingertips meet the descending ball,
                // before the loaded wrist drives the send.
                float give = single ? .05f*rise*Mathf.SmoothStep(0,1,(age-.105f)/.073f) : 0;
                y = r.passed
                    ? Mathf.Lerp(setImpactHeight-.049f*compress,single ? .712f : .687f,release)
                    : .436f+(.178f*rise+(single ? .025f : 0)-give)*reach;
                if (r.passed && !single && NetTarget==7)
                {
                    // A setter who meets a short dump on the way up has
                    // already lent the hands upward speed. Let the elbows
                    // yield as the torso rises through a soft release.
                    float carrying=Mathf.InverseLerp(.20f,.92f,r.moveAtTouch.y);
                    y-=.092f*carrying*Ease(since,.021f,.073f)*Ease(since,.25f,.105f);
                }
            }
            float forward = setForward-.056f-(platform ? 0 : .024f*compress);
            float lateral = setLateral;
            Vector3 finish = Vector3.zero;
            if (!platform && release > 0)
            {
                Vector3 outDir = Vector3.ProjectOnPlane(r.outgoing,Vector3.up).normalized;
                float ahead = Vector3.Dot(outDir,Player.Forward);
                float across = Vector3.Dot(outDir,Player.Right);
                forward += .105f*release*ahead;
                lateral += .145f*release*across;
                if (!single)
                {
                    // All three sends share the receiving window, including
                    // the loaded fingertips. Carry the last push along the
                    // ball's exit line, then let the wrists follow the elbows.
                    bool over = NetTarget==7;
                    float send = Ease(since,(CushionTime-1)*Dt,quick ? .103f : .126f);
                    float travel = (over ? .063f : quick ? .116f : .012f)*send;
                    forward += travel*ahead;
                    lateral += travel*across;
                    y += (over ? -.074f : quick ? -.073f : .015f)*send;
                    float turn = (over ? 27 : quick ? 40 : 17)*send*Ease(since,.235f,.145f);
                    finish = new Vector3(ahead,0,-across)*turn;
                }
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
            // Present the thumb-index web to the forehead. Uncup progressively
            // on the rising stroke so the pads form the contact window by
            // the time the ball reaches the hands, even on a late command.
            float cradle = Ease(browTime-Clock,.045f,.235f);
            // Bring the open thumbs around the chin, then draw them back
            // over the brow before the set. Keep the final receiving window
            // and the independent wrist release unchanged.
            float arc = .083f*Mathf.SmoothStep(0,1,(prepare-.22f)/.27f)*
                Mathf.SmoothStep(1,0,(prepare-.65f)/.29f);
            if (!single && (platform || platformReady>0))
            {
                // Square the shoulders to the low pass before joining the
                // grip. Preserve the player's heading and running momentum.
                float square = hold*platformReady*Mathf.SmoothStep(0,1,(.46f-Remaining)/.28f);
                if (!r.contacted)
                {
                    var delta = netFeedPoint-Player.Feet;
                    float turn = Mathf.Atan2(Vector3.Dot(delta,Player.Right),
                        Mathf.Max(.37f,Vector3.Dot(delta,Player.Forward)))*Mathf.Rad2Deg;
                    platformHeading = Mathf.MoveTowards(platformHeading,Mathf.Clamp(turn,-42,42),215*dt);
                }
                // Run through the save, but lift the chest out of the path
                // of the rising ball. The feet keep the player's actual
                // momentum and the arms still have to reach the pass.
                float forwardSpeed = Vector3.Dot(r.contacted ? r.moveAtTouch : Player.Velocity,Player.Forward);
                float unload = Mathf.SmoothStep(0,1,(forwardSpeed-3.8f)/1.6f) *
                    Mathf.SmoothStep(0,1,(.027f-Remaining)/.088f) *
                    Mathf.SmoothStep(1,0,(-Remaining-.106f)/.211f);
                Body.SquareSetShoulders(platformHeading,square,unload);
                float change=Mathf.SmoothStep(0,1,platformReady);
                Body.RaiseArms(gather,gather,front+arc*(1-change),side,lift,HandShape.Set,compress,
                    setter:true,lowMix:change);
                if (change<1) Body.OpenSetHands(gather*(1-change),wrist,0,0,cradle);
                // At sprint speed most of the impulse comes from the run.
                // Start lifting earlier and spread the swing over a longer
                // arc in time so the forearms do not overtake the ball.
                float send = 69*Mathf.SmoothStep(0,1,(age-.023f)/.201f);
                // With the pelvis following the actual support stride a
                // sprint goes lower. Present both forearms a little earlier
                // so the ball can clear the head during the braking step.
                float chase = 66*Mathf.SmoothStep(0,1,(age+.029f)/.252f);
                float momentum = Mathf.SmoothStep(0,1,(Player.Speed-2)/3);
                float load = Mathf.SmoothStep(0,1,(.42f-Remaining)/.269f);
                // A late command can already be partway into the scheduled
                // swing. Take up that difference over the first few samples.
                float drive = platformAttempt ? Ease(Clock-r.clickTime,0,.052f) : 0;
                float swing = Mathf.Lerp(39,15,load)+drive*Mathf.Lerp(send,chase,momentum);
                // Carry the platform ahead of the alternating knees while
                // sprinting. Ease out as the upward stroke takes over.
                float guard = 44+15*(1-load)+2*Ease(Remaining,.179f,.056f);
                float gap = guard-swing;
                float raise = gap>5 ? gap : gap< -5 ? 0 : (gap+5)*(gap+5)/20;
                raise *= square*Ease(Player.Speed,3.2f,5.4f);
                // Guide each elbow around the ribs on the last arm pump
                // and again when the grip breaks into a running stride.
                float free = Mathf.Max(Ease(Remaining,.057f,.166f),momentum*Ease(since,.08f,.18f));
                float open = 14*Ease(square,.035f,.32f)*Ease(square,.985f,.68f)*free;
                // Finish the stroke as the legs rise, even if the last
                // stride carried the setter through contact.
                if (r.passed) swing += 2.8f*Ease(since,.021f,.156f);
                Body.SetPlatformSwing(platformHeading,swing,square,compress,raise,open);
                Body.LimitSetPlatform();
            }
            else if (single)
            {
                Body.RaiseArms(gather,gather,.21f+arc,0,Mathf.Lerp(.025f,.436f,prepare),HandShape.Set,setter:true);
                float weight = gather*reach;
                Body.RaiseArms(leftSettingHand ? weight : 0,leftSettingHand ? 0 : weight,
                    front,side,lift,HandShape.Set,wrist);
                float flick = r.passed ? Ease(since,(CushionTime-1)*Dt,.133f)*Ease(since,.28f,.155f) : 0;
                Body.OpenSingleSet(leftSettingHand,weight,wrist,flick);
                float balance = Player.Grounded ? 0 : Ease(Clock-r.jumpTime,0,.239f);
                Body.BalanceSingleSet(leftSettingHand,gather*balance);
            }
            else
            {
                Body.RaiseArms(gather,gather,front+arc,side,lift,HandShape.Set,wrist,setter:true);
                float clear = NetTarget==7 ? Mathf.SmoothStep(0,1,since/.032f)*
                    Mathf.SmoothStep(1,0,(since-.047f)/.047f) : 0;
                Body.OpenSetHands(gather,wrist,NetTarget==7 ? release : 0,clear,cradle,finish);
            }
        }

        // The preparation and stance preview share a working range. A few
        // centimetres of drift can occur between the read and actual touch.
        // Only the swept finger and palm surfaces can initiate the set.
        private bool InSetWindow(float forward,float side,bool touch=false)
        {
            float extra=Easy ? .045f : 0;
            return forward>=(touch ? -.045f : -.025f)-extra &&
                forward<=(touch ? .48f : .45f)+extra &&
                Mathf.Abs(side)<=(touch ? .27f : .245f)+extra;
        }

        private void SettingContact(Vector3 start, ArmPose now)
        {
            if (!FirstSurface(start,now,out var surface,out var p)) return;
            bool single = settingForm == SettingForm.Single;
            bool low = settingForm == SettingForm.Platform;
            // The overhead window takes only the active hand surfaces.
            // A spent command never turns a brush into an adjustment.
            if (surface.body || handWeight<.5f || Ball.IncomingAt(surface.at).y>=0 ||
                start.z>0 || p.z>0 || Ball.NetHits!=0 ||
                (single && (Player.Grounded || surface.left!=leftSettingHand)) ||
                (!low && surface.probe>=HandSurface.Wrist) ||
                (low && p.y-Player.Feet.y>1.35f))
            {
                Deflect(p,surface,now);
                return;
            }
            if (!low && !single)
            {
                var relative = p-Player.Feet;
                float f = Vector3.Dot(relative,Player.Forward);
                float side = Vector3.Dot(relative,Player.Right);
                if (relative.y < 1.86f || !InSetWindow(f,side,true))
                {
                    Deflect(p,surface,now);
                    return;
                }
            }

            var r = Report;
            setImpactHeight = setReach.y;
            Record(p,surface,single ? leftSettingHand ? "左手" : "右手" : low ? "前臂" : "双手");
            bool over = NetTarget == 7 && !low;
            if (over) followThroughUntil = Clock + .40f;
            bool quick = isRightAction && !low && !over;
            r.action = over ? "二次进攻" : low ? "下手调整" :
                (single ? "单手挑" : Player.Grounded ? "" : "跳传") + (quick ? "快球" : NetTarget==3 ? "半高球" : "高球");
            r.aimD90 = low ? .82f : single ? .57f : .26f;
            if (low && NetTarget == 7) NetTarget = 4;
            var velocity = SetFlight(p,NetTarget,quick,low,r.mouseAdjustment.x,r.randomSeed,r.aimD90);
            // A symmetric two-hand delivery damps spin. A moving platform
            // or one-hand reach can leave a much larger rolling component.
            Vector3 Wrist(bool left)
            {
                var a=(left ? last.left : last.right).centres;
                var b=(left ? now.left : now.right).centres;
                return Vector3.Cross((a[10]-a[1]).normalized,(b[10]-b[1]).normalized)/Dt;
            }
            var wrist=low ? Vector3.zero : single ? Wrist(surface.left) : .5f*(Wrist(true)+Wrist(false));
            var spin=VolleyBall.PatchTurn(r.spinAtTouch,r.incoming-r.surfaceVelocity,r.surfaceNormal,
                wrist,velocity-r.incoming,!low,low,low ? .28f : single ? .22f : .13f,
                low ? 0 : single ? .29f : .17f);
            if (low) LimitStroke(r,ref velocity,ref spin);
            else
            {
                // Split the impulse between the initial catch and the
                // subsequent wrist drive while support remains active.
                r.requestedSpin=spin;
                spin=Vector3.Lerp(r.spinAtTouch,spin,.45f);
            }
            r.passed = true;
            r.result = r.action;
            r.outgoing = velocity;
            DidPass = true;
            // Use the same short compliant hand contact as an overhead
            // reception. The ball settles with the wrists before it leaves.
            if (!low) cushionTicks = CushionTime;
            Ball.Strike(p,low ? velocity : r.incoming*.22f,spin);
            Ball.ContinueStrike(r.contactTailSeconds);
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
            // A higher release shortens the ascent. Aiming for exactly the
            // same point at an unchanged apex would therefore *increase*
            // cross-court speed. Take the pin slightly inside the antenna
            // in proportion to actual lift, before applying trim and scatter.
            float pin = 3.95f;
            if (settingForm==SettingForm.Overhead && !Player.Grounded)
            {
                float lift = Mathf.Min(Player.Feet.y,Mathf.Max(0,p.y-2.05f));
                pin -= .29f*Mathf.Clamp01(lift/.40f);
            }
            float x = target == 4 ? -pin : target == 3 ? 0 : pin;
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
            // Before the first full cushion tick the ball follows the
            // incoming deflection for the fraction after the first touch.
            VolleyBall.Weights(Report.contactTailSeconds,true,out float b0,out float c0);
            point += Report.incoming*(.22f*b0)-Vector3.up*(9.81f*c0);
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
            if (Easy && netFeedPoint.y > 2.4f && Player.Grounded && Report.jumps == 0)
                return route+" · 松空格小跳 · 左键高球，右键快球";
            if (netFeedPoint.y > 2.4f && Player.Grounded && Report.jumps == 0)
            {
                if (Remaining <= .33f) return "二传小跳 · 松开空格起跳";
                if (Remaining <= .75f) return "按住空格准备小跳";
                return Drill == Drill.OneSet ? route+" · 球贴网，准备起跳单手抢传" : route+" · 准备跳传";
            }
            if (!SetterLocked) return route+" · 数字键或滚轮选目标";
            if (!Easy && Remaining > .30f) return route+" · 等球接近";
            if (settingForm == SettingForm.Platform) return "来球偏远 · 左右键均垫高球";
            if (NetTarget == 3) return "3号位 · 左键半高，右键快球";
            return route+" · 左键高球，右键平快";
        }
    }

    public sealed partial class AthleteView
    {
        // Keep both thumbs beneath the ball, opening the index fingers
        // around the sides of the setting window, not through its centre.
        internal void OpenSetHands(float weight,float wrist,float dump,float clear,
            float cradle,Vector3 finish=default)
        {
            for (int i=0;i<2;i++)
            {
                // As the ball rolls onto the net-side fingertips in a dump,
                // allow the far wrist to give as well as the finger joints.
                float roll = i==1 ? 18*dump : 0;
                float side = i==0 ? -1 : 1;
                PresentHand(i,(-13-roll+2*cradle)*weight,-side*(32-24*cradle)*weight);
                // Rotate about the palm centre rather than swinging the
                // fingertips inwards. Roll alone makes the hands look edge-on.
                var open = finish-Vector3.forward*(side*9*cradle);
                if (open.sqrMagnitude>0)
                {
                    // The two palms are opposed. Flex about a common axis
                    // in the player's frame to follow the same outgoing line.
                    var hand = limbs[i].hand;
                    var turn = Quaternion.AngleAxis(weight*open.magnitude,open);
                    var old = root.InverseTransformDirection(palmOffset[i]);
                    hand.localRotation = turn*hand.localRotation;
                    hand.localPosition += old-turn*old;
                    palmOffset[i] = root.TransformDirection(turn*old);
                }
                // Let the net-side hand open as the ball rolls over it.
                // The far hand continues to provide the lateral push.
                if (i==1) limbs[i].hand.localPosition += Vector3.right*(.016f*clear);
                // Allow the wrist to give beneath the ball without closing
                // the fingertips into it. They still open fully on release.
                float curl = wrist>0 ? .60f*wrist : wrist;
                limbs[i].grip.Pose(HandShape.Set,weight,curl-.36f+.42f*cradle);
            }
        }

        internal void OpenSingleSet(bool left,float weight,float wrist,float flick)
        {
            int i = left ? 0 : 1;
            // With no opposite hand to share the ball the palm must face
            // farther upward, so the pads cradle it rather than spear it.
            PresentHand(i,(-43+24*flick)*weight,0);
            limbs[i].grip.Pose(HandShape.Set,weight,wrist-.23f);
        }

        // Retain the two-handed disguise on the ground. As the striking
        // arm reaches out over the tape, let the other elbow drop outside
        // the ribs and the open hand drift forward for balance.
        internal void BalanceSingleSet(bool left,float weight)
        {
            if (weight<=0) return;
            int i=left ? 1 : 0;
            int side=2*i-1;
            var arm=limbs[i];
            var shoulder=arm.upper.localPosition;
            var upper=arm.fore.localPosition-shoulder;
            var fore=arm.hand.localPosition-arm.fore.localPosition;
            var elbow=shoulder+Vector3.Slerp(upper,new Vector3(side*.195f,-.20f,.146f),weight);
            var wrist=elbow+Vector3.Slerp(fore,new Vector3(side*.06f,.06f,.30f),weight);
            PlaceArm(arm,shoulder,elbow,wrist);
            var hand=Quaternion.Slerp(arm.hand.localRotation,Quaternion.Euler(-8,side*5,side*28),weight);
            arm.hand.SetLocalPositionAndRotation(wrist,hand);
            palmOffset[i]=root.TransformDirection(hand*Vector3.forward*palmOffset[i].magnitude);
            arm.grip.Pose(HandShape.Ready,weight);
        }

        internal void LowerPlatform(float drop)
        {
            if (drop<=0) return;
            Vector3 delta=new Vector3(0,-drop,-.28f*drop);
            TranslatePose(delta,false);
            for (int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var turn=leg.shoe.localRotation;
                var foot=leg.shoe.localPosition-delta;
                // The heel follows a lowering hip while swinging through,
                // with both shoe paths unchanged on the court. Otherwise
                // a full running heel lift folds the calf into the thigh.
                float gap=foot.y-SoleHeight(i,turn);
                float bend=Vector3.Distance(foot+turn*Vector3.up*.097f,leg.thigh.localPosition);
                foot.y-=Mathf.Min(.086f,drop)*Ramp(gap,.033f,.201f)*Ramp(bend,.437f,.224f);
                LandShoe(i,foot,turn);
            }
        }

        internal void SquareSetShoulders(float yaw,float weight,float unload)
        {
            float pitch = Mathf.DeltaAngle(0,trunk.localRotation.eulerAngles.x);
            // Let the upper back follow the braking stride and make room
            // for the rising ball while the feet still carry us forward.
            pitch = Mathf.Lerp(pitch,Mathf.Min(pitch,-11),unload);
            trunk.localRotation = Quaternion.Slerp(trunk.localRotation,Quaternion.Euler(pitch,yaw,0),weight);
            SetCollar();
        }

        // Rotate a joined platform from a common shoulder line. Aiming two
        // unrelated arms at a lateral point previously folded the near elbow
        // by sixty degrees. The stroke passes through contact at speed.
        internal void SetPlatformSwing(float yaw,float swing,float weight,float compression,float raise,float open)
        {
            if (weight<=0) return;
            var centre = .5f*(limbs[0].upper.localPosition+limbs[1].upper.localPosition);
            var frame = Quaternion.Euler(0,yaw,0);
            // A dropped platform must still clear the ribcage. Let the
            // shoulder blades protract as the hands meet below the chest.
            float low=weight*Ramp(swing,41,16);
            var protract=frame*Vector3.forward*(.062f*low);
            centre+=protract;
            var axis = frame*Quaternion.Euler(90-swing-7*low,0,0)*Vector3.forward;
            var lift = Quaternion.AngleAxis(-raise,frame*Vector3.right);
            for (int i=0;i<2;i++)
            {
                int side = i*2-1;
                var arm = limbs[i];
                var shoulder = arm.upper.localPosition+protract+frame*Vector3.right*(side*.021f*low);
                arm.shoulder.localPosition=shoulder;
                var grip = GripOffset(side,0)-Vector3.forward*(side*.006f);
                var target = centre+axis*.611f+frame*grip;
                var wrist = Vector3.Lerp(arm.hand.localPosition,target,weight);
                var pole=frame*new Vector3(side*low,-1,-.12f*low);
                var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,pole,weight);
                // Rotate both links together to preserve elbow bend and
                // shoulder protraction. Once joined, both hands rise as one.
                var carry = Quaternion.AngleAxis(side*open,frame*Vector3.forward)*lift;
                elbow=shoulder+carry*(elbow-shoulder);
                wrist=shoulder+carry*(wrist-shoulder);
                PlaceArm(arm,shoulder,elbow,wrist);
                var rotation = frame*Quaternion.Euler(71-swing,0,0)*GripRotation(side,0,compression);
                arm.hand.SetLocalPositionAndRotation(wrist,carry*Quaternion.Slerp(arm.hand.localRotation,rotation,weight));
                palmOffset[i] = root.TransformDirection(arm.hand.localRotation*Vector3.forward*palmOffset[i].magnitude);
            }
        }

        // Preserve the joined grip, but never let a far lateral target
        // grow the trailing forearm. Shift both wrists by the same amount.
        internal void LimitSetPlatform()
        {
            Vector3 shift = Vector3.zero;
            for (int i=0;i<4;i++)
            {
                var arm = limbs[i%2];
                var span = arm.hand.localPosition+shift-arm.upper.localPosition;
                shift += Vector3.ClampMagnitude(span,.639f)-span;
            }
            if (shift.sqrMagnitude<1e-10f) return;
            foreach (var arm in limbs)
            {
                var shoulder = arm.upper.localPosition;
                var wrist = arm.hand.localPosition+shift;
                var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,Vector3.down,1);
                PlaceArm(arm,shoulder,elbow,wrist);
                arm.hand.localPosition = wrist;
            }
        }

        internal Vector3 SetWindow(Vector3 point)
        {
            var shoulderLine = trunk.localPosition+trunk.localRotation*new Vector3(0,.483f,0);
            return root.InverseTransformPoint(point)-shoulderLine;
        }
    }
}
