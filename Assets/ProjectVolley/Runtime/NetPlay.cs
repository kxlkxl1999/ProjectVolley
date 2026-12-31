using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class PlayerMotor
    {
        // Limit the requested running velocity. Tick still applies the athlete's
        // acceleration, braking, jump impulse and actual flight momentum.
        internal void BrakeForPlant(ref MotionInput input, float distance)
        {
            float limit = input.Sprint ? profile.sprintSpeed : profile.forwardSpeed;
            float stop = Mathf.Sqrt(2 * profile.braking * Mathf.Max(0, distance));
            if (limit > 0) input.Move.y = Mathf.Min(input.Move.y, stop / limit);
        }

        internal void UsePlantSpeed(float measuredPeak)
        {
            // A braking step converts part of the run into vertical impulse.
            // Never add this speed to the horizontal velocity.
            peakRun = Mathf.Max(peakRun, measuredPeak);
        }
    }

    internal sealed partial class TrainingTrial
    {
        private enum NetRole { Hitter, Blocker, Setter }
        private NetRole netRole;
        private Vector3 netFeedPoint;
        private float swingStart, handWeight, blockLift;
        private const float AttackLead = .18f;
        private float AttackBuffer => Easy ? .46f : .415f;
        private Vector3 attackAim;
        private float attackDrop;
        private bool planAttack;
        private bool isRightAction, leftReach, twoHands, stretch, attackLocked;
        private const float ClosingStep = 0.70f;
        private float approachPeak, peakTime, stepBlend, standingLoad, drawDistance, drawStanding;
        private bool waitingForPlant, autoPlant, shuffle, standingPlant;
        private const int PlantTicks = 10;
        // Keep the input buffer independent of the displayed stance.
        private const int AttackBufferTicks = 102, AttackPlantTicks = 48;
        private int AttackTicksLeft => Mathf.RoundToInt(Remaining / Dt);
        private bool CanTimeAttack => Easy && IsAttack && Tracking && Report.jumps==0 &&
            Player.Grounded && !Player.Pushing && plantTicks==0;
        private int plantTicks;
        private float attackSupportZ;
        private float blockLean, blockRecovery, blockReady;
        private bool strikingLeft;
        private static readonly int[] Routes = { 4, 3, 2, 1, 6, 7 };
        internal int NetTarget { get; private set; }
        internal bool SetterLocked => Clock >= setterLockTime;

        // The drill only supplies the training role, feed and starting geometry.
        // The contact solver never branches on the drill ID.
        private void BeginNet(Drill next, bool reset)
        {
            var r = Report;
            netRole = IsSet ? NetRole.Setter : IsAttack ? NetRole.Hitter : NetRole.Blocker;
            swingStart = -10;
            planAttack = false;
            blockLift = handWeight = 0;
            approachPeak = stepBlend = standingLoad = 0;
            waitingForPlant = autoPlant = shuffle = standingPlant = false;
            strikingLeft = false;
            plantTicks = 0;
            attackSupportZ = float.NegativeInfinity;
            blockLean = blockRecovery = 0;
            blockReady = 1;
            Body.ResetNetArms();
            peakTime = -10;
            isRightAction = leftReach = twoHands = stretch = attackLocked = false;
            NetTarget = next == Drill.Dump ? 7 : 4;
            float yaw = 0;
            Vector3 start;
            float seconds = 1.60f;
            if (netRole == NetRole.Blocker)
            {
                seconds = 1.25f;
                float x = next == Drill.MoveBlock ? 1.65f : 0;
                start = new Vector3(0, 0, -0.47f);
                r.feedOrigin = new Vector3(x, 2.90f, 6.5f);
                netFeedPoint = new Vector3(x, 2.67f, -.016f);
            }
            else if (netRole == NetRole.Setter)
            {
                BeginSetting(next, out start, out yaw, out seconds);
            }
            else
            {
                yaw = next == Drill.Small ? 51 : next == Drill.Cross ? 38 :
                    next == Drill.Line ? 0 : next == Drill.BackAttack ? -4 : 24;
                bool forced = next == Drill.Forced;
                bool back = next == Drill.BackAttack;
                // Restore the inside lane of the original outside set. For
                // the pipe, the unplayed ball should LAND 2.5–3 m from the
                // net. The hitter leaves behind the line and drifts forward.
                var facing = Quaternion.Euler(0, yaw, 0);
                netFeedPoint = new Vector3(back ? 0 : -2.85f, forced ? 2.46f : 2.96f,
                    back ? -2.69f : next == Drill.Small ? -0.46f : -0.68f);
                start = netFeedPoint - facing * new Vector3(forced ? 0.64f : 0.20f, 0, back ? 4.60f : 3.55f);
                start.y = 0;
                // Give the front edge of the shoe room on the closing step.
                // Keep the original run-up and set relative to one another.
                r.feedOrigin = new Vector3(0.85f, 2.18f, back ? -1f : -.85f);
            }
            if (reset)
            {
                Player.Feet = start;
                Player.Yaw = yaw;
                Player.Pitch = -12;
            }
            stance = start;
            r.trialStart = Player.Feet;
            r.predictedTime = seconds;
            r.feedVelocity = VolleyBall.Aim(r.feedOrigin, netFeedPoint, seconds, true);
            float lockAt = netRole == NetRole.Setter ? setterLockTime : 0;
            r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(lockAt, seconds);
            Ball.Launch(r.feedOrigin, r.feedVelocity, Vector3.zero, true);
        }

        // Footwork is tied to distance along the chosen run-up, not the feed
        // clock. Turning away, sidestepping or releasing W cancels the assist.
        private float ToPlant => Vector3.Dot(netFeedPoint - Player.Feet, Player.Forward) - 0.46f;
        // A closing foot coming under the hips takes over some of the
        // penultimate leg's load. This is not a jump command.
        internal float ClosingWeight => stepBlend*Ease(PlantETA,.129f,.014f)*Ease(PlantETA,-.211f,-.021f);

        internal void ClearLostPress()
        {
            // A tap already accepted by Easy no longer needs a held key.
            if (IsAttack && (autoPlant || plantTicks > 0)) return;
            waitingForPlant = false;
            if (Player.Charging) Player.CancelCharge();
        }

        // A short correction after releasing the movement keys is possible
        // during an accepted jump preparation. Keep both the stop and the
        // athlete's existing horizontal momentum in the motor.
        private Vector3 AttackStep(Vector3 feet)
        {
            var delta=Vector3.ProjectOnPlane(netFeedPoint-feet,Vector3.up);
            float shoulder=Vector3.Dot(delta,Player.Right)<-.12f ? -.20f : .20f;
            var step=delta-.43f*Player.Forward-shoulder*Player.Right;
            if (step.sqrMagnitude>.54f*.54f || step.sqrMagnitude<.055f*.055f) return Vector3.zero;
            return step;
        }

        private void Approach(ref MotionInput input)
        {
            if (!Player.Grounded) return;
            float distance = ToPlant;
            float lateral = Vector3.Dot(netFeedPoint - Player.Feet, Player.Right);
            bool aligned = Remaining > 0 && distance > -0.25f && distance < 3.4f &&
                Mathf.Abs(lateral) < 0.86f && Mathf.Abs(input.Move.x) < 0.45f;
            bool advancing = aligned && input.Move.y > 0.2f;
            // The player can release W while coasting through the braking
            // stride. Keep the backswing during that loaded step instead of
            // changing to a running arm pump and back before the feet close.
            bool planted = aligned && stepBlend > 0 && input.Move.y >= 0 &&
                (distance < ClosingStep || (input.JumpDown || waitingForPlant || plantTicks > 0) && distance < 1.38f);
            if (advancing && stepBlend == 0) shuffle = Mathf.Sin(Player.Stride) < -0.1f;
            stepBlend = Mathf.MoveTowards(stepBlend, advancing || planted ? 1 : 0, 10f * Dt);
            // Tick advanced the clock before consuming this input. Use the
            // same interval the player just saw, independent of the overlay.
            if (input.JumpDown && plantTicks == 0) waitingForPlant = true;
            int lead = AttackTicksLeft + 1;
            if (waitingForPlant && CanTimeAttack && lead<=AttackBufferTicks && lead>=AttackPlantTicks)
                autoPlant = true;
            if (autoPlant && lead>AttackPlantTicks && input.Move.sqrMagnitude<.01f && netFeedPoint.y>=2.54f)
            {
                var step=AttackStep(Player.Feet);
                float remaining=(lead-AttackPlantTicks)*Dt;
                var shuffleVelocity=Vector3.ClampMagnitude(step/(remaining+.12f),1.72f);
                if (shuffleVelocity.sqrMagnitude>0)
                {
                    float forward=Vector3.Dot(shuffleVelocity,Player.Forward);
                    float limit=forward<0 ? profile.backwardSpeed : input.Sprint ? profile.sprintSpeed : profile.forwardSpeed;
                    input.Move.y=forward/Mathf.Max(.1f,limit);
                    input.Move.x=Vector3.Dot(shuffleVelocity,Player.Right)/Mathf.Max(.1f,profile.lateralSpeed);
                }
            }
            // A standing hitter has no penultimate stride. Shift the hips
            // back and start the arm swing while awaiting the plant.
            bool stationary = Player.Speed < .7f && stepBlend <= .01f && input.Move.sqrMagnitude < .01f;
            if (plantTicks == 0)
                standingLoad = Mathf.MoveTowards(standingLoad,stationary && waitingForPlant ? 1 : 0,7*Dt);
            bool commit = waitingForPlant && (autoPlant ? lead<=AttackPlantTicks : input.JumpUp);
            input.JumpDown = input.JumpUp = false;
            if (commit)
            {
                waitingForPlant = autoPlant = false;
                standingPlant = stationary;
                plantTicks = PlantTicks;
                input.JumpDown = true;
                if (!Report.contacted && !Ball.Landed) attackSupportZ = float.NegativeInfinity;
            }
            else if (plantTicks > 0 && --plantTicks == 0)
            {
                input.JumpUp = true;
                strikingLeft = lateral < -.12f;
            }
            // At input time the rig still holds the preceding court pose.
            // Include the final plant and toe roll but never the airborne
            // toes or landing. The drill reports a fault without steering
            // the athlete or changing the result of a physical contact.
            if (Drill == Drill.BackAttack && !Report.contacted && !Ball.Landed && (plantTicks > 0 || input.JumpUp))
                attackSupportZ = Mathf.Max(attackSupportZ, Body.FrontOfSupport());
            if (input.JumpUp && Mathf.Abs(lateral) < .86f && distance < ClosingStep)
            {
                float reserve = 1f - Mathf.InverseLerp(.56f, .78f, Clock - peakTime);
                Player.UsePlantSpeed(approachPeak * reserve);
            }
            if (!advancing && !planted) return;
            float speed = Vector3.Dot(Player.Velocity, Player.Forward);
            if (speed > approachPeak || Clock - peakTime > 0.7f)
            {
                approachPeak = speed;
                peakTime = Clock;
            }
            if (advancing) Player.BrakeForPlant(ref input, distance);
            // Put a close high set over the hitting shoulder during the
            // approach. Leave a deliberate lateral input and a stretched,
            // low safety ball alone. The actual jump keeps its momentum.
            float sideError = lateral - .20f;
            if (Tracking && netFeedPoint.y>=2.54f && Mathf.Abs(input.Move.x)<.01f &&
                Mathf.Abs(sideError)<(Easy ? .74f : .63f) && distance>.06f && plantTicks==0)
            {
                float close = Mathf.Max(0,Mathf.Abs(sideError)-.035f);
                float steer = Mathf.Min(1.45f,Mathf.Sqrt(2*brakeRate*close));
                input.Move.x = Mathf.Sign(sideError)*steer/Mathf.Max(.1f,profile.lateralSpeed);
            }
        }

        // The plant and the landing both own their support pose. Cross-fade
        // the ordinary running lean and arm pump on the ground so that they
        // cannot disappear or return in a single frame at the boundary.
        private float AttackGait
        {
            get
            {
                if (!Player.Grounded) return 1;
                if (Report.jumpLanded && Clock-Report.jumpLandingTime < .12f)
                    return Mathf.SmoothStep(0,1,(Clock-Report.jumpLandingTime)/.12f);
                return 1-stepBlend*Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.66f,.89f,ToPlant));
            }
        }

        // Keep the landing impulse and the jump height in the motor. The
        // visible knee bend begins on the penultimate stride and unwinds
        // through toe-off, before the heels trail the hips in flight.
        private float AttackCrouch
        {
            get
            {
                if (!Player.Grounded) return 0;
                float release = plantTicks > 0 ? 1f-plantTicks/(float)PlantTicks : 0;
                // The motor reports landing before ApproachPose clears the
                // previous run-up. Never apply that load on the landing tick.
                float dip = Player.LandedSpeed > 0 ? 0 :
                    stepBlend * Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.66f,.89f,ToPlant));
                // Load while braking, then accelerate all the way through
                // the toes. A smoothstep ending at takeoff would remove the
                // upward momentum just as the flight motor takes over.
                float drive = Mathf.Clamp01(release/.923f);
                float standing = Player.LandedSpeed > 0 ? 0 : Mathf.SmoothStep(0,1,standingLoad);
                float bend = Mathf.Max(.50f*dip,.42f*standing)*(1-drive*drive);
                // A quick tap leaves only the plant interval for the
                // countermovement. Its final slope still drives toe-off.
                if (standingPlant && plantTicks > 0)
                    bend += .90f*(1-standing)*drive*drive*(1-drive);
                if (!Report.jumpLanded) return bend;
                float age = Clock - Report.jumpLandingTime;
                float absorb = .54f*Mathf.SmoothStep(0,1,age/.094f)*Mathf.SmoothStep(1,0,(age-.094f)/.21f);
                return Mathf.Max(bend,absorb);
            }
        }

        private void ApproachPose(float swingAge,float guideLag)
        {
            if (Player.LandedSpeed > 0)
            {
                stepBlend = standingLoad = 0;
                standingPlant = false;
            }
            // Preserve the landing stance across the switch to ground gait.
            // Carry a small part of the braking distance under the hips,
            // then let normal walking take over if the player keeps running.
            if (!Player.Grounded || Report.jumpLanded)
            {
                float age = Player.Grounded ? Clock-Report.jumpLandingTime :
                    Clock-Report.jumpTime+Dt-2*Report.takeoffVelocity.y/9.81f;
                if (age > -.155f && age < .26f)
                {
                    var drift = Vector3.ProjectOnPlane(Report.takeoffVelocity,Vector3.up);
                    var travel = Player.Grounded ? Report.jumpLandingFeet-Player.Feet : Vector3.zero;
                    float weight = Mathf.SmoothStep(0,1,(age+.155f)/.155f) *
                        Mathf.SmoothStep(1,0,(age-.086f)/.174f);
                    Body.LandingStance(travel+Vector3.ClampMagnitude(drift*.048f,.11f),weight);
                }
            }
            float d = ToPlant;
            float phase = Mathf.InverseLerp(2.87f, 1.95f, d) +
                Mathf.InverseLerp(1.95f, .93f, d) +
                Mathf.InverseLerp(.93f, .50f, d);
            float air = Player.Grounded ? 0 : Clock - Report.jumpTime;
            // The closing foot has to arrive before takeoff even when the
            // player releases farther from the net than the reference drill.
            float release = plantTicks > 0 ? 1f-plantTicks/(float)PlantTicks : Player.Grounded ? 0 : 1;
            phase = Mathf.Lerp(phase,3,Mathf.SmoothStep(0,1,release));
            float adjust = shuffle && d > 2.76f ? Mathf.Sin(Mathf.PI * Mathf.InverseLerp(3.40f, 2.76f, d)) : 0;
            if (stepBlend > 0 && air < 0.12f)
                Body.ApproachFeet(phase, stepBlend * Mathf.SmoothStep(1, 0, air / 0.12f), adjust,d);
            float lift = Mathf.SmoothStep(0, 1, air / 0.22f);
            float gather = stepBlend * Mathf.SmoothStep(0, 1, phase / .92f);
            float standing = Mathf.SmoothStep(0,1,standingLoad);
            if (standingPlant) standing = Mathf.Max(standing,Mathf.SmoothStep(0,1,release/.88f));
            gather = Mathf.Max(gather,standing);
            float load = Mathf.Lerp(gather, 1, lift) * Mathf.SmoothStep(1, 0, (air - 0.48f) / 0.2f);
            if (load <= 0) return;
            float foldAge = swingAge - AttackLead;
            if (release==0)
            {
                drawDistance=d;
                drawStanding=standing;
            }
            float armAge=release*PlantTicks*Dt+air;
            Body.PrepareHit(armAge, air, load, strikingLeft, swingAge, foldAge, drawDistance, AttackLead,
                stretch || isRightAction,drawStanding,PlantETA+armAge,attackAim.x,guideLag);
        }

        private void NetInput(ref MotionInput input)
        {
            var r = Report;
            bool click = input.Pass;
            input.Pass = false;
            bool open = !r.contacted && !Ball.Landed;
            bool setting = netRole == NetRole.Setter;
            bool blocking = netRole == NetRole.Blocker;
            if (IsAttack) Approach(ref input);
            if (blocking)
            {
                // A release can abort the block before contact. After impact
                // maintain the wall through descent, then absorb the landing.
                if (r.passed && (Player.Grounded || blockRecovery > 0)) blockRecovery += Dt;
                bool brace = r.passed && r.jumpTime <= r.contactTime && blockRecovery < .14f;
                // The previous touch belongs to its jump only. On another
                // takeoff bring both hands back to the ready position during
                // the knee bend. Only the button can extend them above it.
                bool preparing = !r.passed || !Player.Grounded || Player.Charging ||
                    input.JumpDown || click || input.Held || brace;
                blockReady = Mathf.MoveTowards(blockReady,preparing ? 1 : 0,Dt*6.3f);
                blockLift = Mathf.MoveTowards(blockLift, input.Held || click || brace ? 1 : 0, Dt*9);
                float speed = Vector3.Dot(Player.Velocity,Player.Right);
                blockLean = Mathf.MoveTowards(blockLean,Mathf.Clamp(speed/3.8f,-1,1),Dt*6);
            }
            if (setting && open)
            {
                BrakeForLowPass(ref input);
                if (Array.IndexOf(Routes, input.SetTarget) >= 0) NetTarget = input.SetTarget;
                if (input.Wheel != 0)
                {
                    int i = Array.IndexOf(Routes, NetTarget);
                    NetTarget = Routes[(i + Math.Sign(input.Wheel) + Routes.Length) % Routes.Length];
                }
            }
            // Follow the departing ball without re-arming the swing or
            // recording subsequent mouse motion as a change to this shot.
            if (!open) return;
            bool locked = LockView || (Tracking && IsAttack && Player.Charging && input.JumpUp);
            if (IsAttack && locked && !attackLocked)
            {
                r.adjustmentStart = (float)CalibrationMath.AdjustmentStart(Clock, r.predictedTime);
                adjustment = r.mouseAdjustment = Vector2.zero;
            }
            attackLocked = locked && IsAttack;
            // The plant commits the final step. Accept a swing tapped
            // during that step, keeping mouse control free until take-off.
            bool planting = IsAttack && Tracking && plantTicks>0 && Remaining<=AttackBuffer;
            if (!locked && !planting) return;
            if (locked && !Easy && Clock >= r.adjustmentStart && Remaining >= -0.12f)
            {
                adjustment.x = Mathf.Clamp(adjustment.x + input.Mouse.x, -185, 185);
                r.mouseAdjustment = adjustment / 185f;
            }
            if (locked) input.Mouse = Vector2.zero;
            bool alternate = input.RightClick && !blocking && (!setting || NetTarget != 7);
            if (!click && !alternate) return;
            if (!blocking && r.presses > 0 && Clock - swingStart < 0.27f) return;
            isRightAction = alternate && !click;
            r.presses++;
            r.clickTime = Clock;
            if (IsAttack)
            {
                float ideal = r.predictedTime - Dt - AttackLead;
                swingStart = Mathf.Clamp(ideal,Clock-(Easy ? .105f : .098f),
                    Clock+AttackBuffer-Dt-AttackLead);
                planAttack = true;
            }
            else swingStart = setting ? SetSwingStart() : Clock;
            r.Schedule(swingStart);
        }

        private static bool AwkwardAttack(float ahead,float side) =>
            ahead<.15f || ahead>.53f || Mathf.Abs(side)>.47f;

        // Plan after the motor has applied any take-off impulse on this tick.
        // Chasing a world-space target every tick used to cancel out the
        // last centimetres of the arm swing as the athlete moved forwards.
        private void PlanAttack()
        {
            planAttack = false;
            float drift = Mathf.Clamp(Remaining,0,AttackBuffer);
            Vector3 relative = netFeedPoint - Player.Feet - Player.Velocity*drift;
            float side = Vector3.Dot(relative, Player.Right);
            float ahead = Vector3.Dot(relative, Player.Forward);
            twoHands = false;
            leftReach = strikingLeft;
            stretch = Easy ? AwkwardAttack(ahead,side) : ahead > .59f || Mathf.Abs(side) > .54f;
            // Plan the palm face once. A slightly later contact meets a
            // lower ball, even for the same feed and approach. Take that
            // difference in the wrist, never by pausing the swinging arm.
            VolleyBall.Weights(drift,true,out float b,out _);
            float descent = Player.Velocity.y-9.81f*drift -
                (Ball.Velocity.y*(1-(float)VolleyBall.Drag*b)-9.81f*b);
            float delay = swingStart+AttackLead+Dt-Report.predictedTime;
            attackDrop = Mathf.Clamp(descent*delay,-.035f,.1f);
            attackAim = new Vector3(
                Mathf.Clamp(side + (leftReach ? .201f : -.201f), -.66f, .66f),
                Mathf.Clamp(relative.y + 4.905f*drift*drift - 1.42f, .24f, .75f),
                Mathf.Clamp(ahead - .056f, Easy ? -.125f : -.04f, .71f));
        }

        private void NetPose()
        {
            Body.ResetStrikeSocket();
            if (planAttack && !Player.Grounded) PlanAttack();
            if (netRole == NetRole.Setter) SettingPose();
            else AttackOrBlockPose();
            if (netRole == NetRole.Blocker || netRole == NetRole.Setter && settingForm != SettingForm.Platform)
                Body.OverheadExtension(netRole == NetRole.Setter && Report.passed);
            Body.StabiliseNetArms(Clock);
            if (IsAttack)
            {
                float raised = !Player.Grounded ? Ease(Clock-Report.jumpTime,0,.12f) :
                    Report.jumpLanded ? Ease(Clock-Report.jumpLandingTime,.17f,.03f) : 0;
                float through = swingStart<0 ? Clock-Report.predictedTime-AttackLead : Clock-swingStart-AttackLead;
                Body.ClearGuideArm(strikingLeft,raised,through);
            }
        }

        private void AttackOrBlockPose()
        {
            float age = Clock - swingStart;
            if (IsAttack)
            {
                float guideLag=0;
                float catchup = Mathf.Max(0,Report.clickTime-swingStart-.036f);
                if (swingStart>=0 && catchup>0)
                {
                    // On a late spike the arms are already moving. Take up
                    // more of the lag during the draw, before the guide arm
                    // folds and the striking elbow opens together. Both
                    // curves return to the same stroke and speed at 62 ms.
                    float u = Mathf.InverseLerp(0,.062f,Clock-Report.clickTime);
                    float delayed=Ease(catchup,.024f,.056f);
                    float late = stretch || isRightAction ? 0 : delayed;
                    float lag = (1-u)*(1-u)*(1+(2-late)*u);
                    age -= catchup*lag;
                    // Only the hitting hand has to make up the entire
                    // delay before contact. The opposite elbow can keep
                    // folding into the first part of the follow-through.
                    float remaining=1-Ease(Clock-Report.clickTime,0,.202f);
                    // The free arm needs the same recovery time on a tip
                    // or a long reach, even with a slower striking hand.
                    guideLag=delayed*catchup*(remaining-lag);
                }
                ApproachPose(swingStart < 0 ? -1 : age,guideLag);
            }
            if (netRole == NetRole.Blocker)
            {
                float height = Player.Feet.y/Mathf.Max(.01f,Player.LastRise);
                // A held block stays fully extended on descent even when
                // the ball misses the hands. Unload once both feet land.
                bool returning = Report.passed && Report.jumpTime <= Report.contactTime;
                float extend = returning ? Mathf.SmoothStep(1,0,blockRecovery/.14f) :
                    Report.jumpLanded ? Mathf.SmoothStep(1,0,(Clock-Report.jumpLandingTime)/.14f) :
                    !Player.Grounded && Player.Velocity.y<0 ? 1 :
                    Mathf.SmoothStep(0,1,Mathf.InverseLerp(.05f,.87f,height));
                handWeight = Mathf.SmoothStep(0,1,blockLift)*extend;
                twoHands = true;
                float offset = Report.mouseAdjustment.x * 0.18f;
                // Let the jump carry the open guard above the brow. The
                // button still owns the final extension and forward press.
                // On a second jump without a live ball keep a lower guard.
                float ready = Mathf.Max(handWeight,Mathf.SmoothStep(0,1,blockReady));
                float guard = Report.passed && !returning ? .36f : .68f;
                float carry=guard*Mathf.SmoothStep(0,1,height/.83f)*(1-handWeight);
                float load=returning ? ContactPulse() : 0;
                Body.BlockPose(ready,handWeight,blockLean,offset,carry,load,leftReach);
                return;
            }

            if (powerStroke.Active)
            {
                Body.FinishPower(powerStroke,Clock-Report.contactTime);
                return;
            }
            bool tip = stretch || isRightAction;
            float through = age - AttackLead;
            // An extended safety ball is pushed rather than whipped. Start
            // opening the elbow earlier, keeping the same full-reach time.
            float recover = Mathf.SmoothStep(1,0,(through-.09f)/.18f);
            handWeight = Mathf.SmoothStep(0,1,(age-.072f)/.083f)*recover;
            float armWeight = tip ? Mathf.SmoothStep(0,1,(age-.020f)/.151f)*recover : handWeight;
            if (armWeight <= 0) return;
            // Zero is a point inside the swing, never the end of a blend.
            // On a miss this same arc carries on without waiting for a ball.
            // Meet the back of the descending ball with an open palm. Rolling
            // the arm over too soon makes the fingertips graze its underside.
            // The lag is part of the stroke, independent of the click window.
            float angle = tip ? through*3.2f : (through-.016f)*11.6f;
            if (!tip)
            {
                // The forearm trails the elbow, then overtakes it at impact.
                // A bounded phase shift preserves the nominal hitting point,
                // including when the ball misses and the arm carries on.
                float u = through/.046f;
                angle += 5.9f*through*Mathf.Exp(-u*u);
            }
            else if (stretch)
            {
                float lift = through+2*Dt;
                angle -= 4.75f*lift*Mathf.SmoothStep(1,0,(lift-.038f)/.162f);
            }
            // A descending ball reaches the heel of the hand first on a
            // late swing. Carry the whole arm down with it while extending.
            var target = attackAim;
            // Get the pads behind a falling free ball. Approach an
            // awkward reach with an open hand under the centre instead
            // of grazing the inside of the middle fingertip.
            if(tip)
            {
                float open=Mathf.SmoothStep(0,1,(through+.149f)/.094f)*
                    Mathf.SmoothStep(1,0,(through-.012f)/.176f);
                target.x+=(leftReach ? -1 : 1)*open*(stretch ? .051f : .031f);
                target.z-=open*(stretch ? .022f : .009f);
            }
            if (!tip) target.y -= .026f*Mathf.SmoothStep(0,1,(attackDrop-.014f)/.069f);
            Vector3 aim = Quaternion.AngleAxis(angle * Mathf.Rad2Deg,Vector3.right) * target;
            float pulse = Mathf.SmoothStep(0,1,(through+(tip ? .03f : .041f))/.10f);
            Body.AttackReach(leftReach,armWeight,aim,tip,pulse,attackAim,attackDrop);
        }

        // Intersect the moving ball and moving palm in their relative frame.
        private float PalmTime(Vector3 start, Vector3 before, Vector3 after, float palmRadius = .066f)
        {
            Vector3 a = start - before, d = Ball.SweepEnd - after - a;
            float along = Vector3.Dot(a, d);
            float sq = Mathf.Max(1e-10f, d.sqrMagnitude);
            float radius = VolleyBall.Radius + palmRadius;
            float gap = (a + d * Mathf.Clamp01(-along / sq)).magnitude - radius;
            Report.closestArmGap = Mathf.Min(Report.closestArmGap, Mathf.Max(0, gap));
            if (gap > 0) return float.PositiveInfinity;
            float c = a.sqrMagnitude - radius * radius;
            return c <= 0 ? 0 : Mathf.Clamp01((-along - Mathf.Sqrt(Mathf.Max(0, along * along - sq * c))) / sq);
        }

        private void NetContact(Vector3 start, ArmPose now)
        {
            if (netRole == NetRole.Setter) { SettingContact(start, now); return; }
            // A resting hand, recovering swing or off arm still occupies space.
            bool returning=IsAttack && Clock-swingStart > AttackLead + (isRightAction || stretch ? .096f : .063f);
            if (!FirstSurface(start,now,out var hit,out var p,
                strikingPalm:IsAttack && !returning && handWeight>=.5f)) return;
            if (returning || handWeight<.5f || hit.body || hit.probe>=HandSurface.Wrist ||
                (!twoHands && hit.left!=leftReach))
            {
                Deflect(p,hit,now);
                return;
            }
            var r = Report;
            Record(p, hit, twoHands ? "双手" : hit.left ? "左手" : "右手");
            Vector3 outgoing, spin = Vector3.zero;
            float trim = r.mouseAdjustment.x;
            if (netRole == NetRole.Blocker)
            {
                leftReach=hit.left;
                outgoing = BlockRebound(now,hit,p,ref spin);
                r.action = "拦网";
            }
            else
            {
                var contact=p-Player.Feet;
                bool forced = stretch || p.y < 2.54f || Easy &&
                    AwkwardAttack(Vector3.Dot(contact,Player.Forward),Vector3.Dot(contact,Player.Right));
                bool soft = forced || isRightAction;
                r.action = forced ? "处理球" : soft ? "吊球" : "扣球";
                // Shorten the correction on a full swing. A touch shot can
                // still be placed with the larger wrist-led turn.
                Vector3 direction = Quaternion.Euler(0, (soft ? 32 : 16) * trim, 0) * Player.Forward;
                float depth = Mathf.Clamp(Vector3.Dot(p - Player.Feet, Player.Forward) - 0.32f, -0.35f, 0.35f);
                float angle = Mathf.Abs(direction.x);
                float drive = 7.2f + 1.5f * Mathf.Clamp01(angle / 0.52f) -
                    1.7f * Mathf.InverseLerp(0.55f, 0.82f, angle);
                float range = soft ? 2.9f : drive - depth * 4.8f;
                Vector3 goal = p + direction * range;
                goal.y = VolleyBall.Radius;
                // A stretched save needs air under it even when the hitter
                // reaches above the tape. Keep the same intended landing.
                float seconds = forced ? 1.15f : soft ? .88f : .49f;
                // Off-net hits need a flatter launch and more flight time to clear the tape.
                if (p.z < -1.65f)
                {
                    float extra = -p.z - 1.65f;
                    goal += direction * (extra * 2f);
                    seconds += extra * 0.31f;
                }
                outgoing = Easy && forced && direction.z>.25f ? SafetyArc(p,goal,seconds,Player.Velocity) :
                    VolleyBall.Aim(p, goal, seconds, true) + Player.Velocity * 0.10f;
                if (!soft)
                {
                    spin = Vector3.Cross(Vector3.up, direction.normalized) * 65f;
                    outgoing = SeparateSpike(hit,p,goal,direction,outgoing,spin);
                    outgoing.y += OffNetLift(p,outgoing,spin);
                    powerStroke = Body.CapturePower(leftReach,false,Player.Velocity.z);
                }
                else spin=FingerRoll(now,hit,p,outgoing);
                LimitStroke(r,ref outgoing,ref spin);
                // TrainingTrial.LockView ends this at the first bounce.
                followThroughUntil = float.PositiveInfinity;
            }
            r.passed = true;
            r.result = r.action;
            r.outgoing = outgoing;
            DidPass = true;
            Ball.Strike(p, outgoing, spin);
            Ball.ContinueStrike(r.contactTailSeconds);
        }

        // Trade horizontal pace for tape clearance on a compromised touch.
        // This only chooses a requested impulse. LimitStroke still enforces
        // the available energy and separation from the moving hand.
        private static Vector3 SafetyArc(Vector3 point,Vector3 goal,float seconds,Vector3 velocity)
        {
            goal.x=Mathf.Clamp(goal.x,-4.1f,4.1f);
            goal.z=Mathf.Clamp(goal.z,1.25f,7.8f);
            Vector3 launch;
            do
            {
                launch=VolleyBall.Aim(point,goal,seconds,true)+.10f*velocity;
                float b=Mathf.Max(0,-point.z-.065f)/Mathf.Max(.01f,launch.z);
                const double k=VolleyBall.Drag;
                if (b*k>=1 || seconds>=1.62f) break;
                double c=(-Math.Log(1-k*b)/k-b)/k;
                if (point.y+b*launch.y-9.81*c>=2.43f+VolleyBall.Radius+.08f) break;
                seconds+=.05f;
            } while (true);
            return launch;
        }

        // A long intended flight can prescribe a ball slower than the
        // attacking fingers, especially off the net. Retain the player's
        // direction and solve the depth again at a separating speed.
        private Vector3 SeparateSpike(SkinHit hit,Vector3 p,Vector3 goal,Vector3 direction,
            Vector3 outgoing,Vector3 spin)
        {
            var normal = (p-hit.centre).normalized;
            float closing = Mathf.Max(0,Vector3.Dot(hit.velocity-Report.incoming,normal));
            // The palm can be travelling down while the intended ball is
            // almost level. Forward speed alone then leaves the hand still
            // closing on the departing ball. Keep the requested heading and
            // allow a small rebound along the actual contact normal.
            float along = Vector3.Dot(outgoing,direction);
            float normalSpeed = Vector3.Dot(outgoing-hit.velocity,normal);
            float projection = Vector3.Dot(direction,normal);
            float gain = Vector3.Dot(hit.velocity,direction)+.16f*closing-along;
            float headOn = Mathf.SmoothStep(0,1,(projection-.3f)/.35f);
            gain = Mathf.Max(gain,headOn*(.04f*closing-normalSpeed)/Mathf.Max(.3f,projection));
            float drive = Mathf.Min(22,along+gain);
            gain = drive-along;
            if (gain<=0) return outgoing;
            var carry = .10f*Player.Velocity;
            float travel = Vector3.Dot(goal-p,direction);
            float b = travel/Mathf.Max(.1f,drive-Vector3.Dot(carry,direction));
            const double drag = VolleyBall.Drag;
            if (b<=0 || b*drag>=1) return outgoing;
            double seconds = -Math.Log(1-b*drag)/drag;
            float c = (float)((seconds-b)/drag);
            // The back-row hit needs a flatter line over the tape. Account
            // for the extra downward acceleration from the spin in flight.
            float offNet = Mathf.SmoothStep(0,1,(-p.z-1.65f)/.8f);
            float down = .004f*spin.magnitude*drive*.86f*offNet*Mathf.SmoothStep(0,1,gain/2.3f);
            outgoing += direction*gain;
            outgoing.y = (goal.y-p.y+(9.81f+down)*c)/b+carry.y;
            return outgoing;
        }

        // A hard off-net shot loses height to topspin before reaching the tape.
        // Estimate the short outbound segment once, while choosing the launch
        // angle. Low contacts and very steep shots can still catch the net.
        private static float OffNetLift(Vector3 p,Vector3 outgoing,Vector3 spin)
        {
            if (p.z >= -1.65f || p.y <= 2.68f || outgoing.z <= 0) return 0;
            float b = -p.z/outgoing.z;
            if (b > .5f) return 0;
            const double drag = VolleyBall.Drag;
            double seconds = -Math.Log(1-b*drag)/drag;
            float c = (float)((seconds-b)/drag);
            float acceleration = -9.81f + .004f*Vector3.Cross(spin,outgoing).y;
            float predicted = p.y + b*outgoing.y + c*acceleration;
            float margin = 2.43f + VolleyBall.Radius + .11f;
            float reach = Ease(p.y,2.68f,2.90f)*Ease(-p.z,1.65f,2.35f);
            // Leave some of the original swing angle intact instead of
            // directing different shots through exactly the same height.
            return reach*Mathf.Clamp(.84f*(margin-predicted)/b,0,1.25f);
        }

        internal string NetHint()
        {
            if (Drill==Drill.BackAttack && Report.jumps>0 && attackSupportZ>=-3f)
                return "后排起跳踩线 · 试着早一步收步起跳";
            if (Report.contacted)
            {
                if (!Report.passed) return Report.result;
                if (Ball.NetHits > 0) return Report.action + " · 触网";
                if (Ball.Landed)
                {
                    var p = Ball.FirstLanding;
                    if (netRole == NetRole.Setter && NetTarget != 7)
                        return NetTarget == 1 || NetTarget == 6
                            ? $"{NetTarget}号位 · {Report.action} · 落地距网 {Mathf.Abs(p.z):F2} m"
                            : $"{NetTarget}号位 · {Report.action} · 最高 {Report.passApex:F2} m";
                    return Report.action + (Mathf.Abs(p.x) > 4.5f || Mathf.Abs(p.z) > 9 ? " · 界外" :
                        p.z > 0 ? " · 对面落地" : " · 己方落地");
                }
                return $"{Report.action} · 触球高 {Report.contactPoint.y:F2} m";
            }
            if (Ball.Landed) return "未碰到球 · R 重试";
            if (netRole == NetRole.Setter) return SettingHint();
            bool block = netRole == NetRole.Blocker;
            if (Easy && IsAttack)
                return Player.Grounded && Report.jumps==0 ?
                    "Shift + W 助跑 · 点空格起跳 · 空中左扣右吊" : "空中左键扣球 · 右键轻吊";
            if (block && Player.Pushing) return "蹬地起跳 · 按住左键封网";
            if (Easy && block)
                return Drill==Drill.MoveBlock ? "D 向右并步 · 左键架臂 · 按空格起跳封网" :
                    "按住左键架臂 · 按空格起跳封网";
            if (Drill == Drill.MoveBlock && Player.Feet.x < 1.3f && Remaining > 0.82f)
                return "先按 D 向右并步约半秒，松开制动";
            if (Player.Grounded && Report.jumps == 0)
            {
                if (IsAttack && plantTicks > 0) return "最后一步下沉 · 准备挥臂";
                if (Remaining < 0.08f) return "起跳偏晚 · R 重试";
                if (IsAttack)
                {
                    if (Remaining > 1.58f) return "球一抛出，准备按住 Shift + W 助跑";
                    if (Remaining > 0.83f) return "按住 Shift + W · 左、右、左三步上步";
                    if (Remaining <= .54f) return "按空格全力起跳 · 空中左扣右吊";
                    return "最后一步制动 · 准备按空格";
                }
                if (Remaining <= 0.45f) return "现在按空格起跳！";
                if (Remaining < 0.97f) return "按住左键架臂 · 准备起跳";
                return block ? "准备起跳封网" : "准备起跳 · 先看球";
            }
            if (block) return "按住左键架臂 · 随起跳伸手";
            if (Remaining > 0.32f) return "准备挥臂";
            if (Drill == Drill.Tip) return "点右键轻吊";
            return "现在出手 · 左扣右吊";
        }

        // n is the remaining number of 120 Hz ticks to the nominal hit.
        internal static MotionInput AttackExample(int n, bool tip, bool easy)
        {
            bool run = n <= 172 && n >= 48;
            bool click = n == (easy ? 30 : 20);
            return new MotionInput {
                Move = run ? Vector2.up : Vector2.zero, Sprint = run,
                JumpDown = n == 75, JumpUp = n == 48,
                Pass = click && !tip, RightClick = click && tip
            };
        }

        public static void VerifyNet(TrainingTrial t)
        {
            VerifyApproach(t);
            VerifyAttackPress(t);
            VerifySafetyArc(t);
            VerifyAttackAndBlock(t);
            VerifySwingTiming(t);
            VerifyAttackDrive(t);
            VerifyEmptyJump(t);
            foreach (bool easy in new[] { false, true })
            foreach (var drill in new[] { Drill.Spike, Drill.Tip, Drill.Small, Drill.Cross, Drill.Line,
                Drill.Forced, Drill.BackAttack, Drill.Block, Drill.MoveBlock })
            {
                t.Begin(drill, easy, 0.2f);
                bool block = drill == Drill.Block || drill == Drill.MoveBlock;
                bool jump = block || t.netRole == NetRole.Hitter;
                bool alternate = drill == Drill.Tip;
                int due = Mathf.RoundToInt((t.Report.predictedTime + 0.2f) / Dt);
                int lead = easy ? 30 : 20;
                float priorSweep = 0;
                for (int i = 0; i < 780 && !t.Ball.Landed; i++)
                {
                    int n = due - i;
                    float handX = t.last.r1.x;
                    t.Tick(t.IsAttack ? AttackExample(n, alternate, easy) : new MotionInput {
                        Move = drill == Drill.MoveBlock && i < 59 ? Vector2.right : Vector2.zero,
                        JumpDown = jump && n == 84, JumpUp = jump && n == NetRelease,
                        Pass = n == lead && !alternate, RightClick = n == lead && alternate,
                        Held = block && n <= lead
                    });
                    if (t.IsAttack && t.Report.passed && t.LockView == t.Ball.Landed)
                        throw new InvalidOperationException($"Lost attack follow {drill} at {t.Clock:F3}");
                    if (t.IsAttack)
                    {
                        var guide=t.strikingLeft ? t.last.right : t.last.left;
                        for (int j=0;j<guide.centres.Length;j++)
                        {
                            Vector3 p=guide.centres[j];
                            float radius=HandSurface.radii[j];
                            if (p.y+radius<1.43f || p.y-radius>2.43f || Mathf.Abs(p.x)>4.8f) continue;
                            float band=p.y+radius>2.36f ? .011f : p.y-radius<1.48f ? .009f : 0;
                            if (p.z+radius+band>=0)
                                throw new InvalidOperationException($"Guide arm reached the net {drill}/{easy} t={i} probe={j} p={p:F4}");
                        }
                    }
                    if (drill == Drill.Line && t.Report.passed)
                    {
                        float after = t.Clock-t.Report.contactTime;
                        float sweep = (t.last.r1.x-handX)/Dt;
                        if (after>Dt && after<.13f && Mathf.Abs(sweep-priorSweep)>3.5f)
                            throw new InvalidOperationException($"Line hit swept sideways in {t.Report.mode} at {after:F3}: {priorSweep:F1} to {sweep:F1}");
                        priorSweep = sweep;
                    }
                    if (t.Report.passed) t.CheckPowerFinish(t.Report.action == "扣球");
                }
                var r = t.Report;
                if (!r.passed || !r.landed || r.outgoing.sqrMagnitude < 0.1f ||
                    r.landingCenter.z <= 0 || r.landingCenter.z > 9 ||
                    Mathf.Abs(r.landingCenter.x) > 4.5f ||
                    (drill == Drill.Spike && r.action != "扣球") ||
                    (drill == Drill.Tip && r.action != "吊球") ||
                    (drill == Drill.BackAttack && (r.takeoffFeet.z >= -3 ||
                        float.IsNegativeInfinity(t.attackSupportZ) || t.attackSupportZ >= -3.01f ||
                        r.playerAtTouch.z - r.takeoffFeet.z < .05f || r.action != "扣球")) ||
                    (drill == Drill.Forced && (r.action != "处理球" ||
                        r.landingTime-r.contactTime < 1.04f || r.passApex < r.contactPoint.y+.24f)))
                    throw new InvalidOperationException($"Net {drill}/{r.mode}: action={r.action} t={r.contactTime:F3} " +
                        $"feet={r.playerAtTouch} gap={r.closestArmGap:F4} incoming={r.incoming} " +
                        $"outgoing={r.outgoing} point={r.contactPoint} landing={r.landingCenter}");
            }
        }

        private static void VerifySafetyArc(TrainingTrial t)
        {
            // A deep under-run and a long reach share the open-hand
            // fallback. The normal hitting lane must still use a full swing.
            if (!AwkwardAttack(-.05f,.20f) || !AwkwardAttack(.56f,.20f) ||
                !AwkwardAttack(.38f,.50f) || AwkwardAttack(.38f,.20f))
                throw new InvalidOperationException("Attack reach classification");
            var start=new Vector3(-1f,2.32f,-.28f);
            var target=new Vector3(-1f,VolleyBall.Radius,2.62f);
            var launch=SafetyArc(start,target,1.15f,Vector3.zero);
            var flat=VolleyBall.Aim(start,target,1.15f,true);
            var flight=new VolleyBall();
            flight.Launch(start,launch,Vector3.zero,true);
            for (int tick=0;tick<250 && !flight.Landed;tick++) flight.Step(Dt);
            if (launch.z>=flat.z || launch.y<=flat.y || !flight.Landed ||
                flight.NetHits!=0 || Vector3.Distance(flight.FirstLanding,target)>.05f)
                throw new InvalidOperationException($"Safety arc {launch:F3} landed={flight.FirstLanding:F3}");

            // A simulated player already at the end of the approach can
            // take a short step before take-off. The same tap from the
            // original start still swings through empty air.
            foreach (bool near in new[] {false,true})
            {
                t.Begin(Drill.Spike,true,0);
                if (near)
                {
                    t.Player.Feet=t.netFeedPoint-.20f*t.Player.Right-.835f*t.Player.Forward;
                    t.Player.Feet.y=0;
                    t.ResetGait(true);
                    t.UpdateView();
                }
                var feet=t.Player.Feet;
                for (int n=t.AttackTicksLeft;n>=-70 && !t.Report.contacted;n--)
                    t.Tick(new MotionInput {JumpDown=n==98,JumpUp=n==96,Pass=n==30});
                float travel=Vector3.Distance(feet,t.Report.takeoffFeet);
                if (t.Report.jumps!=1 || t.Report.presses!=1 ||
                    (near ? travel<.18f || travel>.48f : travel>.001f || t.Report.contacted))
                    throw new InvalidOperationException($"Attack step near={near} travel={travel:F3} {t.Report.action}");
            }
        }

        private static void VerifyAttackPress(TrainingTrial t)
        {
            // The hidden input buffer still accepts the same reactions.
            // No timing instruction should appear at either boundary.
            foreach (int ms in new[] { 0,180,250,350 })
            foreach (Drill drill in new[] { Drill.Spike,Drill.BackAttack })
            {
                t.Begin(drill,true,0);
                int delay = Mathf.RoundToInt(ms*.001f/Dt);
                string hint=t.NetHint();
                for (int n=t.AttackTicksLeft;n>=-40 && !t.Report.contacted;n--)
                {
                    int age = AttackBufferTicks-n-delay;
                    if (n>=AttackPlantTicks && t.NetHint()!=hint)
                        throw new InvalidOperationException($"Attack timing hint {drill}/{ms} at {n}");
                    var input=AttackExample(n,false,true);
                    input.JumpDown=age==0;
                    input.JumpUp=ms!=250 && age==(ms==0 ? 0 : 2);
                    if (age>2 && ms!=250) t.ClearLostPress();
                    t.Tick(input);
                }
                var r=t.Report;
                Debug.Log($"Attack buffer {drill} delay={ms}ms jump={r.jumpTime:F3} {r.action}");
                if (r.jumps!=1 || r.presses!=1 || !r.passed ||
                    r.action!="扣球" || r.passiveTouches!=0 || r.jumpHeight<.80f ||
                    Mathf.Abs(r.predictedTime-r.jumpTime-(AttackPlantTicks-PlantTicks-1)*Dt)>.001f)
                    throw new InvalidOperationException($"Easy attack timing {drill}/{ms}: {r.result}");
            }
            foreach (bool easy in new[] {true,false})
            {
                t.Begin(Drill.Spike,easy,0);
                for (int n=t.AttackTicksLeft;n>=-25;n--)
                {
                    var input=AttackExample(n,false,easy);
                    input.JumpUp=input.Pass=false;
                    t.Tick(input);
                }
                if (t.Report.passed || t.Report.presses!=0 || t.Report.jumps!=(easy ? 1 : 0))
                    throw new InvalidOperationException($"Uncommanded swing or jump {easy}");
            }
        }

        private static void VerifyEmptyJump(TrainingTrial t)
        {
            t.Begin(Drill.Spike,false,.2f);
            int due=Mathf.RoundToInt((t.Report.predictedTime+.2f)/Dt);
            var chest=t.Body.Root.Find("Raglan jersey");
            var left=t.Body.Root.Find("Left upper arm");
            var right=t.Body.Root.Find("Right upper arm");
            int samples=0;
            for (int i=0;i<due+300;i++)
            {
                int after=i-due;
                var input=after<120 ? AttackExample(-after,false,false) :
                    new MotionInput { JumpDown=after==155,JumpUp=after==177 };
                t.Tick(input);
                if (t.Report.jumps<2 || t.Player.Feet.y<.25f) continue;
                samples++;
                var l=chest.InverseTransformPoint(left.position)-new Vector3(-.201f,.483f,0);
                var r=chest.InverseTransformPoint(right.position)-new Vector3(.201f,.483f,0);
                if (Mathf.Max(l.magnitude,r.magnitude)>.072f)
                    throw new InvalidOperationException($"Empty jump shoulder drift at tick {i}: L={l:F3}, R={r:F3}");
            }
            if (!t.Report.passed || !t.Ball.Landed || samples<12)
                throw new InvalidOperationException($"Missing post-spike empty jump: jumps={t.Report.jumps}, samples={samples}");
        }

        private static void VerifyAttackDrive(TrainingTrial t)
        {
            var low = new Vector3(0,2.63f,-2.7f);
            var drive = new Vector3(0,-1.9f,17.4f);
            var spin = Vector3.right*65;
            float lift = OffNetLift(new Vector3(0,2.95f,-2.7f),drive,spin);
            if (lift<.85f || lift>1.25f || OffNetLift(low,drive,spin)!=0 ||
                OffNetLift(new Vector3(0,2.95f,-2.7f),Vector3.forward*16,spin)!=0)
                throw new InvalidOperationException($"Unexpected off-net spike lift {lift:F3}");

            // Feed both horizontal gestures into the real post-lock input
            // path. Easy uses the facing line. Pro must keep the requested
            // direction even when flight time changes to clear the fingers.
            foreach (bool easy in new[] { true,false })
            foreach (int side in new[] { -1,1 })
            {
                t.Begin(Drill.BackAttack,easy,0);
                float fastest = 0;
                for (int n=Mathf.RoundToInt(t.Report.predictedTime/Dt); n>=-100 && !t.Ball.Landed; n--)
                {
                    var input = AttackExample(n,false,easy);
                    if (n==8) input.Mouse = new Vector2(side*46.25f,0);
                    var previous = t.last.r1;
                    var previousHand = t.last.right.centres;
                    t.Tick(input);
                    var report = t.Report;
                    if (n>8) continue;
                    float speed = (t.last.r1-previous).magnitude/Dt;
                    if (!report.passed)
                    {
                        fastest = Mathf.Max(fastest,speed);
                        continue;
                    }
                    float since = t.Clock-report.contactTime;
                    if (since < .5f*Dt && speed<.8f*fastest)
                        throw new InvalidOperationException($"Slow spike through contact {speed:F2} vs {fastest:F2}");
                    if (since>.05f) continue;
                    float firstGap = float.PositiveInfinity, separation = 0;
                    for (int k=0;k<HandSurface.Wrist;k++)
                    {
                        var now = t.last.right.centres[k];
                        float distance = Vector3.Distance(now,t.Ball.Position);
                        float depth = VolleyBall.Radius+HandSurface.radii[k]-distance;
                        if (depth>.012f)
                            throw new InvalidOperationException($"Spike overran ball by {depth:F3} at +{since:F3}");
                        if (since>=.5f*Dt) continue;
                        var at = Vector3.Lerp(now,previousHand[k],report.contactTailSeconds/Dt);
                        var delta = report.contactPoint-at;
                        float gap = delta.magnitude-HandSurface.radii[k];
                        if (gap>=firstGap) continue;
                        firstGap = gap;
                        separation = Vector3.Dot(report.outgoing-(now-previousHand[k])/Dt,delta.normalized);
                    }
                    if (separation<0)
                        throw new InvalidOperationException($"Ball closing after {report.mode} spike: {separation:F2} m/s");
                }
                var r = t.Report;
                var target = Quaternion.Euler(0,r.facingAtTouch+(easy ? 0 : side*4),0)*Vector3.forward;
                var shot = Vector3.ProjectOnPlane(r.outgoing-.1f*r.moveAtTouch,Vector3.up);
                if (r.action!="扣球" || !r.landed || r.netHits!=0 || r.landingCenter.z<0 ||
                    r.landingCenter.z>9 || Mathf.Abs(r.landingCenter.x)>4.5f || Vector3.Angle(target,shot)>.2f)
                    throw new InvalidOperationException($"Spike line {r.mode}/{side} heading={target:F3} " +
                        $"velocity={shot:F3} landing={r.landingCenter:F3} nets={r.netHits}");
            }
        }

        private static void VerifyAttackAndBlock(TrainingTrial t)
        {
            t.Begin(Drill.BackAttack,false,0);
            for (int i=0; i<390 && !t.Ball.Landed; i++) t.Tick(default);
            float z = t.Ball.FirstLanding.z;
            if (!t.Ball.Landed || z < -3 || z > -2.5f)
                throw new InvalidOperationException($"Unplayed back-row set landed at {z:F3}");

            // A stationary player's root can be behind the attack line while
            // the supported forefoot still touches it. Exercise that fault
            // through a real take-off. The line must not push the player away.
            t.Begin(Drill.BackAttack,false,0);
            t.Player.Feet = new Vector3(0,0,-3.10f);
            t.ResetGait(true);
            t.UpdateView();
            for (int i=0; i<42 && t.Player.Grounded; i++)
                t.Tick(new MotionInput { JumpDown=i==9, JumpUp=i==20 });
            if (t.Player.Grounded || Mathf.Abs(t.Report.takeoffFeet.z+3.10f)>.001f ||
                t.attackSupportZ < -3 || !t.NetHint().Contains("踩线"))
                throw new InvalidOperationException($"Back-row toe on line: support={t.attackSupportZ:F4} root={t.Report.takeoffFeet.z:F4}");

            // Even a one-frame tap plants and dips before the full attack jump.
            t.Begin(Drill.Spike,false,0);
            float release = 0;
            var palm = t.Body.Root.Find("Right hand");
            var forearm = t.Body.Root.Find("Right forearm");
            var shoulder = t.Body.Root.Find("Right upper arm");
            var shoe = t.Body.Root.Find("Court shoe");
            var belt = t.Body.Root.Find("Shorts");
            float extension = 0;
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -65; n--)
            {
                var input = AttackExample(n,false,false);
                input.JumpDown = input.JumpUp;
                Vector3 priorPalm = t.last.r1;
                Quaternion hand = palm.localRotation, fore = forearm.localRotation;
                t.Tick(input);
                if (n == 48) release = t.Clock;
                if (n == 43 && (!t.Player.Grounded || t.Player.Crouch < .05f))
                    throw new InvalidOperationException("Attack left the floor without a plant");
                if (n>=30 && n<=88)
                {
                    float fold = Vector3.Angle(palm.forward,palm.position-forearm.position);
                    if (fold>58)
                        throw new InvalidOperationException($"Reversed hand during approach n={n}: {fold:F1}");
                }
                if (n == 10 && (forearm.localPosition.z-palm.localPosition.z < .10f ||
                                forearm.localPosition.y-shoulder.localPosition.y < .12f ||
                                shoe.localPosition.z > -.25f))
                    throw new InvalidOperationException("Spike lost elbow lead or heel recovery");
                if (n == -13 && shoe.localPosition.z < .06f)
                    throw new InvalidOperationException("Spike did not swing the legs forward");
                // Measure the advancing ankle relative to the hips. The
                // leg should open, not tuck again, as the wrist rolls over.
                if (n <= 9 && n >= -10)
                {
                    float length = (shoe.localPosition+Vector3.up*.097f-belt.localPosition).magnitude;
                    if (length < extension-.002f)
                        throw new InvalidOperationException($"Spike second knee tuck at {n}: {extension:F3} -> {length:F3}");
                    extension = length;
                }
                if (t.Report.passed && t.Clock-t.Report.contactTime < .5f*Dt)
                {
                    // The hand has already advanced beyond the hit when
                    // this frame ends. Compare the two centres at impact.
                    var gap = t.Report.contactPoint-Vector3.Lerp(t.last.r1,priorPalm,t.Report.contactTailSeconds/Dt);
                    float ahead = Vector3.Dot(gap,t.Player.Forward);
                    Debug.Log($"Spike palm contact: ball above={gap.y:F3} ahead={ahead:F3}");
                    if (gap.y > .12f || ahead < .032f)
                        throw new InvalidOperationException($"Spike hit under ball: {gap:F3}");
                }
                float wristTurn = Quaternion.Angle(hand,palm.localRotation);
                float armTurn = Quaternion.Angle(fore,forearm.localRotation);
                if (wristTurn > 12.1f || armTurn > 80)
                    throw new InvalidOperationException($"Attack n={n} turned palm={wristTurn:F1} forearm={armTurn:F1}");
                if (n == 17)
                {
                    var point = palm.position;
                    t.UpdateView();
                    if ((point-palm.position).sqrMagnitude > 1e-8f)
                        throw new InvalidOperationException("View refresh moved the attacking hand");
                }
            }
            var r = t.Report;
            if (Mathf.Abs(r.jumpTime-release-PlantTicks*Dt) > .001f || r.jumpHeight < .8f || r.action != "扣球")
                throw new InvalidOperationException($"Tap spike delay={r.jumpTime-release:F3} rise={r.jumpHeight:F2} action={r.action}");

            // ATK-006 #210: a later run, release 433 ms ahead and click
            // 242 ms ahead. The follow-through must not pull down too soon.
            t.Begin(Drill.Cross,false,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -20; n--)
                t.Tick(new MotionInput {
                    Move = n <= 145 && n >= 56 ? Vector2.up : Vector2.zero,
                    Sprint = n <= 141 && n >= 57, JumpDown = n == 102,
                    JumpUp = n == 52, Pass = n == 29
                });
            if (t.Report.action != "扣球")
                throw new InvalidOperationException($"Early swing gap={t.Report.closestArmGap:F3} height={t.Report.jumpHeight:F2}");

            // A short press still gives a full block jump.
            // Keep both hands up before take-off, after the touch and on return.
            t.Begin(Drill.Block,false,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -66; n--)
            {
                t.Tick(new MotionInput { Held = true, JumpDown = n==41, JumpUp = n==39 });
                float height = palm.position.y;
                if (((n == 65 || n == -66) && (height < 1.38f || height > 1.90f)) ||
                    (n == 0 && height < 2.53f) || (n == -8 && height < 2.43f))
                    throw new InvalidOperationException($"Short block at n={n} wrist height={height:F3}");
            }
            if (!t.Report.passed || t.Report.action != "拦网" ||
                Mathf.Abs(t.Report.jumpHeight-t.profile.standingRise)>.001f)
                throw new InvalidOperationException($"Short block gap={t.Report.closestArmGap:F3}");

            // BLK-001 #39: no button in the ready stance, release immediately
            // on contact. The wrists used to drop 81 cm in the next 100 ms.
            t.Begin(Drill.Block,true,0);
            for (int n = Mathf.RoundToInt(t.Report.predictedTime/Dt); n >= -85; n--)
            {
                t.Tick(new MotionInput { Held = n<=14 && !t.Report.passed, Pass = n==14,
                    JumpDown = n==121, JumpUp = n==46 });
                if (n == 135 && palm.localPosition.y < 1.38f)
                    throw new InvalidOperationException("Blocker did not prepare with raised hands");
                if (t.Report.passed && !t.Player.Grounded && palm.localPosition.y < 1.86f)
                    throw new InvalidOperationException("Blocker folded the arms before landing");
            }
            if (!t.Report.passed || palm.localPosition.y > 1.38f)
                throw new InvalidOperationException("Expected a block followed by a relaxed landing");

            // BLK-001 #21: after a successful block, a second jump without
            // holding the button used to move each wrist 50 cm in one tick.
            float peakWrist = 0, peakElbow = 0;
            for (int i=0;i<112;i++)
            {
                var wrist = palm.localPosition;
                var elbow = forearm.localPosition;
                t.Tick(new MotionInput { JumpDown=i==0, JumpUp=i==14 });
                peakWrist = Mathf.Max(peakWrist,Vector3.Distance(wrist,palm.localPosition));
                peakElbow = Mathf.Max(peakElbow,Vector3.Distance(elbow,forearm.localPosition));
                if (i==45 && (t.Player.Grounded || palm.localPosition.y < 1.38f || palm.localPosition.y>1.86f))
                    throw new InvalidOperationException($"Second jump lost its ready guard {palm.localPosition:F3}");
            }
            if (t.Report.jumps != 2 || peakWrist>.095f || peakElbow>.095f)
                throw new InvalidOperationException($"Block repeat jumps={t.Report.jumps}, wrist={peakWrist:F3}, elbow={peakElbow:F3}");

            t.Begin(Drill.Block,false,0);
            // Too early. Keep the wall until the feet return, without
            // needing a ball impulse to trigger the landing phase.
            bool descended=false;
            for (int i=0;i<112;i++)
            {
                t.Tick(new MotionInput { Held=true, JumpDown=i==2, JumpUp=i==5 });
                if (!t.Player.Grounded && t.Player.Velocity.y < -1.7f)
                {
                    descended=true;
                    if (palm.localPosition.y<1.86f) throw new InvalidOperationException("Missed block folded early");
                }
            }
            if (!descended || t.Report.passed || palm.localPosition.y>1.90f)
                throw new InvalidOperationException("Missed block landing");

            t.Begin(Drill.MoveBlock,false,0);
            for (int i=0; i<45; i++) t.Tick(new MotionInput { Move = Vector2.right, Held = true });
            var torso = t.Body.Root.Find("Raglan jersey");
            if (Vector3.Dot(torso.up,t.Player.Right) < .05f)
                throw new InvalidOperationException("Lateral block did not lean into travel");
        }

        private static void VerifyApproach(TrainingTrial t)
        {
            // Same feed and release timing. Holding the key early must not
            // crouch through the run. Jumping from the start cannot reach it.
            foreach (bool running in new[] { true, false })
            {
                t.Begin(Drill.Spike, true, 0);
                float topSpeed = 0;
                int due = Mathf.RoundToInt(t.Report.predictedTime / Dt);
                for (int n = due; n >= -100 && !t.Ball.Landed; n--)
                {
                    var input = AttackExample(n, false, true);
                    input.JumpDown = n == 136;
                    if (!running) input.Move = Vector2.zero;
                    float prior = t.ToPlant;
                    t.Tick(input);
                    topSpeed = Mathf.Max(topSpeed, t.Player.Speed);
                    if (!running && n == 48 && t.Body.Root.Find("Shorts").localPosition.y > .81f)
                        throw new InvalidOperationException("Standing attack did not load the legs");
                    if (!running && n == 39 && t.Body.Root.Find("Right hand").localPosition.z < .30f)
                        throw new InvalidOperationException("Standing attack did not drive the arms before toe-off");
                    if (running && n > 48 && prior > ClosingStep && t.Player.Charging)
                        throw new InvalidOperationException($"Early crouch at {prior:F2} m before plant");
                }
                var r = t.Report;
                if (r.contacted != running || r.jumps != 1 ||
                    (running && (r.approachSpeed >= topSpeed || Mathf.Abs(r.contactPoint.x+2.85f)>.17f ||
                     r.jumpHeight < .80f || r.trialStart.z > -3 || r.trialStart.z < -4)))
                    throw new InvalidOperationException($"Approach run={running} peak={topSpeed:F2} " +
                        $"release={r.approachSpeed:F2} rise={r.jumpHeight:F2} contact={r.contactPoint}");
            }
        }
    }

    public sealed partial class AthleteView
    {
        // Each integer phase ends with a foot on the floor. The right foot
        // leads into the long braking stride, then the left closes beside it.
        internal void ApproachFeet(float phase, float weight, float shuffle, float distance)
        {
            int step = Mathf.Min(2, (int)phase);
            float t = phase - step;
            for (int i = 0; i < 2; i++)
            {
                int side = i * 2 - 1;
                var leg = limbs[i];
                bool stepping = i == step % 2;
                float swing = step == 2 ? Mathf.Clamp01(1.22f*t) : t;
                float lift = stepping ? Mathf.Sin(Mathf.PI * swing) * (step == 2 ? .073f : .159f) : 0;
                if (i == 1) lift += .066f * shuffle;
                float start = stepping ? (step==0 ? -.25f : -.32f) : (step==0 ? .16f : step==1 ? .23f : .30f);
                float end = step==0 ? .23f : step==1 ? .30f : .095f;
                float travel = step == 0 ? .92f : step == 1 ? 1.02f : .43f;
                // Match the rearward local velocity of the supporting foot
                // at touchdown. Sweep the trailing heel up before it swings.
                float advance = Mathf.Lerp(start,end,Mathf.SmoothStep(0,1,swing)) + travel*swing*swing*(1-swing);
                if (step == 0 && distance > 2.87f)
                {
                    float push = Mathf.InverseLerp(3.09f,2.87f,distance);
                    advance = stepping ? -.04f-.21f*push : .04f+.12f*push;
                    if (!stepping) lift += .06f*Mathf.Sin(Mathf.PI*push);
                }
                else if (!stepping)
                {
                    // Keep the support shoe stationary in court coordinates
                    // until toe-off. During the plant the right foot stays down.
                    advance = start - travel*t;
                    if (step == 2)
                    {
                        // Release may accelerate the closing foot, but the
                        // support foot stays down until the body catches up.
                        advance = .30f-Mathf.Clamp(.93f-distance,0,.43f);
                    }
                    else
                    {
                        float toe = Mathf.InverseLerp(start+.19f,travel,travel*t);
                        lift += .14f * Mathf.SmoothStep(0,1,toe);
                        advance = Mathf.Max(-.32f,advance)-.066f*Mathf.Sin(Mathf.PI*toe);
                    }
                }
                else if (step > 0)
                {
                    lift += .14f * Mathf.SmoothStep(1,0,swing*1.35f);
                }
                var hip = hips.localPosition + hips.localRotation * new Vector3(side * .094f, 0, 0);
                var foot = Vector3.Lerp(leg.shoe.localPosition,
                    new Vector3(side * (.13f + .045f * Mathf.Clamp01(phase - 2)), lift, advance), weight);
                PoseApproachLeg(leg,hip,foot,side);
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,
                    Quaternion.Euler(lift*122,side*8-16*Mathf.Clamp01(phase-1),0),weight);
            }
        }

        internal void LandingStance(Vector3 drift, float weight)
        {
            var local = Vector3.ClampMagnitude(root.InverseTransformDirection(drift),.19f);
            for (int i=0;i<2;++i)
            {
                int side = i*2-1;
                var leg = limbs[i];
                var target = new Vector3(side*.19f,0,side*.042f)+local;
                PoseApproachLeg(leg,leg.thigh.localPosition,Vector3.Lerp(leg.shoe.localPosition,target,weight),side);
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,Quaternion.Euler(0,side*9,0),weight);
            }
        }

        // Constrain the ankle by the two leg lengths without moving the root.
        private static void PoseApproachLeg(Limb leg,Vector3 hip,Vector3 foot,int side)
        {
            var ankle = foot + Vector3.up * .097f;
            Vector3 delta = ankle - hip;
            float reach = Mathf.Sqrt(Mathf.Max(0, .854f * .854f - delta.y * delta.y - delta.x * delta.x));
            delta.z = Mathf.Clamp(delta.z, -reach, reach);
            ankle = hip + delta;
            var bend = Vector3.ProjectOnPlane(new Vector3(.22f * side, 0, 1), delta).normalized;
            var knee = (hip + ankle) * .5f + bend * Mathf.Sqrt(Mathf.Max(.0001f, .427f * .427f - .25f * delta.sqrMagnitude));
            Segment(leg.thigh, hip, knee);
            Segment(leg.calf, knee, ankle);
            leg.shoe.localPosition = ankle - Vector3.up * .097f;
        }

        // Rotate the open hand about its contact centre. The fingers can
        // meet the rear surface earlier without changing the swept proxy.
        private void PresentHand(int i,float pitch,float roll)
        {
            var arm = limbs[i];
            var centre = arm.hand.localPosition + root.InverseTransformDirection(palmOffset[i]);
            arm.hand.localRotation *= Quaternion.Euler(pitch,0,roll);
            var offset = arm.hand.localRotation*Vector3.forward*palmOffset[i].magnitude;
            arm.hand.localPosition = centre-offset;
            palmOffset[i] = root.TransformDirection(offset);
        }

        private Vector3 strikeSocketOffset;
        internal void ResetStrikeSocket() => strikeSocketOffset=Vector3.zero;

        internal void AttackReach(bool left,float weight,Vector3 aim,bool tip,float pulse,Vector3 planned,
            float drop,float palmPitch=0,float shotYaw=0)
        {
            // RaiseArms starts at the neutral collar. Here the shoulder is
            // already retracted by the draw, so carry that offset into the
            // stroke without moving the swept palm or its contact timing.
            var arm = limbs[left ? 0 : 1];
            int side = left ? -1 : 1;
            Vector3 draw = arm.upper.localPosition;
            Vector3 hinge = arm.fore.localPosition;
            if (!tip)
            {
                aim.x += side*Mathf.Lerp(.020f,.009f,Mathf.Clamp01(drop/.080f));
                aim -= strikeSocketOffset;
            }
            RaiseArms(left ? weight : 0,left ? 0 : weight,aim.z,aim.x,aim.y,
                tip ? HandShape.Tip : HandShape.Spike,pulse);
            // An outstretched tap approaches the ball from below. On a wide
            // drive, lead with the heel instead of the little-finger edge.
            float open = weight*Mathf.SmoothStep(1,0,(pulse-.34f)/.5f);
            if (tip)
            {
                float stretch = open*Mathf.SmoothStep(0,1,(planned.z-.46f)/.20f);
                // On a low reach the forearm is already well forward.
                // Keep the soft push in the fingers instead of holding the
                // wrist against its extension limit until the ball arrives.
                float low = Mathf.SmoothStep(1,0,(planned.y-.28f)/.20f);
                PresentHand(left ? 0 : 1,(-30+20*low)*stretch,0);
                // A far safety ball uses a flat, open hand rather than the
                // two-finger tip. Extend the knuckles, not the wrist limit.
                if (stretch>0) arm.grip.Pose(HandShape.Spike,stretch,-.34f);
            }
            else
            {
                float wide = Mathf.SmoothStep(0,1,(Mathf.Abs(planned.x)-.02f)/.18f);
                PresentHand(left ? 0 : 1,-34*open*wide,side*open*(11+16*wide));
                // Present the upper palm and the roots of the fingers.
                // The pitch is relative to the wide-reach roll above.
                float pitch = Mathf.Clamp(Mathf.Atan2(drop-.032f,.125f)*Mathf.Rad2Deg,-20,24);
                pitch -= 12*Mathf.SmoothStep(1,0,(drop-.007f)/.05f);
                PresentHand(left ? 0 : 1,(palmPitch+pitch-8*wide)*open,-4*side*wide*open);
                // On a wide reach keep the fingers long while the palm
                // arrives. Let them close over the ball during the snap.
                if (wide>0 || palmPitch!=0) arm.grip.Pose(HandShape.Spike,weight,pulse-.30f*open*wide-(palmPitch==0 ? 0 : .30f)*open);
            }
            if(shotYaw!=0)
            {
                // Rotate about the palm, keeping the ball contact and the
                // elbow solver in the same frame.
                var palm=arm.hand.localPosition+root.InverseTransformDirection(palmOffset[1]);
                arm.hand.localRotation=Quaternion.AngleAxis(shotYaw*weight,Vector3.up)*arm.hand.localRotation;
                var gap=arm.hand.localRotation*Vector3.forward*palmOffset[1].magnitude;
                palmOffset[1]=root.TransformDirection(gap);
                arm.hand.localPosition=palm-gap;
            }
            var rest = trunk.localPosition+trunk.localRotation*new Vector3(side*.201f,.483f,0);
            var wrist = arm.hand.localPosition;
            // A more extended takeoff raises the chest relative to the
            // incoming pass. A lower set needs less shoulder elevation.
            // With the arms rising before toe-off, the hands already
            // contribute to the measured take-off height. Allow for the
            // palm centre above the wrist when laying out a full swing.
            float pad=tip ? 0 : .013f;
            var adjust=Vector3.up*(root.position.y>0 ? (extraLift*.89f+pad)*weight : 0);
            wrist-=adjust;
            arm.hand.localPosition=wrist;
            // Protract and elevate the shoulder as the elbow opens. A soft
            // approach to full extension avoids the hinge snapping straight
            // in one tick. Never move the swept palm to gain reach.
            var collar = arm.upper.localPosition + (draw-rest)*(1-weight)-adjust;
            var axis = wrist-collar;
            float glide = .061f*Mathf.SmoothStep(0,1,(axis.magnitude-.546f)/.153f);
            collar += axis.normalized*glide;
            var offset = Quaternion.Inverse(trunk.localRotation)*(collar-rest);
            var shoulder = MoveShoulder(arm,side,offset.y,offset.z,-side*offset.x);
            // The elbow stays ahead of the drawn wrist until extension.
            // Pulling it back toward the neutral pose reverses its velocity
            // while the shoulder is still travelling forward.
            var pole = tip ? arm.fore.localPosition-arm.upper.localPosition : new Vector3(side*.26f,.6f,.9f);
            var elbow = BendArm(shoulder,wrist,hinge,pole,weight);
            PlaceArm(arm,shoulder,elbow,wrist);
        }

        // The last centimetres of an overhead reach come from a shoulder
        // glide. Waiting for the elbow to go straight first gives the two-
        // segment IK an unbounded angular speed at full extension.
        internal void OverheadExtension(bool releasing,float releaseWeight=1)
        {
            for (int i=0;i<2;i++)
            {
                var arm = limbs[i];
                var shoulder = arm.upper.localPosition;
                var wrist = arm.hand.localPosition;
                var axis = wrist-shoulder;
                float excess = axis.magnitude-.622f;
                if (excess<=-.135f) continue;
                float glide = .5f*(excess+Mathf.Sqrt(excess*excess+.031f*.031f));
                shoulder += axis.normalized*(Mathf.Min(.049f,glide)*Mathf.SmoothStep(0,1,(excess+.135f)/.09f));
                int side = 2*i-1;
                var offset = Quaternion.Inverse(trunk.localRotation)*(shoulder-trunk.localPosition);
                shoulder = MoveShoulder(arm,side,offset.y-.483f,offset.z,.201f-side*offset.x);
                if (releasing)
                {
                    // A one-handed set at the antenna can run out of
                    // shoulder travel. Ease the finish into the reachable
                    // arc after the touch rather than snapping the hinge.
                    var span = wrist-shoulder;
                    float end = Mathf.Max(0,span.magnitude-.600f);
                    wrist -= span.normalized*(end-.019f*(1-Mathf.Exp(-end/.019f)))*releaseWeight;
                    arm.hand.localPosition = wrist;
                }
                var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,arm.fore.localPosition-shoulder,1);
                PlaceArm(arm,shoulder,elbow,wrist);
            }
        }

        internal void WithdrawGuard(float grounded)
        {
            // Before lowering an open hand past the bottom binding,
            // bend the elbows and leave a full finger's reach on our
            // side. The pressure above the tape is already complete.
            float unload=Ramp(grounded,0,.072f)*Ramp(grounded,.46f,.315f);
            if(unload<=0)return;
            foreach(var limb in limbs)
            {
                Vector3 wrist=limb.hand.position;
                float margin=.198f+wrist.z;
                float pull=GaitMotion.Margin(margin,.044f)*unload*
                    Ramp(wrist.y,1.025f,1.348f)*Ramp(wrist.y,2.025f,1.763f);
                if(pull<=0)continue;
                var shoulder=limb.upper.localPosition;
                var target=root.InverseTransformPoint(wrist-Vector3.forward*pull);
                var elbow=BendArm(shoulder,target,limb.fore.localPosition,limb.fore.localPosition-shoulder,0);
                PlaceArm(limb,shoulder,elbow,target);
                limb.hand.localPosition=target;
            }
        }

        internal void BlockPose(float weight,float extend,float lean,float lateral,
            float carry,float recoil,bool left)
        {
            // Follow lateral momentum rather than a target coordinate. This also
            // moves both physical hand centres during a running block.
            trunk.localRotation *= Quaternion.Euler(0,0,-lean*12f);
            SetCollar();
            if (weight <= 0) return;
            for (int i=0; i<2; ++i)
            {
                int side = i*2-1;
                float up=extend+carry;
                float absorb=(left==(i==0) ? 1 : .36f)*recoil;
                // Track outside the temples on the rise. Close the seam
                // with the index fingers, keeping the wrists shoulder-wide.
                float press=extend;
                // Establish the spacing before reaching forward. Closing
                // laterally through impact can trap a late ball between
                // two fingertips that are still moving towards each other.
                float join = Ramp(up,.08f,.825f);
                float x = side*(Mathf.Lerp(.082f,-.050f,join)+.011f*absorb) + lateral;
                // Keep the thumbs clear of the mesh while shuffling.
                // Reach forward only when the hand is above the tape.
                float close=Ramp(-root.position.z,.495f,.394f);
                float room=Ramp(root.position.y,.34f,.514f)*press;
                float forward=Mathf.Lerp(.276f-.075f*close,.338f,room);
                RaiseArms(i == 0 ? weight : 0, i == 1 ? weight : 0,
                    forward-.022f*absorb,x,Mathf.Lerp(.234f,.737f,up)-.009f*absorb,
                    HandShape.Block,.84f*press-.31f*absorb);
                var arm = limbs[i];
                // Turn the radial edge towards the ball about the palm,
                // with the opposed thumbs covering the middle of the block.
                var pad = root.InverseTransformDirection(palmOffset[i]);
                float seal = weight*join;
                arm.hand.localRotation *= Quaternion.Euler(1.5f*seal,-side*14*seal,side*15*seal);
                var turned = arm.hand.localRotation*Vector3.forward*pad.magnitude;
                arm.hand.localPosition += pad-turned;
                palmOffset[i]=root.TransformDirection(turned);
                // Close the seam with the hands, not the shoulders. Keep
                // the elbows facing out as the arms rise. Losing that bend
                // plane at full extension pulls the trailing sleeve through
                // the ear when both hands reach to the same side.
                var shoulder = arm.upper.localPosition +
                    trunk.localRotation*Vector3.right*(side*.022f*seal);
                arm.shoulder.localPosition = shoulder;
                var wrist = arm.hand.localPosition;
                var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,
                    new Vector3(side*.8f,-.45f,.11f),weight);
                PlaceArm(arm,shoulder,elbow,wrist);
            }
        }

        private void SetCollar()
        {
            head.localPosition = trunk.localPosition + trunk.localRotation * new Vector3(0,.533f,0)
                + new Vector3(0,.185f,.058f);
        }

        internal void PrepareHit(float armAge, float air, float load, bool left, float swingAge, float foldAge,
            float distance, float attackLead, bool tip, float standing,float eta,float lateral,float guideLag=0)
        {
            // At the plant keep the actual starting angle and its tangent.
            // The ball guides the backswing, then only the time since the
            // closing step drives the arc. Two clocks advancing the same
            // shoulder could double wrist speed on an early takeoff.
            float near=Ramp(distance,2.72f,1.53f);
            float Draw(float leftTime)
            {
                float ready=Ramp(leftTime,.505f,.274f)*near;
                // Reverse the backswing while the braking foot is taking
                // the load. By the time the toes leave the court the
                // wrists should already be sweeping up past the shoulders.
                float back=Mathf.Lerp(-66,57,Ramp(leftTime,.346f,.043f));
                return Mathf.Lerp(Mathf.Lerp(43,back,ready),-20,standing);
            }
            float pull=Ramp(eta,.505f,.274f)*near;
            float gather=Draw(eta);
            float speed=(gather-Draw(eta+TrainingTrial.Dt))/TrainingTrial.Dt;
            float swingTime=.201f-.022f*Ramp(eta,.079f,.161f)+.05f*Ramp(gather,8,-62);
            float fraction=Mathf.Clamp01(armAge/swingTime);
            float progress=2*fraction-1, squared=progress*progress;
            float rising=.5f+progress*(.625f-.125f*squared*squared);
            float spinIn=speed*armAge*Mathf.Pow(1-fraction,4);
            float carry=(Mathf.Lerp(gather,154,rising)+spinIn)*Mathf.Deg2Rad;
            float cock = Mathf.SmoothStep(0,1,(air-.102f)/.145f);
            // Use the same approach until a soft shot is requested. Then
            // open the hand outside the ear and skip the deep wrist layback.
            float open = tip ? Mathf.SmoothStep(0,1,swingAge/.072f) : 0;
            float coil = cock*load*Mathf.SmoothStep(1,0,(swingAge-.022f)/.12f);
            // The approach can run again long after the previous strike.
            // Unwind the chest as the guide arm releases, otherwise a later
            // empty jump inherits a 17-degree fold with both hands at rest.
            float fold = Mathf.SmoothStep(0,1,foldAge/.126f)*load*Ramp(foldAge,.335f,.143f);
            float guideAge=swingAge-guideLag;
            float point = Mathf.SmoothStep(1,0,(guideAge-.045f)/.186f);
            float recover = Mathf.SmoothStep(1,0,(swingAge-.157f)/.125f);
            float balance = Mathf.SmoothStep(1,0,(foldAge-.085f)/.25f);
            float shoulderDrive = load*Mathf.SmoothStep(0,1,(swingAge-.07f)/.10f) *
                Mathf.SmoothStep(1,0,foldAge/.13f);
            int handSide=left ? -1 : 1;
            trunk.localRotation *= Quaternion.Euler(-25*coil + 17*fold,
                handSide*(24*coil-12*fold), handSide*8*shoulderDrive);
            // Tilt away from the hitting arm, more when the set crosses
            // the midline. Keep that load past contact as the arm unwinds.
            // The chosen target stays in court space, not on the collar.
            float across=Ramp(-handSide*lateral,.04f,.38f);
            float lean=tip ? 0 : handSide*(1.8f+5.0f*across)*load*
                Ramp(swingAge,0,attackLead-.01f)*Ramp(foldAge,.215f,.028f);
            var socket=new Vector3(handSide*.201f,.483f,0);
            var before=trunk.localRotation*socket;
            trunk.localRotation*=Quaternion.Euler(0,0,lean);
            strikeSocketOffset=trunk.localRotation*socket-before;
            SetCollar();
            if (air > 0) AttackLegs(air,swingAge,load,left);
            for (int i = 0; i < 2; i++)
            {
                int side = 2*i-1;
                bool hitting = left == (i == 0);
                float w = load * (hitting ? recover : Mathf.Max(point,fold)*balance);
                if (w <= 0) continue;
                var limb = limbs[i];
                var shoulder = MoveShoulder(limb,side,.04f*rising*w,
                    (hitting ? -.035f*coil : .036f*rising)*w,0);
                float spanLength=.574f+.033f*pull*(1-Ramp(rising,0,.42f));
                var reach = new Vector3(side*.095f,-spanLength*Mathf.Cos(carry),spanLength*Mathf.Sin(carry));
                float lead = cock * Mathf.SmoothStep(0,1,(swingAge-.012f)/.072f);
                if (hitting)
                {
                    // Retain the high draw, then lay the forearm back as the
                    // upper arm rotates forward. The palm catches up last.
                    var behindEar = new Vector3(-side*.035f,.337f-.055f*lead,-.233f-.045f*lead);
                    behindEar = Vector3.Lerp(behindEar,new Vector3(side*.123f,.39f,-.063f),open);
                    reach = Vector3.Lerp(reach,behindEar,cock);
                }
                else reach = Vector3.Lerp(reach,new Vector3(-side*.12f,-.38f,.29f),1-point);
                var wrist = Vector3.Lerp(limb.hand.localPosition,shoulder+reach,w);
                // Releasing the run-up mid-backswing blends the pumping and
                // drawn poses. Route that blend around the outside of the
                // shorts, including space for the inward-turning fingertips.
                if (air<=0)
                {
                    var hip = Quaternion.Inverse(hips.localRotation)*(wrist-hips.localPosition);
                    // The leading thigh extends well in front of the shorts
                    // in this stride. Give the inward-pointing thumb room
                    // before the hand passes the raised knee.
                    float clear = Mathf.SmoothStep(1,0,(Mathf.Abs(hip.z-.125f)-.26f)/.26f)*
                        Mathf.SmoothStep(1,0,(hip.y-.07f)/.215f)*Mathf.SmoothStep(0,1,w/.27f);
                    wrist += hips.localRotation*Vector3.right*(side*clear*Mathf.Max(0,.352f-side*hip.x));
                    // Keep a soft elbow as the hand passes outside the
                    // raised knee. It should open only for the actual hit.
                    var span = wrist-shoulder;
                    float end = Mathf.Max(0,span.magnitude-.574f);
                    wrist -= span.normalized*(end-.046f*(1-Mathf.Exp(-end/.046f)));
                }
                var pole = new Vector3(side*.77f,-.5f,-.49f);
                if (hitting)
                {
                    pole = Vector3.Lerp(pole,new Vector3(side,.48f,-.75f),cock);
                    pole = Vector3.Lerp(pole,new Vector3(side*.26f,.6f,.9f),lead);
                }
                var elbow = BendArm(shoulder,wrist,limb.fore.localPosition,pole,w);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition = wrist;
                // Carry the hand with the solved forearm, including the
                // elbow bend during the final backswing. World pitch alone
                // used to point the fingers behind the elbow on the run.
                float pitch = 90f-carry*Mathf.Rad2Deg;
                var frame = Quaternion.Euler(pitch,0,-side*Mathf.Lerp(57,21,rising));
                var fore = (wrist-elbow).normalized;
                var rotation = Quaternion.FromToRotation(frame*Vector3.forward,fore)*frame;
                float trail = Mathf.Sin(rising*Mathf.PI);
                rotation *= Quaternion.Euler(9*trail,side*3,0);
                if (hitting)
                {
                    // A small, continuous layback as the elbow leads. Retain
                    // pronation but bound the bend relative to the forearm.
                    var draw = Quaternion.Euler(Mathf.Lerp(-102-41*lead,-82,open),side*10,-side*21);
                    var deviation = Quaternion.FromToRotation(fore,draw*Vector3.forward);
                    var bend = Quaternion.RotateTowards(Quaternion.identity,deviation,34);
                    draw = bend*Quaternion.Inverse(deviation)*draw;
                    rotation = Quaternion.Slerp(rotation,draw,cock);
                }
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,rotation,w);
                limb.grip.Pose(hitting ? HandShape.Windup : HandShape.Reach,w);
            }
            GuideArm(left,guideAge,attackLead,load*balance*Mathf.SmoothStep(0,1,(air-.088f)/.126f));
        }

        // Heel recovery and the subsequent forward swing counter the trunk
        // rotation. Work in hip space so no animation moves the jump itself.
        private void AttackLegs(float air, float swingAge, float load, bool left)
        {
            float w = load * Mathf.SmoothStep(0,1,(air-.09f)/.13f);
            if (w <= 0) return;
            for (int i=0; i<2; ++i)
            {
                var leg = limbs[i];
                int side = i*2-1;
                bool hitting = left == (i==0);
                float swing = Mathf.SmoothStep(0,1,(swingAge-(hitting ? .092f : .073f))/.183f);
                var hip = leg.thigh.localPosition;
                var tucked = new Vector3(side*.064f,-.57f,hitting ? -.46f : -.40f);
                var through = new Vector3(side*.064f,-.79f,hitting ? .19f : .25f);
                var original = leg.shoe.localPosition + Vector3.up*.097f - hip;
                // Rotate the heel around the hip and unfold the knee
                // continuously. A chord through the two targets shortens
                // the leg by 8 cm halfway through, causing a second tuck.
                var arc = Vector3.Slerp(tucked,through,swing);
                var axis = Vector3.Slerp(original,arc,w);
                var bend = Vector3.ProjectOnPlane(new Vector3(.14f*side,0,1),axis).normalized;
                var knee = hip + .5f*axis + bend*Mathf.Sqrt(Mathf.Max(.0001f,.427f*.427f-.25f*axis.sqrMagnitude));
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,hip+axis);
                leg.shoe.localPosition = hip+axis-Vector3.up*.097f;
                leg.shoe.localRotation = Quaternion.Slerp(leg.shoe.localRotation,
                    Quaternion.Euler(Mathf.Lerp(45,8,swing),side*8,0),w);
            }
        }

        // Two admissible elbow planes become nearly indistinguishable as
        // the arm straightens. Transport the last pole into the new plane
        // before steering it. A camera refresh at the same clock consumes
        // no angular budget, even if the display renders faster than 120 Hz.
        private readonly Vector3[] netPoles = new Vector3[2];
        private readonly float[] poleRate = new float[2];
        private readonly Quaternion[] netPalms = new Quaternion[2];
        private float lastNetPoseTime;

        internal void ResetNetArms() => lastNetPoseTime = float.NaN;

        internal float FrontOfSupport()
        {
            float front=float.NegativeInfinity;
            for (int i=0;i<2;i++)
            {
                var matrix=limbs[i].shoe.localToWorldMatrix;
                foreach (var point in SoleEdges[i])
                {
                    var edge=matrix.MultiplyPoint3x4(point);
                    if (edge.y<=.0021f) front=Mathf.Max(front,edge.z);
                }
            }
            return front;
        }

        // A diagonal approach brings one shoulder much nearer the net.
        // Carry that arm slightly across the chest from the backswing on,
        // keeping the heel of the hand and fingers on the same smooth arc.
        // Apply this before the flight solver balances the rest of the body.
        internal void ClearGuideArm(bool left,float raised,float through)
        {
            float near=Ramp(root.position.z,-1.04f,-.58f);
            if (near<=0) return;
            int index=root.right.z>0 ? 1 : 0;
            float inside=Ramp(Mathf.Abs(root.right.z),.08f,.32f)*near;
            if (inside<=0) return;
            // The striking side is chosen at toe-off. Ease its draw behind
            // the head without snapping the arm on the hand-selection tick.
            if ((index==0)==left) inside*=1-raised;
            var arm=limbs[index];
            Vector3 shoulder=arm.upper.localPosition;
            // The low swing already clears the lifted thigh. Folding the
            // whole arm inwards here would bring the thumb back across
            // the knee. Turn towards the chest as the wrist rises instead.
            inside*=Ramp(arm.hand.localPosition.y-shoulder.y,-.615f,-.32f);
            float angle=inside*(8f+11f*(1-Ramp(through,-.075f,.082f)));
            var rotate=Quaternion.AngleAxis((index==0 ? 1 : -1)*angle,Vector3.up);
            Vector3 elbow=shoulder+rotate*(arm.fore.localPosition-shoulder);
            Vector3 wrist=shoulder+rotate*(arm.hand.localPosition-shoulder);
            PlaceArm(arm,shoulder,elbow,wrist);
            arm.hand.SetLocalPositionAndRotation(wrist,rotate*arm.hand.localRotation);
            palmOffset[index]=rotate*palmOffset[index];
        }

        internal void StabiliseNetArms(float clock)
        {
            bool reset = float.IsNaN(lastNetPoseTime);
            float elapsed = reset ? 0 : Mathf.Max(0,clock-lastNetPoseTime);
            for (int i = 0; i < 2; ++i)
            {
                var arm = limbs[i];
                var hand = arm.hand;
                Vector3 shoulder = arm.upper.localPosition;
                Vector3 pole = arm.fore.localPosition - shoulder;
                Vector3 wrist = hand.localPosition;
                if (reset) poleRate[i]=0;
                else
                {
                    hand.localRotation = Quaternion.RotateTowards(netPalms[i],hand.localRotation,1440*elapsed);
                    // Keep the physical contact centre exactly where the
                    // solver put it while the fingers rotate around it.
                    Vector3 offset = hand.localRotation * Vector3.forward * palmOffset[i].magnitude;
                    wrist += root.InverseTransformDirection(palmOffset[i]) - offset;
                    palmOffset[i] = root.TransformDirection(offset);
                    hand.localPosition = wrist;
                }
                Vector3 axis = wrist - shoulder;
                pole = Vector3.ProjectOnPlane(pole,axis).normalized;
                if (!reset)
                {
                    Vector3 prior = Vector3.ProjectOnPlane(netPoles[i],axis).normalized;
                    if (prior.sqrMagnitude > .5f && pole.sqrMagnitude>.5f)
                    {
                        // A bent elbow has appreciable mass. Limit the
                        // change in angular speed as well as speed itself
                        // when the aiming point crosses a shoulder plane.
                        const float accel=33800;
                        float angle=Vector3.SignedAngle(prior,pole,axis);
                        float speed=Mathf.Min(1320,Mathf.Sqrt(2*accel*Mathf.Abs(angle)));
                        float goal=Mathf.Clamp(angle/Mathf.Max(elapsed,TrainingTrial.Dt),-speed,speed);
                        poleRate[i]=Mathf.MoveTowards(poleRate[i],goal,accel*elapsed);
                        pole=Quaternion.AngleAxis(poleRate[i]*elapsed,axis)*prior;
                    }
                    var elbow = BendArm(shoulder,wrist,arm.fore.localPosition,pole,1);
                    PlaceArm(arm,shoulder,elbow,wrist);
                }
                netPalms[i] = hand.localRotation;
                netPoles[i] = pole;
            }
            lastNetPoseTime = clock;
        }
    }
}
