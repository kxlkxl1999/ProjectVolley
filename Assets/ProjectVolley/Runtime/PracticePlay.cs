using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private string passType = "双臂垫球";
        private readonly float brakeRate;
        private bool shortBraking;
        private float passBend, followThroughUntil, handHeight, handSide;
        private float passReach, touchReach;
        // Only the ordinary receiving drills accept a last-instant save.
        // Input is sampled before the sweep for the current physics tick.
        private bool EasyReceive(float time) => Easy && Drill<=Drill.Brake &&
            (!Report.contacted || Report.passed) && Report.presses>0 && Report.clickTime>=0 &&
            time-Report.clickTime<PlayerMotor.ReceiveHold(true)+.04f;
        private const int CushionTime = 6; // Six physics ticks = 50 ms.
        private int cushionTicks;
        public bool WaitingServe { get; private set; }
        private float serveAge;
        internal bool ServeJump => Drill == Drill.JumpFloat || Drill == Drill.JumpPower;
        private bool Underhand => Drill == Drill.UnderServe;

        public string Guidance()
        {
            if (IsServe) return ServeHint();
            if (NetTest)
            {
                if (Clock < 0) return "看球撞网  ·  F 慢放  ·  左键救反弹";
                return Ball.NetHits>0 ? "点左键救反弹  ·  回放按 J 看触网" : "观察来球  ·  等待触网";
            }
            if (IsNet && Drill == Drill.MoveBlock && Clock < 0) return NetHint();
            if (Clock < 0)
            {
                string before = Drill == Drill.Short ? "W 向前上步约 1 米" :
                    (Drill == Drill.StepLeft || Drill == Drill.Left) ? "A 向左补位" :
                    (Drill == Drill.StepRight || Drill == Drill.Right) ? "D 向右补位" :
                    IsSet ? "数字键或滚轮选目标" : "准备";
                return before + "    " + Mathf.CeilToInt(-Clock);
            }
            if (IsNet) return NetHint();
            if (IsDive) return DiveHint();
            if (Drill == Drill.Head || Drill == Drill.Chest) return "先不按键  ·  观察被动反弹";
            if (Easy) return "移动到来球前方  ·  左键接球";
            if (AdjustmentStep && Report.presses==0)
            {
                var delta=AdjustmentMark-Player.Feet;
                delta.y=0;
                if(delta.sqrMagnitude>PlayerMotor.StepRange(Easy)*PlayerMotor.StepRange(Easy) &&
                   PlayerMotor.CanStride(delta,Player.Forward,Remaining,Easy))
                    return "现在点左键   ·   跨步接球";
            }
            return "左键接球  ·  来球末段滑动微调";
        }

        private void BrakeShort(ref MotionInput input)
        {
            // A final plant uses the same deceleration as releasing W. Latch only
            // for the current step, so a new press can chase a loose ball.
            if (input.Move.y <= 0) { shortBraking = false; return; }
            float speed = Mathf.Max(0, Player.Velocity.z);
            float stoppingDistance = speed * speed / (2 * brakeRate);
            if (Player.Grounded && !Ball.Landed && !Report.contacted &&
                Player.Feet.z <= stance.z && stance.z - Player.Feet.z <= stoppingDistance + speed * Dt)
                shortBraking = true;
            if (shortBraking) input.Move.y = 0;
        }

        // Project the incoming trajectory onto the current reach plane. Moving
        // forward or backing up changes which part of the arc we intercept.
        private Vector3 Intercept(float reach)
        {
            var d = Ball.Position - Player.Feet;
            var v = Ball.Velocity;
            float closing = -Vector3.Dot(v, Player.Forward);
            if (closing < 1) return d;
            // Horizontal distance / initial speed is the travel coefficient,
            // not elapsed time. Invert it before applying gravity.
            float travel = (Vector3.Dot(d, Player.Forward) - reach) / closing;
            float t = Ball.Air ? (float)(-Math.Log(Math.Max(.001, 1 - VolleyBall.Drag * travel)) / VolleyBall.Drag)
                               : travel;
            return d + VolleyBall.FeedTravel(v, Mathf.Clamp(t, -.12f, .55f), Ball.Air);
        }

        private float ContactPulse()
        {
            if (!Report.contacted) return 0;
            float age = Clock - Report.contactTime;
            return Mathf.SmoothStep(0,1,age/.032f) * Mathf.SmoothStep(1,0,(age-.032f)/.097f);
        }

        // The motor owns the input window and the maximum attainable reach.
        // Stretch the approach to the predicted meeting plane, not the finished
        // pose. Repeated taps can extend the window but never rewind the arms.
        private float PassReach()
        {
            if (Report.presses == 0 || Player.Receive <= 0) return passReach = 0;
            float advance = NetTest ? 0 : (Player.Feet.z - stance.z) / Mathf.Max(1, -Ball.Velocity.z);
            float meet = Report.predictedTime - Mathf.Clamp(advance,-.25f,.25f);
            if (NetTest && netPlatformTime>0) meet=netPlatformTime;
            if (Clock == Report.clickTime && passReach <= 0)
                Report.Schedule(ActionTiming.Start(Report.clickTime, meet, .12f, Easy));
            float start = Report.scheduledActionTime;
            float phase = Mathf.InverseLerp(start, Mathf.Max(start + Dt, meet + Dt), Clock + Dt);
            // Ease out of the read posture, then rejoin the same timing
            // window for contact. The input limit matters on a late tap.
            float lead=Mathf.Min(Player.Receive,phase);
            float left=1-Mathf.Clamp01(lead/.48f);
            phase=lead*(1-left*left);
            return passReach = Mathf.Min(Player.Receive, Mathf.Max(passReach, phase));
        }

        private void PassPose()
        {
            var p = Player;
            bool sidePass = Drill == Drill.StepLeft || Drill == Drill.StepRight ||
                Drill == Drill.Left || Drill == Drill.Right;
            bool passive = Drill == Drill.Head || Drill == Drill.Chest;
            float age = Report.contacted ? Clock - Report.contactTime : -Remaining;
            float w = Report.contacted ? 0 : PassReach();
            if (!Report.contacted && (Remaining > -.065f || Clock<0))
            {
                passType = "双臂垫球";
                var intercept = Intercept(.48f);
                handSide = Vector3.Dot(intercept, p.Right);
                bool high = intercept.y > 1.52f && Mathf.Abs(handSide) < .39f;
                bool single = Mathf.Abs(handSide) > .44f && Ball.Velocity.magnitude > 12;
                if (high) passType = "双手上手";
                else if (single)
                {
                    passType = handSide < 0 ? "左手" : "右手";
                    intercept=Intercept(.715f);
                    handSide=Vector3.Dot(intercept,p.Right);
                }
                else
                {
                    intercept = Intercept(sidePass ? .665f : .71f);
                    handSide = Vector3.Dot(intercept, p.Right);
                }
                handHeight = intercept.y;
            }
            bool overhead = passType == "双手上手";
            bool platform = passType == "双臂垫球";
            bool completedStroke=Report.passed && !Report.emergencyLift;
            // Move to a partial preparation before the press. This is separate
            // from Player.Active, so hands can settle again without playing it.
            if (!passive && Clock>=0 && !NetTest)
            {
                if (overhead)
                {
                    // Bring the hands up early and brake before the ball
                    // loads the fingers. Leave the last part of the lift
                    // for the push (about 2 cm from the high ready pose).
                    // A late press still has only the motor's actual reach.
                    float lift = Mathf.Lerp(w,1,Mathf.SmoothStep(0,1,w));
                    w = Mathf.Min(p.Receive,.92f*lift);
                }
                float near = Ease(Mathf.Abs(handSide),1.24f,.72f);
                float wide = Mathf.Clamp01(Mathf.Abs(Vector3.Dot(stance-Report.trialStart,p.Right)));
                float prep = Ease(age,-.52f,-.085f) * Ease(age,.235f,.015f)
                    * near * (overhead ? .74f : platform ? .24f+.21f*wide : .39f);
                // A fast, wide feed can start inside the preparation
                // window. Read its direction over the first few ticks.
                prep*=Ease(Clock,0,.068f);
                w = prep + (1-prep)*w;
            }
            float load = Mathf.SmoothStep(0, 1, (age + .47f) / .39f) *
                         Mathf.SmoothStep(1, 0, (age + .04f) / .27f);
            float extend = Mathf.SmoothStep(0, 1, age / .16f);
            float step = Mathf.Clamp(Vector3.Dot(stance - Report.trialStart, p.Right), -1, 1);
            // Load while the hands open, then rise through the catch.
            // The legs start the overhead return before the wrists recoil.
            // The fingers can meet the ball before its predicted arrival.
            // Let the legs finish their drive without skipping that time
            // in one tick when the hands start yielding at contact.
            float legAge=Mathf.Lerp(-Remaining,age,Ease(age,0,.13f));
            float bend=overhead ? .305f*PlayerMotor.LoadShare(legAge+.531f,.39f)*
                PlayerMotor.LoadShare(.155f-legAge,.296f) : load*(.34f+.11f*Mathf.Abs(step));
            passBend = passive || !p.Grounded || p.Charging ? 0 : Mathf.Min(1-p.Crouch,bend);
            if (!Report.contacted) touchReach = w;
            else
            {
                // Finish from the actual contact posture. Neither expiration of
                // the press nor an extra click may truncate the follow-through.
                w = completedStroke ? Mathf.Lerp(touchReach, 1, Ease(age, 0, .065f)) : touchReach;
                w *= 1 - Ease(age, completedStroke ? .12f : 0, completedStroke ? .42f : .23f);
            }
            // A side pass is framed above the paired forearms, roughly
            // 10 cm proximal to the wrist, not at the end of the grip.
            float height = Mathf.Clamp(handHeight - (sidePass && platform ? .228f : .16f), .66f, 1.19f) + .17f * extend;
            if (Drill==Drill.Short && platform)
            {
                // A short tip brings little momentum. Drive the forearms
                // through it instead of producing a high pass from rest.
                float lift=Ease(-Remaining,-.074f,.067f);
                height+=.129f*(lift-.456f)*Ease(-Remaining,.34f,.15f);
            }
            // On a net rebound the ball can be dropping almost vertically.
            // Following its current height pulls the arms DOWN at contact.
            // Read the descending intercept, load below it and lift through it.
            if (NetTest && platform && Ball.NetHits>0 && netPlatformTime>0)
            {
                float when=Clock-netPlatformTime;
                float lift=Ease(when,-.066f,.066f);
                float track=Ease(when,-.16f,-.075f);
                float meet=netPlatformPoint.y-VolleyBall.Radius-ArmRadius-Player.Feet.y;
                float lateralAim=Vector3.Dot(netPlatformPoint-Player.Feet,p.Right);
                height=Mathf.Lerp(height,meet+.22f*(lift-.5f),track);
                handSide=Mathf.Lerp(handSide,lateralAim,track);
            }
            float cushion = 0;
            if (platform && !Easy && Report.mouseAdjustment.y>0)
            {
                // Push a light pass with the legs and forearms together.
                // Keep the phase on the feed clock through the touch so the
                // commanded lift cannot restart or pause at the impact.
                float lift=Report.mouseAdjustment.y*w*Ease(-Remaining,-.065f,.078f)
                    *Ease(-Remaining,.37f,.18f);
                height+=.121f*lift;
                passBend=Mathf.Max(0,passBend-.13f*lift);
            }
            if (platform && completedStroke)
            {
                float pace = Mathf.Abs(Vector3.Dot(Report.incoming,p.Forward));
                float amount = Easy ? 1 : Mathf.Clamp01(-Report.mouseAdjustment.y*1.25f);
                float absorb = Mathf.InverseLerp(10,15,pace) * amount;
                // Hold the low platform briefly on a hard dig. Sending it
                // upward at the same time would cancel the give at the wrist.
                height -= .16f * extend * absorb;
                cushion = absorb *
                    Mathf.SmoothStep(0,1,age/.07f) * Mathf.SmoothStep(1,0,(age-.07f)/.155f);
            }
            float lean = platform || overhead ? 0 : Mathf.Sign(handSide)*w;
            float wideReach=ReachPass && p.Grounded && !p.Charging && !p.Pushing && lean!=0 ?
                Ease(age,-.285f,-.004f)*Ease(age,.342f,.04f) : 0;
            float reachShift=.054f*Mathf.Sign(lean)*wideReach;
            float plant = step * Ease(age,-.47f,-.096f) * Ease(age,.45f,.39f);
            float recover = Mathf.InverseLerp(.006f,.38f,age);
            float travel = Vector3.Dot(p.Feet-Report.trialStart,p.Right);
            float lateral = sidePass && platform ? Mathf.Clamp(handSide*1.11f,-.41f,.41f) :
                Mathf.Clamp(handSide,-.25f,.25f);
            if (platform && EasyReceive(Report.contacted ? Report.contactTime : Clock))
            {
                // Read the descending ball in the player's frame. Flex the
                // knees for a low ball and share a wide reach between the
                // shoulder line and the joined grip. Pose still solves both
                // arm lengths against the real shoulders and planted feet.
                float adjust=w*Ease((Report.contacted ? Report.contactTime : Clock)-Report.actionPressTime,0,.115f);
                float low=Mathf.Clamp(.82f-handHeight,0,.25f)*adjust;
                if (p.Grounded && !p.Charging && !p.Pushing)
                    passBend=Mathf.Min(1-p.Crouch,passBend+.78f*low);
                height-=low;
                float extra=Mathf.Sign(handSide)*Mathf.Clamp(Mathf.Abs(handSide)-Mathf.Abs(lateral),0,.16f)*adjust;
                lateral+=extra;
                reachShift+=.30f*extra;
            }
            if (overhead && EasyReceive(Report.contacted ? Report.contactTime : Clock))
            {
                // Share a leaning overhead receive between the shoulder
                // line and the hands, easing back out on the follow-through.
                float offset=Mathf.Clamp(Mathf.Abs(handSide)-.15f,0,.20f);
                reachShift+=Mathf.Sign(handSide)*offset*.24f*w;
            }
            if (sidePass && platform)
            {
                // The outside shoulder comes forward during a side plant.
                // Bring both forearms back under the intercept. The cupped
                // left hand sits slightly behind the right in this grip.
                float paired=Ease(Mathf.Abs(handSide),.37f,.15f);
                lateral+=paired*(-.032f*plant+.018f*Mathf.Abs(plant));
                lateral-=plant*.031f*Ease(Mathf.Abs(handSide),.09f,.20f)*Ease(Mathf.Abs(handSide),.40f,.275f);
            }
            Body.Pose(p.Feet, bodyYaw, p.Velocity, p.Grounded, p.Crouch + passBend,
                platform ? w : 0, p.Stride, CameraIndex == 0, plant,
                height, lateral, impact: platform && !Report.emergencyLift ? ContactPulse() : 0,
                cushion: cushion, sideReach: lean, drive: LateralPass ? p.PostureDrive : p.Drive, stepRecovery: recover,
                // A changing single/double-arm prediction may change the
                // grip, but never swap support feet under the pelvis.
                sidePass: sidePass, sideTravel: travel, sideStep: poseStep, receiveReady:true,reachShift:reachShift);
            if (w < .01f || Clock < 0 || platform) return;
            float shoulder = 1.365f - .32f * (p.Crouch + passBend);
            if (overhead)
            {
                // Yield to the incoming ball, then send it away with the
                // same wrist rhythm as a setter. A fixed extra load used
                // to pull both hands down as the ball was rising.
                float recoil=0;
                float push=completedStroke ? FingerDrive(age,out recoil,true) : 0;
                float high = Mathf.Clamp(handHeight - shoulder - .13f, .22f, .58f);
                // Leave some reach for the follow-through. An extra long
                // push drove the shoulder into the arm's length stop on
                // the very first frame of free flight.
                Body.RaiseArms(w, w, .39f - recoil*.027f + push*.021f, handSide*.72f,
                    high - recoil*.043f + push*.146f, HandShape.Set,
                    recoil-.56f*push*Mathf.SmoothStep(1,0,(age-.115f)/.1f));
            }
            else
            {
                bool left = passType == "左手";
                // A wide incoming ball is read before the button press. Reach
                // long in preparation, then lift from the shoulder instead of
                // snapping the elbow open after the collision. Player.Receive
                // still decides whether a real touch is active or passive.
                float give=Report.emergencyLift ? 0 : ContactPulse();
                float open=Ease(age,-.315f,-.115f)*Ease(age,.285f,.070f)
                    * Ease(w,.015f,.31f)*Ease(Clock,0,.12f);
                Body.RaiseArms(left ? w : 0, left ? 0 : w, .669f+.035f*wideReach-.036f*give,
                    Mathf.Clamp(handSide - Mathf.Sign(handSide)*.2f - .18f*lean-.45f*reachShift, -.58f, .58f),
                    Mathf.Clamp(handHeight - shoulder - .095f + .08f*w, -.47f, .44f)
                        +.116f*extend-.018f*give, HandShape.Dig, reachOpen:open);
                if (wideReach>0)
                    Body.CounterReach(left,wideReach,Ease(age,-.253f,.028f)*Ease(age,.39f,.084f));
            }
        }


        internal static void VerifyPractice(TrainingTrial t)
        {
            // Report independent drill failures together on a batch run.
            var failures = new System.Collections.Generic.List<Exception>();
            foreach (var check in new Action<TrainingTrial>[] {
                VerifyPassVariants, VerifyEasyLift, VerifyAdjustmentStep, VerifyExtraShuffle,
                VerifyServes, VerifySetting, VerifyNet, VerifyDive })
            {
                try { check(t); }
                catch (InvalidOperationException e) { Debug.LogException(e); failures.Add(e); }
            }
            if (failures.Count > 0) throw new AggregateException(failures);
            foreach (var item in SkillCatalog.All)
            {
                if (!item.Playable) continue;
                t.Begin(item.Task,true,.6f);
                if (t.IsNet || t.IsDive || t.Drill == Drill.Short || t.IsServe) continue;
                int side = item.Task == Drill.Left || item.Task == Drill.StepLeft ? -1 :
                    item.Task == Drill.Right || item.Task == Drill.StepRight ? 1 : 0;
                bool passive = t.Drill == Drill.Head || t.Drill == Drill.Chest;
                for(int i=0; i<800 && !t.Ball.Landed; i++)
                {
                    float dt = t.Remaining;
                    t.Tick(new MotionInput {
                        Move = i < (t.Drill == Drill.Left || t.Drill == Drill.Right ? 59 : 41)
                            ? Vector2.right*side : Vector2.zero,
                        Pass = !passive && dt <= .175f && dt > .175f-Dt
                    });
                }
                var r = t.Report;
                if (!r.contacted || !r.landed || r.passed == passive ||
                    (item.Task == Drill.Chest && (r.bodyPart!="躯干" || r.passiveTouches!=1)) ||
                    (item.Task == Drill.Head && r.bodyPart!="头部") ||
                    (item.Task == Drill.High && r.action != "双手上手") ||
                    ((item.Task == Drill.StepLeft || item.Task == Drill.StepRight ||
                        item.Task == Drill.Left || item.Task == Drill.Right) && r.action != "双臂垫球") ||
                    (item.Task == Drill.ReachLeft && r.action != "左手") ||
                    (item.Task == Drill.ReachRight && r.action != "右手"))
                    throw new InvalidOperationException($"Practice {item.Id} {r.action} {r.result} gap {r.closestArmGap} " +
                        $"click {r.clickTime} contact {r.contactTime} landing {r.landingCenter} net {t.Ball.NetHits}");
            }
        }

        // Replay the same short feed at a real joint. Find its contact tick
        // without a press, then compare a click on that tick and one later.
        private static void VerifyEasyLift(TrainingTrial t)
        {
            foreach (bool low in new[] {false,true})
            {
                void Feed(bool easy)
                {
                    t.Begin(Drill.Front,easy,0);
                    for (int n=0;n<12;n++) t.Tick(default);
                    var joint=t.Body.Root.Find(low ? "Calf and knee pad" : "Raglan jersey");
                    var target=joint.TransformPoint(0,low ? .55f : .31f,0);
                    var outward=low ? Vector3.left : Vector3.back;
                    t.Ball.Launch(target+.405f*outward,-12f*outward,Vector3.zero,true);
                }
                Feed(true);
                int touch=0;
                while (!t.Report.contacted && touch<7) { t.Tick(default); touch++; }
                if (!t.Report.contacted || t.Report.passed || t.Report.passiveTouches==0)
                    throw new InvalidOperationException($"Missing passive receive control low={low}");
                string patch=t.Report.contactSurface;
                foreach (int delay in new[] {0,1})
                foreach (bool easy in new[] {false,true})
                {
                    Feed(easy);
                    for (int n=1;n<=touch+1;n++) t.Tick(new MotionInput {Pass=n==touch+delay});
                    var r=t.Report;
                    bool active=easy && delay==0;
                    if (!r.contacted || r.contactSurface!=patch || r.presses!=1 || r.passed!=active || r.emergencyLift!=active ||
                        (active ? r.outgoing.y<=0 || r.passiveTouches!=0 ||
                            Vector3.Dot(r.outgoing-r.surfaceVelocity,r.surfaceNormal)<-.001f :
                            r.passiveTouches==0))
                        throw new InvalidOperationException($"Easy receive {r.mode}/{delay} {patch} " +
                            $"{r.contactSurface} pressed={r.presses} passed={r.passed} v={r.outgoing:F3}");
                }
            }
        }

        // Reproduce a short extra A/D step on a straight feed, then release
        // the key. Use the same motor and actual skin as live play.
        private static void VerifyAdjustmentStep(TrainingTrial t)
        {
            foreach (bool easy in new[] {true,false})
            foreach (int side in new[] {-1,1})
            {
                foreach (var drill in new[] {Drill.Front,Drill.SetHigh})
                {
                    t.Begin(drill,easy,0);
                    float worst = 0;
                    bool ready = false;
                    bool set = t.IsSet;
                    int click = set ? (easy ? 43 : 31) : (easy ? 56 : 44);
                    // Follow the full outgoing arc through the descending
                    // setter plane and first landing.
                    for (int n=Mathf.RoundToInt(t.Remaining/Dt);n>=-390 && !t.Ball.Landed;n--)
                    {
                        if (n==65)
                        {
                            var meet = set ? t.netFeedPoint : t.stance+new Vector3(0,1.03f,.67f);
                            ready = t.CanReachTouch(meet,t.Remaining);
                        }
                        var previous = t.Player.Velocity;
                        t.Tick(new MotionInput {
                            Move = n<=144 && n>116 ? side*Vector2.right : Vector2.zero,
                            Pass = n==click
                        });
                        if (t.Report.contacted) continue;
                        worst = Mathf.Max(worst,Vector3.Distance(t.Player.Feet,t.Report.trialStart));
                        if (Vector3.Distance(previous,t.Player.Velocity)>(t.brakeRate+.01f)*Dt)
                            throw new InvalidOperationException($"Unbounded step {drill} {previous} to {t.Player.Velocity}");
                    }
                    var r=t.Report;
                    if (!ready || worst<.28f || Vector3.Distance(r.playerAtTouch,r.trialStart)>.09f ||
                        !r.landed || !r.passed || r.action!=(set ? "高球" : "双臂垫球") || r.passiveTouches!=0 ||
                        r.presses!=1 || r.outgoing.y<4 || (!set && !r.measuredAtSetter))
                        throw new InvalidOperationException($"Adjustment {drill}/{r.mode}/{side} " +
                            $"ready={ready} travel={worst:F3} at={r.playerAtTouch:F3} {r.action} v={r.outgoing:F3}");
                }

                // A click on the jump-release frame belongs to the upcoming
                // swing. The plant still takes every scheduled ground step.
                t.Begin(Drill.Spike,easy,0);
                for (int n=Mathf.RoundToInt(t.Remaining/Dt);n>=-60 && !t.Report.contacted;n--)
                {
                    var input=AttackExample(n,false,easy);
                    input.Pass = n==48 && side>0;
                    input.RightClick = n==48 && side<0;
                    t.Tick(input);
                }
                var attack=t.Report;
                if (!attack.passed || attack.action!=(side>0 ? "扣球" : "吊球") || attack.presses!=1 ||
                    Mathf.Abs(attack.jumpTime-attack.clickTime-PlantTicks*Dt)>.001f || attack.passiveTouches!=0)
                    throw new InvalidOperationException($"Buffered attack {attack.mode}/{side} " +
                        $"press={attack.clickTime:F3} jump={attack.jumpTime:F3} {attack.action}");

                t.Begin(side<0 ? Drill.StepLeft : Drill.StepRight,easy,0);
                int early=easy ? 66 : 51;
                for(int n=Mathf.RoundToInt(t.Remaining/Dt);n>=-46 && !t.Report.contacted;n--)
                    t.Tick(new MotionInput {Pass=n==early});
                if(!t.Report.passed || side*t.Player.Feet.x<.51f)
                    throw new InvalidOperationException($"Committed step {t.Drill}/{t.Report.mode} {t.Player.Feet:F3} {t.Report.action}");
                t.Begin(side<0 ? Drill.StepLeft : Drill.StepRight,easy,0);
                while(t.Remaining>.25f)t.Tick(default);
                if (t.CanReachTouch(t.stance+new Vector3(0,1.03f,.67f),t.Remaining))
                    throw new InvalidOperationException($"Unreachable side cue {t.Drill}/{t.Report.mode}");
                for (int n=Mathf.RoundToInt(t.Remaining/Dt);n>=-80 && !t.Ball.Landed;n--)
                    t.Tick(new MotionInput {Pass=n==28});
                if (t.Report.contacted || t.Player.Feet!=t.Report.trialStart)
                    throw new InvalidOperationException($"Automatic chase {t.Drill}/{t.Report.mode}");
            }
        }

        // Forty-two lateral input ticks and a coast produce ~85 cm of
        // displacement. This exceeds the old adjustment range. Pro keeps
        // its original range and a late tap cannot initiate a long stride.
        private static void VerifyExtraShuffle(TrainingTrial t)
        {
            foreach (var drill in new[] {Drill.Front,Drill.SetHigh})
            foreach (bool easy in new[] {false,true})
            {
                t.Begin(drill,easy,0);
                int due=Mathf.RoundToInt(t.Remaining/Dt);
                float travel=0;
                bool ready=false;
                for (int n=due;n>=-60 && !t.Report.contacted;n--)
                {
                    if (n==30)
                    {
                        var mark=t.IsSet ? t.netFeedPoint : t.stance+new Vector3(0,1.03f,.67f);
                        ready=t.CanReachTouch(mark,t.Remaining);
                    }
                    t.Tick(new MotionInput {Move=due-n<42 ? Vector2.left : Vector2.zero,Pass=n==30});
                    travel=Mathf.Max(travel,Vector3.Distance(t.Player.Feet,t.Report.trialStart));
                }
                var r=t.Report;
                float drift=Vector3.Distance(t.Player.Feet,r.trialStart);
                if (travel<.8f || travel>.90f || r.presses!=1 ||
                    (easy ? !ready || drift>.09f || !r.passed || r.emergencyLift || r.contactProbe<0 :
                        ready || drift<.8f || r.passed))
                    throw new InvalidOperationException($"Extra shuffle {drill}/{r.mode} " +
                        $"travel={travel:F3} drift={drift:F3} ready={ready} {r.action}/{r.contactSurface}");
            }
        }

        private static void VerifyPassVariants(TrainingTrial t)
        {
            VerifySidePlatform(t);
            // Check the real shoulder, elbow and wrist before the button
            // edge. Reading an incoming ball cannot activate the dig itself.
            foreach (bool left in new[] { true, false })
            {
                t.Begin(left ? Drill.ReachLeft : Drill.ReachRight,true,0);
                var shoulder=t.Body.Root.Find(left ? "Left shoulder" : "Right shoulder");
                for (int i=0;i<41;i++)
                {
                    t.Tick(default);
                    if (i<33) continue;
                    var elbow=left ? t.last.l0 : t.last.r0;
                    var wrist=(left ? t.last.left : t.last.right).centres[HandSurface.Wrist];
                    float angle=Vector3.Angle(shoulder.position-elbow,wrist-elbow);
                    if (angle<160 || t.Player.Active || t.Report.contacted)
                        throw new InvalidOperationException($"Wide dig preparation {left} at {i}: {angle}");
                }
            }
            // An early accepted command must still be extending in the final
            // 60 ms. A second tap cannot restart it, or shorten the recovery.
            foreach (bool easy in new[] { true, false })
            {
                t.Begin(Drill.Front, easy, 0);
                float lead = easy ? .34f : .21f;
                float before = 0;
                bool advancing = false;
                for (int i = 0; i < 240 && !t.Report.contacted; i++)
                {
                    float left = t.Remaining;
                    t.Tick(new MotionInput { Pass = (left <= lead && left > lead - Dt) ||
                        (left <= .06f && left > .06f - Dt) });
                    if (left <= .07f && left > .07f - Dt) before = t.touchReach;
                    if (left <= .03f && left > .03f - Dt)
                        advancing = before > .3f && t.touchReach > before + .08f;
                }
                if (!advancing || !t.Report.passed || t.Report.presses != 2 ||
                    t.Report.actionPressTime >= t.Report.clickTime)
                    throw new InvalidOperationException($"Receive timing {easy} {before} -> {t.touchReach}");
            }
            // Replay real input through the motor, including the last braking
            // step. No test changes the player's transform to force a contact.
            TrialReport Run(Drill task, bool easy, int steps = 0, float force = 0)
            {
                t.Begin(task, easy, .6f);
                bool followed = false;
                for (int i = 0; i < 730 && !t.Ball.Landed; i++)
                {
                    float lead = easy ? .31f : .145f;
                    bool press = t.Remaining <= lead && t.Remaining > lead - Dt;
                    t.Tick(new MotionInput {
                        Move = task == Drill.Short ? (t.Clock >= .12f ? Vector2.up : Vector2.zero) :
                            i < Mathf.Abs(steps) ? Vector2.up * Mathf.Sign(steps) : Vector2.zero,
                        Pass = press,
                        Mouse = t.Remaining <= .095f && t.Remaining > .095f-Dt
                            ? Vector2.up * force * 185 : Vector2.zero
                    });
                    if (t.Report.passed && t.Clock > t.Report.contactTime + .25f && t.LockView)
                        followed = true;
                }
                var r = t.Report;
                if (!r.landed || r.passed && (!followed || t.LockView))
                    throw new InvalidOperationException($"Receive follow {task} {r.result}: {followed}/{t.LockView}");
                return r;
            }
            foreach (var drill in new[] { Drill.StepLeft, Drill.StepRight })
                if (Run(drill, true).contacted)
                    throw new InvalidOperationException($"Stationary player reached {drill}");
            var shortBall = Run(Drill.Short, false);
            if (!shortBall.passed || Mathf.Abs(t.Player.Feet.z + 2.575f) > .06f ||
                shortBall.moveAtTouch.sqrMagnitude > .01f || shortBall.crouchAtTouch < .18f)
                throw new InvalidOperationException($"Short step {shortBall.action} feet={t.Player.Feet} " +
                    $"speed={shortBall.moveAtTouch} bend={shortBall.crouchAtTouch}");
            var back = Run(Drill.High, true, -45);
            var forward = Run(Drill.Front, true, 45);
            if (back.action != "双臂垫球" || forward.action != "双手上手")
                throw new InvalidOperationException($"Height selection: back={back.action} {back.contactPoint}, " +
                    $"forward={forward.action} {forward.contactPoint}");
            var normal = Run(Drill.Front, false);
            var light = Run(Drill.Push, false);
            var lifted = Run(Drill.Push, false, force: 1);
            if (normal.passApex < 4.2f || normal.passApex > 5.25f ||
                lifted.passApex < light.passApex + .4f || lifted.setterCrossing.z >= -.4f)
                throw new InvalidOperationException($"Pass arc: {normal.passApex} light={light.passApex} " +
                    $"lifted={lifted.passApex} goal={lifted.setterCrossing}");
            var rigid = Run(Drill.Brake, false);
            var soft = Run(Drill.Brake, false, force: -.82f);
            var automatic = Run(Drill.Brake, true);
            if (rigid.incoming.magnitude < 16 || rigid.landingCenter.z <= 0 ||
                !soft.measuredAtSetter || soft.setterCrossing.z > -.4f ||
                !automatic.measuredAtSetter || automatic.setterCrossing.z > -.4f)
                throw new InvalidOperationException($"Heavy ball: {rigid.incoming}, rigid={rigid.landingCenter}, " +
                    $"cushion={soft.setterCrossing}, easy={automatic.setterCrossing}");
        }

        // REC-005-L #4 and its mirror. Overstep the receiving line slightly
        // and measure the resulting support and contact, not just the label.
        private static void VerifySidePlatform(TrainingTrial t)
        {
            foreach (int side in new[] {-1,1})
            foreach (bool easy in new[] {false,true})
            {
                t.Begin(side<0 ? Drill.StepLeft : Drill.StepRight,easy,0);
                float slip = 0;
                Vector3 previousLeft = default, previousRight = default;
                FootworkSample pose = default;
                for (int n=Mathf.RoundToInt(t.Report.predictedTime/Dt);n>=-20 && !t.Report.contacted;n--)
                {
                    t.Tick(new MotionInput {
                        Move = n<=103 && n>=51 ? side*Vector2.right : Vector2.zero,
                        // Pro #4 pressed 278 ms before the nominal meet.
                        Pass = n==(easy ? 21 : 34)
                    });
                    t.Body.ReadFootwork(ref pose);
                    var left = t.Body.Root.TransformPoint(pose.leftShoe);
                    var right = t.Body.Root.TransformPoint(pose.rightShoe);
                    if (t.Player.Speed > 1.6f && t.Player.Speed < 3.5f)
                    {
                        float movement = Mathf.Min(Mathf.Abs(left.x-previousLeft.x),Mathf.Abs(right.x-previousRight.x));
                        slip = Mathf.Max(slip,movement);
                    }
                    previousLeft = left;
                    previousRight = right;
                }
                var a = t.last;
                var start = .5f*(a.l0+a.r0);
                var axis = a.Hands-start;
                var p = t.Report.contactPoint;
                float fraction = Vector3.Dot(p-start,axis)/Mathf.Max(.001f,axis.sqrMagnitude);
                float gap = Mathf.Max(Vector3.Distance(p,Closest(p,a.l0,a.l1)),
                    Vector3.Distance(p,Closest(p,a.r0,a.r1)));
                string result = $"Side platform {side}/{t.Report.mode}: support={slip:F4}, from elbow={fraction:F3}, far arm={gap:F3}, t={t.Report.contactTime:F4}";
                Debug.Log(result);
                if (!t.Report.passed || t.Report.action != "双臂垫球" || fraction > 1 || fraction<.12f ||
                    gap>.245f || slip>.009f)
                    throw new InvalidOperationException(result);
            }
        }
    }
}
