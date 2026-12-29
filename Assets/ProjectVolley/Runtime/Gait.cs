using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private readonly GaitMotion footworkMotion = new GaitMotion();
        private float gaitBlend, legBlend;
        private float plantBlend;
        private float exitPlant;
        private Vector3 exitSole;
        private Quaternion exitTurn;
        private Vector3 plantStart, plantGoal;
        private Quaternion plantFacing;
        private Vector3 stopMark;
        private Quaternion stopFacing;
        private float stopBlend;
        // Keep the actual recovery mark until the landing solver has set
        // the hip height. The provisional standing rig may not reach it.
        internal float RecoveryWeight => ReviewOldGait ? 0 : Mathf.SmoothStep(0,1,stopBlend);
        internal Vector3 RecoveryFoot(int side) => stopMark+stopFacing*GaitMotion.Ready(side);
        private bool reverseLanding, cutting;
        private float lookSide;
        private int reachLead;
        private bool approachSprintPlan;
        private enum ApproachStep { Entry, Short, Long }
        private ApproachStep plannedStep;
        internal bool GaitOwnsFeet => !ReviewOldGait && legBlend >= .5f;
        internal bool GaitFootfall => Player.Grounded && footworkMotion.landed;

        private bool LateralPass => Drill == Drill.Left || Drill == Drill.Right ||
            Drill == Drill.StepLeft || Drill == Drill.StepRight;
        private bool ReachPass => Drill == Drill.ReachLeft || Drill == Drill.ReachRight;
        private bool DedicatedSteps => IsNet || IsDive || IsServe || LateralPass;

        // Keep looking over the same shoulder at the +/-180 degree seam.
        // The head has its own angular limits. This never changes the
        // player's look direction, movement axes or camera response.
        private float BodyLook
        {
            get
            {
                float angle = Mathf.DeltaAngle(bodyYaw,Player.Yaw);
                if (Mathf.Abs(angle)>170 && angle*lookSide<0) angle+=360*lookSide;
                return angle;
            }
        }

        private bool Reversing => Vector3.Dot(Player.Velocity,
            Player.Forward*Applied.Move.y+Player.Right*Applied.Move.x)<-.52f*Player.Speed;

        private void FaceDirection(bool align)
        {
            float turn = BodyLook;
            bool free = !IsNet && !IsServe && !IsDive && !ReviewOldGait;
            if (free && Mathf.Abs(turn)>1) lookSide = Mathf.Sign(turn);
            if (free && (!Player.Grounded || Player.Pushing || reverseLanding ||
                (Player.LandedSpeed>0 && Reversing))) return;
            float swivel = align ? 0 : Mathf.Clamp(turn,-24,24);
            float rate = align ? 350 : 165;
            if (free && !LockView && !Player.Charging && !Player.Active)
            {
                // A sharp cut starts at the neck. Turn the pelvis through
                // successive plants, more slowly during the braking stride.
                if (Mathf.Abs(turn)>32 && Player.Speed>.25f) cutting = true;
                if (Mathf.Abs(turn)<=Mathf.Abs(swivel)+1 || Player.Speed<.08f) cutting = false;
                if (cutting) rate = Mathf.Lerp(225,84,Ease(Player.Speed,1.8f,5.6f));
            }
            else cutting = false;
            bodyYaw += Mathf.Clamp(turn-swivel,-Dt*rate,Dt*rate);
        }

        // Once the serve has left the hand the landing legs and the
        // returning arms have to use one step clock, even before ball-down.
        private bool ReturnFromServe => IsServe && Report.contacted && !WaitingServe &&
            Player.Grounded && !Player.Pushing && !Player.Charging;
        private float RelaxedStride
        {
            get
            {
                if (Diving || WaitingServe || !Player.Grounded || Player.Pushing || Player.Charging) return 0;
                float dead = Ball.Landed ? Ease(Ball.FlightTime-Ball.LandTime,.24f,.63f) : 0;
                if (!ReturnFromServe) return dead;
                float unlocked = Ease(Clock-Report.contactTime,.36f,.64f);
                if (Report.jumpLanded) unlocked *= Ease(Clock-Report.jumpLandingTime,.16f,.43f);
                return Mathf.Max(dead,unlocked*Ease(Player.Speed,.22f,1.56f));
            }
        }

        private float GaitWindow()
        {
            if (Diving || WaitingServe) return 0;
            float returning = ReturnFromServe ? Ease(Clock-Report.contactTime,.36f,.62f)*Ease(Player.Speed,.12f,.92f) : 0;
            if (returning>0 && !Ball.Landed) return returning;
            if (IsSet && Player.Grounded && !Player.Charging && !Player.Pushing && !Report.jumpLanded)
            {
                // Run after a shank with the arms free. Join the platform
                // during the last braking step; after the lift the arms
                // can come apart while the legs are still moving.
                float free=Report.contacted ? Ease(Clock-Report.contactTime,.109f,.407f) :
                    Ease(Remaining,.124f,.427f);
                float run=Ease(Player.Speed,1.5f,3.86f);
                return free*run;
            }
            if (DedicatedSteps)
            {
                if (!Ball.Landed || Player.Charging || Player.Pushing || !Player.Grounded) return 0;
                if (Report.jumpLanded && Clock-Report.jumpLandingTime < .26f) return 0;
                float resume=Ease(Ball.FlightTime-Ball.LandTime,.18f,.43f);
                return Mathf.Max(resume,returning);
            }
            if (Report.contacted) return Ease(Clock-Report.contactTime,.48f,.74f);
            if (Ball.Landed) return 1;

            // Return to the calibrated platform before the feed can meet the
            // player, including an early meeting when running towards it.
            Vector3 gap = Ball.Position-Player.Feet-Vector3.up;
            float closing = Vector3.Dot(Player.Velocity-Ball.Velocity,gap.normalized);
            float approach = (gap.magnitude-1.36f)/Mathf.Max(4,closing)+Mathf.Max(0,-Clock);
            return Ease(Remaining,.34f,.64f)*Ease(approach,.05f,.31f)*Ease(Player.Receive,.95f,0);
        }

        private float LegWindow(float body)
        {
            if (!Player.Grounded || Diving) return 0;
            // A toss, set or moving block keeps the authored upper body and
            // contact timing while the feet continue to move on the court.
            if (exitPlant>0) return 1;
            // Once the front shoe is released, keep the moving feet on
            // the same stride clock while the serving arm unwinds.
            if (ReturnFromServe && !ServeJump) return Mathf.Max(body,Ease(Player.Speed,.12f,.92f));
            if (ServeJump || IsNet || (IsDive && !Ball.Landed && !Report.contacted)) return 1;
            // A single-arm reach can keep the trailing shoe planted right
            // through impact. The trunk and the hands retain their own clock.
            if (ReachPass && !Player.Charging && !Player.Pushing && !Report.jumpLanded) return 1;
            // A small lateral adjustment on a nominally straight feed
            // still needs a supporting shoe while the hands come together.
            if (!LateralPass && AdjustmentStep && Tracking && !Player.Charging && !Player.Pushing &&
                Remaining<PlayerMotor.StepWindow(Easy))
                return Mathf.Max(body,Ease(Mathf.Abs(Vector3.Dot(Player.Velocity,Player.Right)),.18f,1.05f));
            if (!LateralPass || Ball.Landed || Report.contacted) return body;
            // Leave the final wide plant and two-part recovery to the pass.
            return Mathf.Max(Ease(Remaining,.43f,.64f),Ease(Player.Speed,.30f,1.46f));
        }

        private void ResetGait(bool reset)
        {
            if (reset || Player.Speed < .01f) footworkMotion.Reset(Player.Feet,bodyYaw);
            reachLead = 0;
            lookSide = 0;
            reverseLanding = cutting = false;
            plantBlend = stopBlend = exitPlant = 0;
            gaitBlend = GaitWindow();
            legBlend = LegWindow(gaitBlend);
        }

        // Once a lateral chase has stopped, open the stance one foot at a
        // time. Predict only the residual assisted step. A fresh movement
        // command releases these marks back to the live running cycle.
        private void PlanWidePlant()
        {
            const float lead = .475f;
            bool jumping = Player.Charging || Player.Pushing;
            if (Remaining <= lead && Remaining > lead-Dt && Player.Speed < .09f && !jumping)
            {
                plantStart = plantGoal = Player.Feet;
                plantFacing = Quaternion.Euler(0,bodyYaw,0);
                if (AdjustmentStep)
                {
                    var forecast = Player.PredictiveCopy();
                    var mark = AdjustmentMark;
                    for (float t=Dt;t<=Remaining;t+=Dt)
                        forecast.Tick(Dt,default,Clock+t,Easy,true,mark,Remaining-t,freeJump:true,adjustStep:true);
                    plantGoal = forecast.Feet;
                }
                if ((plantGoal-plantStart).sqrMagnitude < .26f*.26f) plantBlend = 1;
            }
            if (plantBlend<=0) return;
            float age = Report.contacted ? Clock-Report.contactTime : -Remaining;
            if (jumping || Applied.Move.sqrMagnitude>.01f || Player.Speed>1.08f || plantBlend<1)
                plantBlend = Mathf.MoveTowards(plantBlend,0,Dt*8);
            if (age>.04f) plantBlend = 0;
        }

        private void TickGait()
        {
            // The jump owns the take-off, flight and landing compression.
            if (!Player.Grounded || Diving)
            {
                reachLead = 0;
                reverseLanding = false;
                legBlend = gaitBlend = plantBlend = stopBlend = 0;
                return;
            }
            if (Player.LandedSpeed > 0)
            {
                footworkMotion.Reset(Player.Feet,bodyYaw);
                // During a braking landing, both recovery steps need marks
                // in court space. A running cycle would lift the first shoe
                // again while the second was still trying to catch up.
                bool reverse = !DedicatedSteps && Reversing;
                if ((Applied.Move.sqrMagnitude<.01f || reverse) && Player.Speed>.05f)
                {
                    var forecast = Player.PredictiveCopy();
                    for (int n=1;n<=48 && forecast.Speed>.001f;n++)
                        forecast.Tick(Dt,default,Clock+n*Dt,false,true,stance,Remaining-n*Dt);
                    // The lead step lands after roughly 155 ms of braking.
                    // Allow for the distance already covered by then. A
                    // fast early jump may travel 80 cm before coming to rest.
                    if (forecast.Speed<.01f && (forecast.Feet-Player.Feet).sqrMagnitude<.90f*.90f)
                    {
                        stopMark = forecast.Feet;
                        stopFacing = Quaternion.Euler(0,bodyYaw,0);
                        stopBlend = 1;
                        reverseLanding = reverse;
                    }
                }
            }
            float recovery = Clock-Report.jumpLandingTime;
            if (reverseLanding)
            {
                // The opposite key brakes the approach before it starts a
                // new stride. Hand the actual recovery marks to the gait.
                bool moveAgain = Applied.Move.sqrMagnitude>.01f;
                bool ready = moveAgain ? !Reversing && Player.Speed>.26f : Player.Speed<.07f;
                if (Player.Charging || Player.Pushing || (recovery>.274f && (ready || recovery>.40f)))
                {
                    footworkMotion.OnMarks(stopMark);
                    reverseLanding = false;
                    stopBlend = 0;
                }
            }
            else if (stopBlend>0 && (Applied.Move.sqrMagnitude>.01f || Player.Charging || Player.Pushing ||
                (recovery>.29f && Player.Speed<.025f) || recovery>.41f || stopBlend<1))
                stopBlend = Mathf.MoveTowards(stopBlend,0,Dt*9);
            // The platform recovery has placed both shoes on fresh marks,
            // including any assisted adjustment. Retire the old running
            // marks while the platform still owns the entire lower body.
            if (LateralPass && Report.contacted && legBlend<=0 && Player.Speed<.01f &&
                Applied.Move.sqrMagnitude<.01f && !Player.Charging && !Player.Pushing)
            {
                float age = Clock-Report.contactTime;
                if (age>=.41f && age<.41f+Dt) footworkMotion.Reset(Player.Feet,bodyYaw);
            }
            bool turnInPlace = (!DedicatedSteps || ReturnFromServe) && gaitBlend>.95f && stopBlend<=0 &&
                Applied.Move.sqrMagnitude<.01f && Player.Receive<.05f;
            if (ReachPass)
            {
                // Read the lateral feed once as it leaves the server.
                // A step already under way or a new command owns the feet.
                if (Clock>=.015f && Clock<.015f+Dt)
                {
                    float gap = Vector3.Dot(stance-Player.Feet,Player.Right);
                    reachLead = Mathf.Abs(gap)>.44f ? (gap<0 ? -1 : 1) : 0;
                }
                float age = Report.contacted ? Clock-Report.contactTime : -Remaining;
                // Keep that shoe loaded through the push back towards
                // centre. Recover it as the trunk crosses the stance again.
                if (age>.225f || Player.Speed>.08f || Applied.Move.sqrMagnitude>.01f ||
                    Player.Charging || Player.Pushing || Report.jumpLanded) reachLead = 0;
            }
            float chase = LateralPass ? Ease(Mathf.Abs(Vector3.Dot(stance-Report.trialStart,Player.Right)),1.1f,1.55f) : 0;
            bool freeRun = !DedicatedSteps && !ReachPass && !LockView && !Player.Active && !Report.contacted;
            float followSet = IsSet && Report.contacted && settingForm==SettingForm.Platform ?
                Ease(Clock-Report.contactTime,0,.04f) : 0;
            // A standing serve leaves the front shoe well ahead of
            // neutral. Start the return stride from its actual footprint.
            if (exitPlant>0) exitPlant=Mathf.Max(0,exitPlant-Dt);
            else if (ReturnFromServe && !ServeJump && Clock-Report.contactTime<.34f &&
                !footworkMotion.Moving && Player.Speed>.08f && Applied.Move.y>.5f)
            {
                Body.FrontPrint(out exitSole,out exitTurn);
                footworkMotion.LeadSupport(exitSole,exitTurn.eulerAngles.y);
                exitPlant=.22f;
            }
            footworkMotion.Tick(Player,bodyYaw,Dt,LateralPass && !Ball.Landed,stopBlend>=1,turnInPlace,
                reachLead,chase,cutting,freeRun || ReturnFromServe || (ServeJump && WaitingServe),IsSet,followSet,RelaxedStride,ReturnFromServe);
            if (chase>0) footworkMotion.BrakeChase(Applied.Move.sqrMagnitude<.01f);
            if (!DedicatedSteps && Player.Charging && Player.PlantTime<=1.5f*Dt && Player.Speed>1)
                PlanJumpPlant();
            if (ServeJump && !WaitingServe && Report.jumps==0 && !Player.Pushing)
                PlanServePlant();
            if (LateralPass) PlanWidePlant();
            if (IsAttack && stepBlend>0 && !Report.jumpLanded)
            {
                float gap = ToPlant;
                footworkMotion.AttackSteps(gap,stepBlend,plantTicks,PlantTicks,profile.braking);
                if (footworkMotion.EntryLift)
                    PlanApproach(gap,ApproachStep.Entry);
                if (stepBlend>.95f && gap<=2.48f && gap>2.35f && plantTicks==0 &&
                    (!footworkMotion.Coasting || plannedStep!=ApproachStep.Short))
                    PlanApproach(gap,ApproachStep.Short);
                // A released sprint key may change the remaining step while
                // the take-off foot is still on the court.
                bool transfer=plannedStep==ApproachStep.Short && footworkMotion.JustPlanted;
                if (stepBlend>.95f && (transfer || gap<=1.65f && gap>1.45f) && plantTicks==0 &&
                    (!footworkMotion.Coasting || plannedStep!=ApproachStep.Long || approachSprintPlan!=Applied.Sprint))
                    PlanApproach(gap,ApproachStep.Long);
            }
            float target = GaitWindow();
            float legTarget = LegWindow(target);
            bool landing = Report.jumpLanded && Clock-Report.jumpLandingTime < .16f;
            gaitBlend = Mathf.MoveTowards(gaitBlend,landing ? 0 : target,Dt*7);
            // AbsorbLanding already mixes the planted landing into each
            // new shoe separately. A second delayed leg blend would drag
            // the first planted heel as the runner picks up speed.
            bool runningCatch=ReturnFromServe && ServeJump && Applied.Move.y>.5f;
            legBlend = Mathf.MoveTowards(legBlend,landing && !runningCatch ? 0 : legTarget,Dt*7);
        }

        // Estimate the free part of the long stride using the same closing
        // speed limit as the live approach. The athlete may still turn,
        // change speed or jump early. Never advance the live player here.
        internal bool PlantContact => IsAttack && stepBlend>.95f && footworkMotion.BrakingContact;
        internal float PlantReserve => footworkMotion.HeelReserve;

        private void PlanApproach(float gap,ApproachStep beat)
        {
            bool revise=beat==ApproachStep.Long && plannedStep==beat && !Applied.Sprint &&
                approachSprintPlan && gap>footworkMotion.LeftRelease+.035f;
            plannedStep = beat;
            approachSprintPlan = Applied.Sprint;
            if (beat==ApproachStep.Short || revise)
            {
                // Predict only where the feet should arrive. Leave a short
                // reserve for an earlier release. A change in actual input
                // can still shorten the last stride or cancel this approach.
                var plant=Player.PredictiveCopy();
                var command=Applied;
                command.JumpDown=command.JumpUp=command.Pass=false;
                int steps=Mathf.Clamp(Mathf.RoundToInt(PlantETA/Dt)-6,1,92);
                float distance=gap;
                for (int j=1;j<=steps;j++)
                {
                    plant.BrakeForPlant(ref command,distance);
                    plant.Tick(Dt,command,Clock+j*Dt,false,true,stance,Remaining-j*Dt);
                    distance=Vector3.Dot(netFeedPoint-plant.Feet,plant.Forward)-.46f;
                }
                if (revise)
                    distance=Mathf.Max(distance,gap-Player.Speed*Player.Speed/(2*Mathf.Max(.5f,profile.braking))+.10f);
                footworkMotion.PlanPrints(distance,revise ? gap : 0);
            }
            var forecast = Player.PredictiveCopy();
            var step = Applied;
            step.JumpDown = step.JumpUp = step.Pass = false;
            int lift = 0;
            for (int tick=1;tick<=42;tick++)
            {
                forecast.BrakeForPlant(ref step,gap);
                forecast.Tick(Dt,step,Clock+tick*Dt,false,true,stance,Remaining-tick*Dt);
                gap = Vector3.Dot(netFeedPoint-forecast.Feet,forecast.Forward)-.46f;
                if (beat==ApproachStep.Entry)
                {
                    if (gap>3.021f) continue;
                    // In the running entry the athlete is still upright
                    // and transfers weight to the left foot at touchdown.
                    if (tick>4) footworkMotion.CoastTo(forecast.Feet+forecast.Forward*.138f-
                        forecast.Right*.033f+Vector3.up*.975f,1,tick);
                    break;
                }
                if (beat==ApproachStep.Short)
                {
                    if (lift==0 && gap<=2.22f) lift = tick;
                    if (gap>1.95f) continue;
                    float cross = Mathf.Abs(Vector3.Dot(Player.Velocity,Player.Right));
                    float height = .949f-.027f*Mathf.SmoothStep(0,1,cross);
                    if (lift>0 && tick-lift>4)
                        footworkMotion.CoastTo(forecast.Feet+forecast.Forward*.136f-
                            forecast.Right*.025f+Vector3.up*height,lift,tick);
                    break;
                }
                if (lift==0 && gap<=footworkMotion.LeftRelease) lift = tick;
                if (gap>footworkMotion.RightPlant) continue;
                float arrival=Mathf.Lerp(.853f,.821f,Mathf.SmoothStep(0,1,(footworkMotion.RightPlant-.7f)/.30f));
                if (lift>0 && tick-lift>4)
                    footworkMotion.CoastTo(forecast.Feet+forecast.Forward*.027f+Vector3.up*arrival,lift,tick,true);
                break;
            }
        }

        // The toss commits the approach. Project only that motion, using
        // the live approach and end-line braking. Never send a jump input.
        private void PlanServePlant()
        {
            const int lead = 28, support = 10;
            int leftTicks = Mathf.RoundToInt(PlantETA/Dt);
            bool coast = footworkMotion.ServeStride(leftTicks,out int lift,out int touch,out int side);
            if ((!coast && leftTicks!=lead) || Clock<0 || Player.Speed<.65f) return;
            var forecast = Player.PredictiveCopy();
            int steps = coast ? touch : lead-1;
            for (int tick=1;tick<=steps;tick++)
            {
                float left = Remaining-tick*Dt;
                var step = new MotionInput();
                HoldApproach(ref step,left);
                PreparePlant(forecast,ref step);
                forecast.Tick(Dt,step,Clock+tick*Dt,false,true,stance,left);
            }
            if (coast)
            {
                var centre = forecast.Feet+forecast.Right*(side*.012f)+forecast.Forward*.024f+Vector3.up*.904f;
                footworkMotion.CoastTo(centre,lift,touch,Body.ServeCentre,Body.ServeVelocity);
            }
            else
            {
                // Close beside the braking foot. On a fast run projecting
                // the whole way to toe-off leaves the feet a long stride
                // apart, even though the motor has already begun to brake.
                var shoes=footworkMotion.shoes;
                float front=Mathf.Max(shoes[0].position.z,shoes[1].position.z);
                float travel=Vector3.Dot(forecast.Feet-Player.Feet,forecast.Forward);
                ServeShortening=Mathf.Clamp(travel-front-.248f,0,Mathf.Clamp(.38f*travel,0,.188f));
                footworkMotion.CloseStride(forecast.Feet-forecast.Forward*ServeShortening,lead-support);
            }
        }

        private void PlanJumpPlant()
        {
            // The moving support mark at the start of a squat has to become
            // a stationary point on the court before the shoe reaches it.
            int ticks = Mathf.Max(1,Mathf.RoundToInt(.138f/Dt)-1);
            var forecast = Player.PredictiveCopy();
            var input = Applied;
            input.JumpDown = input.JumpUp = input.Pass = false;
            input.Mouse = Vector2.zero;
            for (int n=1;n<=ticks;n++)
                forecast.Tick(Dt,input,Clock+n*Dt,false,true,stance,Remaining-n*Dt,freeJump:true);
            var mark = forecast.Feet+Vector3.ClampMagnitude(forecast.Velocity*.058f,.265f);
            footworkMotion.CloseStride(mark,ticks,true);
        }

        // The contact sweep uses the final pose. Camera refreshes can
        // reapply it without advancing the footwork clock.
        private void PoseGait()
        {
            Body.serveSupport = 1;
            Body.jumpFoot = -1;
            if (legBlend > 0)
            {
                // When chasing a pass the hands prepare to set, but the
                // pelvis must still follow the feet through every stride.
                float chase=IsSet && !Player.Charging && !Player.Pushing ?
                    Ease(Player.Speed,2.35f,4.32f)*legBlend : 0;
                bool blockStep = Drill==Drill.MoveBlock && !Report.jumpLanded && !Player.Pushing;
                float gather = LateralPass && !Report.contacted ? Ease(Remaining,.46f,.71f) : 0;
                // Carry the ball through the same free step as the hands.
                // Fade into the authored toss before it leaves the palm.
                float carry = ServeJump ? (WaitingServe ? 1 : releasing ? 1-Ease(Clock,-TossLift,-Dt) : 0) : 0;
                var offset = Body.ApplyGait(footworkMotion,Mathf.SmoothStep(0,1,gaitBlend),Mathf.SmoothStep(0,1,legBlend),
                    chase,blockStep ? 1 : carry,gather,IsSet ? PlatformDrop() : 0,ReturnFromServe && !ServeJump);
                if (carry>0 && offset.sqrMagnitude>0)
                    Ball.Launch(TossPoint(LiftFraction)+Body.Root.TransformVector(offset),Vector3.zero,Vector3.zero,true);
            }
            if (exitPlant>0 && ReturnFromServe)
                Body.KeepFrontPrint(exitSole,exitTurn,Ease(exitPlant,.068f,.176f));
            if (stopBlend>0)
                Body.MarkRecovery(stopMark,stopFacing,RecoveryWeight);
            if (plantBlend>0)
            {
                float age = Report.contacted ? Clock-Report.contactTime : -Remaining;
                int side = Drill==Drill.Left || Drill==Drill.StepLeft ? -1 : 1;
                Body.OpenStance(plantStart,plantGoal,plantFacing,side,age,
                    Mathf.SmoothStep(0,1,plantBlend)*Ease(age,-.475f,-.435f)*Ease(age,.04f,.007f));
            }
        }
    }

    public sealed partial class AthleteView
    {
        // A long step may clear both ankles but still put a bent knee into
        // the other thigh. Check the two leg chains in three dimensions.
        // Rotate the knee around the hip-ankle axis so neither footprint
        // nor either bone length changes.
        internal void ClearSandKnees(float weight)
        {
            var lh=limbs[0].thigh.localPosition;
            var rh=limbs[1].thigh.localPosition;
            var lk=limbs[0].calf.localPosition;
            var rk=limbs[1].calf.localPosition;
            var la=limbs[0].shoe.localPosition+limbs[0].shoe.localRotation*Vector3.up*.097f;
            var ra=limbs[1].shoe.localPosition+limbs[1].shoe.localRotation*Vector3.up*.097f;
            float Gap(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                var u=b-a;
                var v=d-c;
                var w=a-c;
                float x=Vector3.Dot(u,u),y=Vector3.Dot(v,v),z=Vector3.Dot(u,v);
                float p=Vector3.Dot(u,w),q=Vector3.Dot(v,w);
                float s=Mathf.Clamp01((z*q-y*p)/Mathf.Max(1e-9f,x*y-z*z));
                float t=Mathf.Clamp01((z*s+q)/y);
                s=Mathf.Clamp01((z*t-p)/x);
                return (w+s*u-t*v).magnitude;
            }
            var lm=Vector3.Lerp(lh,lk,.54f);
            var rm=Vector3.Lerp(rh,rk,.54f);
            float thighs=Mathf.Min(Gap(lm,lk,rh,rk),Gap(rm,rk,lh,lk));
            float shins=Gap(lk,la,rk,ra);
            float open=weight*GaitMotion.Margin(Mathf.Max(.198f-thighs,.15f-shins),.026f);
            if (open<=0) return;
            void Guide(int i,Vector3 hip,Vector3 knee,Vector3 ankle)
            {
                var axis=(ankle-hip).normalized;
                var centre=.5f*(hip+ankle);
                var pole=knee-centre;
                var outwards=hips.localRotation*Vector3.right*(2*i-1);
                float lever=Vector3.Dot(Vector3.Cross(axis,pole),outwards);
                float turn=Mathf.Clamp(open*lever/(lever*lever+.004f),-.27f,.27f);
                pole=Quaternion.AngleAxis(turn*Mathf.Rad2Deg,axis)*pole;
                Segment(limbs[i].thigh,hip,centre+pole);
                Segment(limbs[i].calf,centre+pole,ankle);
                beachKnees[i]=root.TransformDirection(pole);
            }
            Guide(0,lh,lk,la);
            Guide(1,rh,rk,ra);
        }

        internal int jumpFoot = -1;
        private float jumpWait;
        private GaitMotion.Shoe jumpStride;
        internal float serveSupport = 1;
        internal void FrontPrint(out Vector3 position,out Quaternion rotation) =>
            limbs[0].shoe.GetPositionAndRotation(out position,out rotation);

        internal void KeepFrontPrint(Vector3 position,Quaternion rotation,float w)
        {
            if (w<=0) return;
            var shoe=limbs[0].shoe;
            LandShoe(0,Vector3.Lerp(shoe.localPosition,root.InverseTransformPoint(position),w),
                Quaternion.Slerp(shoe.localRotation,Quaternion.Inverse(root.rotation)*rotation,w));
        }

        internal void MarkRecovery(Vector3 mark,Quaternion facing,float weight)
        {
            for (int i=0;i<2;i++)
            {
                int side = i*2-1;
                var shoe = limbs[i].shoe;
                var at = root.InverseTransformPoint(mark+facing*GaitMotion.Ready(side));
                var turn = Quaternion.Inverse(root.rotation)*facing*Quaternion.Euler(0,side*9,0);
                LandShoe(i,Vector3.Lerp(shoe.localPosition,at,weight),
                    Quaternion.Slerp(shoe.localRotation,turn,weight));
            }
        }

        internal void OpenStance(Vector3 start,Vector3 goal,Quaternion facing,int lead,float age,float weight)
        {
            for (int i=0;i<2;i++)
            {
                int side = i*2-1;
                bool first = side==lead;
                var from = start+facing*GaitMotion.Ready(side);
                var to = goal+facing*new Vector3(side*(first ? .299f : .365f),0,side*.042f+(first ? .085f : 0));
                float move = first ? Ramp(age,-.455f,-.238f) : Ramp(age,-.235f,-.053f);
                var mark = Vector3.Lerp(from,to,move);
                mark.y += Mathf.Min(.065f,(to-from).magnitude*.37f)*Mathf.Sin(Mathf.PI*move);
                var shoe = limbs[i].shoe;
                var turn = Quaternion.Inverse(root.rotation)*facing*Quaternion.Euler(0,side*9,0);
                LandShoe(i,Vector3.Lerp(shoe.localPosition,root.InverseTransformPoint(mark),weight),
                    Quaternion.Slerp(shoe.localRotation,turn,weight));
            }
        }

        internal Vector3 ApplyGait(GaitMotion gait, float w, float legs,float chase,float coast,float gather,
            float platformDrop,bool serveReturn=false)
        {
            jumpFoot = gait.JumpFoot;
            jumpWait = gait.JumpWait;
            if (chase>0) TranslatePose((gait.pelvis-hips.localPosition)*(chase*(1-w)),false);
            var prior = trunk.localPosition;
            var from = Quaternion.Inverse(trunk.localRotation);
            if (w > 0)
            {
                hips.localPosition = trunk.localPosition = Vector3.Lerp(prior,gait.pelvis,w);
                trunk.localRotation = Quaternion.Slerp(trunk.localRotation,gait.chest,w);
                Vector3 neck = gait.pelvis+gait.chest*(Vector3.up*.533f);
                head.localPosition = Vector3.Lerp(head.localPosition,neck+gait.HeadOffset,w);
            }
            hips.localRotation = Quaternion.Slerp(hips.localRotation,gait.hips,legs);
            if (gather>0 && legs>0)
            {
                // An interrupted shuffle can leave a wider base than the
                // ready pose expects. Yield at the hips before extending a
                // knee far enough to pull the loaded shoe off the court.
                float drop=0;
                for (int i=0;i<2;i++)
                {
                    var hip=hips.localPosition+hips.localRotation*(Vector3.right*((2*i-1)*.094f));
                    var shoe=gait.shoes[i];
                    shoe.FollowShin(hip,hips.localRotation*new Vector3((2*i-1)*.17f,0,1));
                    shoe.position.y+=SoleHeight(i,shoe.rotation)-shoe.rise;
                    // Reserve reach for the lateral weight shift before
                    // either knee locks and forces the chest down abruptly.
                    float reach=Mathf.Max(0,(1-2*i)*gait.ShuffleShift);
                    var axis=hip-shoe.Ankle+Vector3.right*((1-2*i)*1.17f*reach);
                    float length=axis.magnitude;
                    // An upright player reversing over a wide footprint
                    // bends earlier than one already down in a low stance.
                    float wide=Mathf.SmoothStep(0,1,(Mathf.Abs(axis.x)-.30f)/.09f);
                    float tall=Mathf.SmoothStep(0,1,(hip.y-.77f)/.05f);
                    float band=.011f+Mathf.Lerp(Mathf.Min(.016f,reach),.041f,wide*tall*gait.ShuffleSupport);
                    float start=.844f-band;
                    if (length<=start) continue;
                    float limit=start+band*(1-Mathf.Exp((start-length)/band));
                    drop=Mathf.Max(drop,axis.y-Mathf.Sqrt(Mathf.Max(.25f,limit*limit-axis.x*axis.x-axis.z*axis.z)));
                }
                drop=gait.RecoverGather(drop);
                if (drop>0) TranslatePose(Vector3.down*(drop*gather*legs),false);
            }
            for (int i=0;i<2;i++)
            {
                var limb = limbs[i];
                int side = i*2-1;
                var next = gait.shoes[i];
                Vector3 hip = hips.localPosition + hips.localRotation*(Vector3.right*(side*.094f));
                Vector3 pole = hips.localRotation*new Vector3(side*.17f,0,1);
                next.FollowShin(hip,pole);
                next.position.y += SoleHeight(i,next.rotation)-next.rise;
                if (i==jumpFoot) jumpStride = next;
                var sole=Vector3.Lerp(limb.shoe.localPosition,next.position,legs);
                var shoeTurn=Quaternion.Slerp(limb.shoe.localRotation,next.rotation,legs);
                // During the first return step the rear heel is rolling.
                // Derive the ankle from the interpolated shoe so the two
                // links still meet as the sole turns around the toe.
                Vector3 ankle = serveReturn && legs<1 ? sole+shoeTurn*Vector3.up*.097f :
                    Vector3.Lerp(limb.calf.localPosition +
                        limb.calf.localRotation*Vector3.up*limb.calf.localScale.y,next.Ankle,legs);
                var axis = ankle-hip;
                // A high setter's trunk can be above the ordinary running
                // height. Shorten the recovery arc instead of stretching bones.
                var correction = Vector3.ClampMagnitude(axis,.847f)-axis;
                axis += correction;
                ankle += correction;
                var knee = hip + axis*.5f + GaitMotion.HingeOffset(axis,pole);
                Segment(limb.thigh,hip,knee);
                Segment(limb.calf,knee,ankle);
                limb.shoe.localPosition = sole+correction;
                limb.shoe.localRotation = shoeTurn;
                if (w<=0) continue;

                // Swing the arm opposite the leading thigh. The lower arm
                // folds on the forward swing and opens behind the trunk.
                float swing = -side*gait.pump;
                float back = GaitMotion.Margin(-swing,.22f)*Mathf.SmoothStep(0,1,2*gait.effort);
                var shoulderOffset = from*(limb.upper.localPosition-prior);
                var shoulderGoal = new Vector3(side*.201f,.483f+.006f*swing+.003f*gait.breathe,
                    .017f*swing-.035f*back);
                var shoulder = trunk.localPosition+trunk.localRotation*Vector3.Lerp(shoulderOffset,shoulderGoal,w);
                limb.shoulder.localPosition = shoulder;
                limb.shoulder.localRotation = Quaternion.Slerp(limb.shoulder.localRotation,gait.chest,w);
                float reach = gait.effort;
                // Drive both links together on the forward pump. A sprint
                // already has a wider arm arc, so it needs less extra lift.
                float lead = Mathf.SmoothStep(0,1,swing)*gait.armLead*(8-4.5f*gait.dash);
                // Between balls let the hands hang. A jog keeps more elbow
                // flexion than a walk but less than a full sprint.
                float loose = gait.relaxed;
                float pitch = -4+reach*15+gait.dash*5-swing*(27+14*gait.dash)+6*back-lead;
                float elbowOut = 11+5*gait.shuffle+4*gait.settle-4*reach+3*back;
                float lift = 23-18*reach-6*gait.dash-swing*(35+13*gait.dash)+21*back-lead;
                float hang=loose*(1-reach);
                float jog=loose*reach*(1-gait.dash);
                pitch+=8*hang-4*jog;
                lift+=45*hang+16*jog;
                elbowOut+=4*hang;
                var upper = gait.armFrame * Quaternion.Euler(pitch,0,side*elbowOut) * (Vector3.down*.315f);
                var lower = gait.armFrame * Quaternion.Euler(lift,-side*(14+5*swing-9*hang),0) * (Vector3.forward*.315f);
                // The lifted thigh fills the space in front of the same hip.
                // As the knuckles pass the belt, open the swing from the
                // shoulder and turn the forearm out, then close on the way up.
                // Work in the pelvis frame even while the chest faces the net.
                var turn = Quaternion.Inverse(hips.localRotation);
                var arm = turn*(upper+1.27f*lower);
                var knuckles = turn*(shoulder-hips.localPosition)+arm;
                // On a cutting step the thigh can open well beyond its
                // normal line. Leave the curled fingertips room to pass the
                // upper thigh before the hand swings back past the hip.
                float flare = side*(turn*(knee-hip)).x;
                float extra = .032f*Mathf.SmoothStep(0,1,(flare-.145f)/.10f);
                float space = GaitMotion.Margin(.322f+extra-side*knuckles.x,.045f);
                float low = Mathf.SmoothStep(0,1,(.41f-knuckles.y)/.40f);
                float lever = .4f+GaitMotion.Margin(-arm.y-.4f,.11f);
                float angle = Mathf.Rad2Deg*Mathf.Atan2(space,lever);
                float opening = side*low*Mathf.SmoothStep(0,1,2*reach)*(23-GaitMotion.Margin(23-angle,6));
                var foreTurn = hips.localRotation*Quaternion.Euler(0,.57f*opening,1.16f*opening)*turn;
                var palm = foreTurn*Quaternion.LookRotation(lower)*Quaternion.Euler(9-4*reach,0,-side*(46+13*reach));
                upper = Quaternion.AngleAxis(.64f*opening,hips.localRotation*Vector3.forward)*upper;
                lower = foreTurn*lower;
                var elbow = shoulder+Vector3.Slerp(limb.fore.localPosition-limb.upper.localPosition,upper,w);
                var wrist = elbow+Vector3.Slerp(limb.hand.localPosition-limb.fore.localPosition,lower,w);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition = wrist;
                limb.hand.localRotation = Quaternion.Slerp(limb.hand.localRotation,palm,w);
                limb.grip.Pose(HandShape.Ready,w);
                limb.grip.Pose(HandShape.Run,w*reach,swing);
                palmOffset[i] *= 1-w;
            }
            // A middle blocker keeps the hands at the net, but still has
            // to coast between successive footprints during the approach.
            float flow=Mathf.Max(coast,Mathf.Max(w,chase));
            float brace=gather*gait.ChaseLoad*legs;
            if (flow<=0 && !gait.Coasting && brace<=0 && !gait.FinishingSet && !gait.SandBrake) return Vector3.zero;
            var mass = BodyCentre();
            var shift = brace>0 ? gait.BraceChase(mass)*brace :
                flow>0 || gait.FinishingSet || gait.SandBrake ? gait.Carry(mass,flow,platformDrop) : gait.LongStep(mass);
            serveSupport = gait.ServeSupport;
            if (shift.sqrMagnitude < 1e-10f) return Vector3.zero;
            var beforeCarry=hips.localPosition;
            // Solve from the desired centre back to the pelvis. Keep both
            // shoe paths in court space, including the planted support foot.
            var goal = mass+shift;
            float free = gait.KneeRelease;
            int passes = gait.ServeCoast ? 3 : 2;
            for (int pass=0;pass<passes;pass++)
            {
                var motion = 1.17f*(goal-mass);
                var leftTuck = Vector3.zero;
                var rightTuck = Vector3.zero;
                for (int i=0;i<2;i++)
                {
                    var limb = limbs[i];
                    var ankle = limb.calf.localPosition+limb.calf.localRotation*Vector3.up*limb.calf.localScale.y;
                    var axis = limb.thigh.localPosition-ankle;
                    var reach = axis+motion;
                    // On the long approach stride, finish extending the
                    // unweighted shin as the hips catch up. Letting the leg
                    // lock early would kick the chest backwards in midair.
                    if (i==1 && pass==0 && free>0)
                    {
                        float stretch = Mathf.Max(0,reach.magnitude-.797f);
                        rightTuck = reach.normalized*(stretch-.037f*(1-Mathf.Exp(-stretch/.037f)))*free;
                        reach -= rightTuck;
                    }
                    // Once the toe is off the floor it cannot pull the
                    // torso out of a free arc. Fold that leg under the hip.
                    if (pass==0)
                    {
                        float roomToFold = gait.FreeStride(i);
                        if (roomToFold>0)
                        {
                            float stretch = Mathf.Max(0,reach.magnitude-.823f);
                            var tuck = reach.normalized*(stretch-.014f*(1-Mathf.Exp(-stretch/.014f)))*roomToFold;
                            if (i==0) leftTuck=tuck;
                            else rightTuck=tuck;
                            reach -= tuck;
                        }
                    }
                    // Share the remaining knee excursion smoothly. A hard
                    // stop at full reach jolts the spine just before landing.
                    float room = Mathf.Max(.001f,.847f-axis.magnitude);
                    float blend = .68f*room;
                    float over = reach.magnitude-(.847f-blend);
                    if (over>0) motion -= reach.normalized*(over-blend*(1-Mathf.Exp(-over/blend)));
                }
                TranslatePose(motion,false);
                for (int i=0;i<2;i++)
                {
                    var limb = limbs[i];
                    var anchored = motion-(i==1 ? rightTuck : leftTuck);
                    var ankle = limb.calf.localPosition+limb.calf.localRotation*Vector3.up*limb.calf.localScale.y-anchored;
                    var hip = limb.thigh.localPosition;
                    var pole = hips.localRotation*new Vector3((i*2-1)*.17f,0,1);
                    var knee = (hip+ankle)*.5f+GaitMotion.HingeOffset(ankle-hip,pole);
                    Segment(limb.thigh,hip,knee);
                    Segment(limb.calf,knee,ankle);
                    limb.shoe.localPosition -= anchored;
                }
                mass = BodyCentre();
            }
            gait.ReleaseFromSupport(mass-goal);
            return hips.localPosition-beforeCarry;
        }
    }
}
