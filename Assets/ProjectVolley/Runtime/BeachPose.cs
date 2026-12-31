using UnityEngine;

namespace ProjectVolley
{
    internal enum BeachAction { Ready, Hold, Serve, Pass, Dive, Set, Spike, Tip, Block, HighPass }

    // One controller per player. Movement, ball flight and touch decisions live
    // in the match, never inside a renderer. All clocks use simulation seconds.
    internal sealed class BeachPose
    {
        internal AthleteView Body { get; }
        internal Vector3 Head => Body.HeadPoint;
        internal bool Planted => gait.landed;
        internal bool lowReceive;
        internal Vector3 LeftHand => Body.BeachPalm(0);
        internal Vector3 RightHand => Body.BeachPalm(1);
        internal Vector3 LeftElbow => Body.BeachElbow(0);
        internal Vector3 RightElbow => Body.BeachElbow(1);

        // The match supplies the motor's position and speed. We only need
        // its state as input to the training court's support-foot solver.
        private readonly PlayerMotor motor=new PlayerMotor(null);
        private readonly GaitMotion gait=new GaitMotion(sand:true);
        private const float Dt=TrainingTrial.Dt;
        private int step;
        private float stride, moving, flight, landing, load, held, airTime,descent;
        private bool airborne,blockJump,plantedDive,carryingSwing;
        private Vector3 balance;
        private float slowLift,settingSide,sideVelocity;
        internal bool allowCrownSet,quickDelivery;
        private float approach,tossTime,strokeStamp,loadAt,strokeLoad,arcRate;
        private float driveClock,plantSpan,plantDepth,swingAdvance,swingAdjustedAt;
        private float driveSpan,startCentre,startRate,previousCentre,previousRate;
        private BeachAction last;
        private float previousAge,previousYaw,pivot,entryTime,entryDuration;
        private Vector3 diveLine,aimPoint;
        private float diveYaw,diveDelay,diveLead,diveRest;
        internal static float DiveRest(float speed) => Mathf.Clamp((speed-3.35f)*.044f,-.115f,.108f);
        private AthleteView.PowerStroke stroke;
        internal bool CanDriveDive(float age) =>
            last!=BeachAction.Dive || !plantedDive || Body.BeachDiveSupport(age);

        internal BeachPose(Transform parent, Shader lit, int id)
        {
            Body=new AthleteView(parent,lit,id);
            Reset(Vector3.zero,id<2 ? 0 : 180);
        }

        internal void SetFirstPerson(bool firstPerson) => Body.SetFirstPerson(firstPerson);

        internal void Reset(Vector3 feet,float yaw)
        {
            lowReceive=false;
            Body.ResetArticulation();
            Body.ResetNetArms();
            Body.ResetSpacing();
            Body.ResetFlight();
            Body.ResetStrikeSocket();
            motor.Reset();
            gait.Reset(feet,yaw);
            stride=moving=flight=load=held=airTime=descent=0;
            step=0;
            landing=1;
            airborne=blockJump=plantedDive=carryingSwing=false;
            approach=0;
            driveClock=-.12f;
            plantSpan=plantDepth=swingAdvance=0;
            driveSpan=previousRate=0;
            tossTime=2;
            last=BeachAction.Ready;
            previousAge=-1;
            previousYaw=yaw; pivot=0;
            entryTime=entryDuration=0;
            stroke=default;
            strokeLoad=0;
            Body.Pose(feet,yaw,Vector3.zero,true,.27f,0,0,false,receiveReady:true);
            Body.FinishArticulation(step,beach:true);
            Body.TrackChase(step);
        }

        // A struck ball takes momentum from the swinging arm. Account for
        // its component along the stroke using a reduced forearm/hand mass.
        // The hand always travels forwards through the arc. Recover the
        // small timing offset gradually, before the pose blends to rest.
        internal const float BallMass=.27f,SwingMass=.97f;
        internal void TransferPower(Vector3 surfaceVelocity,Vector3 change,float shotYaw)
        {
            if(last==BeachAction.Serve && !stroke.Active)
                BeginFollow(false,previousAge,shotYaw,Vector3.zero);
            const float ballMass=BallMass,effectiveMass=SwingMass;
            float projected=Vector3.Dot(change,surfaceVelocity)/Mathf.Max(9f,surfaceVelocity.sqrMagnitude);
            strokeLoad=Mathf.Clamp(ballMass/effectiveMass*projected,0,.44f);
            loadAt=stroke.Active ? Mathf.Max(0,previousAge-strokeStamp) : 0;
        }

        private float SwingTime(float elapsed)
        {
            if(!stroke.Active || elapsed<=loadAt)return elapsed;
            float t=elapsed-loadAt;
            float delay=.079f*strokeLoad*(1-Mathf.Exp(-t/.079f));
            float clock=elapsed-delay*(1-Fade(t,.065f,.31f));
            if(!stroke.serve && arcRate==1)return clock;
            // Match the angular velocity on the first frame, including
            // slower standing serves. Recover the small phase difference
            // over the long arc as the arm comes to rest at the waist.
            float advance=clock-loadAt;
            return clock+(arcRate-1)*.112f*(1-Mathf.Exp(-advance/.112f))*
                (1-Fade(advance,.16f,.46f));
        }

        private static float Fade(float t,float a,float b) =>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        // Negative age is the approach to contact. Target is the predicted
        // WORLD ball centre, retained at contact through the follow-through.
        internal void Tick(Vector3 feet,Vector3 velocity,float yaw,Vector3 ball,
            BeachAction action,float age,Vector3 target,bool firstPerson,float crouch=0,float launchIn=-1,
            Vector3 eyeDirection=default,float attackIn=-1,float arrival=14,float toLand=0,float shotYaw=0,float platformDrive=0,float platformTurn=0,float servePace=1)
        {
            bool grounded=feet.y<=0;
            bool start=action!=last || previousAge-age>.12f;
            if (start) {stroke=default;strokeLoad=0;}
            bool dig=action==BeachAction.Dive;
            Body.releasingPlatform=action==BeachAction.Pass && age>.015f;
            bool spike=action==BeachAction.Spike;
            bool tip=action==BeachAction.Tip;
            bool hit=spike || tip || action==BeachAction.Serve;
            bool block=action==BeachAction.Block;
            bool setting=action==BeachAction.Set || action==BeachAction.HighPass;
            // A new contact replaces the forecast in the match record.
            // Reaching again for that corrected point *after* impact would
            // jump the arms sideways in a single frame. Keep the pre-hit
            // stroke, but allow a held block to follow player adjustments.
            if (start || step==0 || action==BeachAction.Hold || action==BeachAction.Ready)
                aimPoint=target;
            else if (age<-.038f || block && age<=.001f)
                aimPoint=Vector3.MoveTowards(aimPoint,target,Dt*3.2f);
            target=aimPoint;
            // A prepared spike already has a moving backswing when the
            // button commits the actual contact time. Absorb a small change
            // of schedule over the draw, leaving the strike clock intact.
            float actionAge=age;
            float advance=age-previousAge-Dt;
            bool adjust=spike && !start && age<-.085f && previousAge<0 &&
                (advance>.003f && advance<=.041f || age<previousAge-.002f);
            if(start || !spike) swingAdvance=0;
            if(adjust)
            {
                swingAdjustedAt=age;
                // A later forecast would rewind the guide wrist through
                // the pose it just left. Keep its previous rate on entry
                // and use the remaining draw to slow the arms together.
                // Bound the delay so the eased clock never runs backwards.
                float span=Mathf.Min(.106f,-.024f-age);
                swingAdvance=Mathf.Max(advance,-.62f*span);
            }
            if(swingAdvance!=0)
            {
                float end=swingAdvance>0 ? Mathf.Min(-.052f,swingAdjustedAt+.093f) :
                    Mathf.Min(-.024f,swingAdjustedAt+.106f);
                age-=swingAdvance*Fade(age,end,swingAdjustedAt);
                if(actionAge>=end)swingAdvance=0;
            }
            // Committing a prepared pass can move the meeting point
            // lower and later without changing the action. Carry the
            // closing forearms into that new reach instead of replaying
            // the open stance at the beginning of the pass.
            bool laterPass=!start && action==BeachAction.Pass && previousAge<0 &&
                previousAge-actionAge>.015f;
            bool retimed=laterPass || !start && !adjust && previousAge<0 && actionAge-previousAge>.025f;
            if ((start || retimed) && step>0)
            {
                // A late click, block or cancelled preparation must start at
                // the visible joints, not at an already-raised contact pose.
                float lead=action==BeachAction.Serve ? .308f : hit ? .332f : setting ? .248f : block ? .49f :
                    action==BeachAction.Pass ? .17f : dig ? .29f : 0;
                bool leave=last!=BeachAction.Ready && last!=BeachAction.Hold &&
                    previousAge<(last==BeachAction.Pass ? .22f : last==BeachAction.Block ? .24f :
                        last==BeachAction.Dive ? 1.44f : last==BeachAction.Set ? .53f : .40f);
                if ((lead>0 && age>-lead) || leave)
                {
                    Body.StartBeachEntry(laterPass || last==BeachAction.Block && setting,airborne && !grounded,airTime);
                    entryTime=0;
                    entryDuration=laterPass ? Mathf.Clamp(-actionAge-.038f,.064f,.116f) :
                        retimed ? .064f : action==BeachAction.Ready ? .185f :
                        tip && !grounded && age>-.155f ? .142f : hit ? .116f : setting || block ? .124f : dig ? .145f : .091f;
                }
            }
            if(start) slowLift=action==BeachAction.Pass ? Fade(arrival,12.5f,7.75f) :
                setting ? Fade(arrival,5.0f,2.0f) : 0;
            // A running defender raises the platform before the ball
            // reaches the upper arm. Keep the ordinary low dig unchanged.
            float brace=Fade(target.y-feet.y,1.08f,1.33f)*Fade(BeachMatch.Flat(velocity).magnitude,2.6f,4.7f);
            float pass=action==BeachAction.Pass ? Fade(age+brace*.067f,-.17f,-.018f)*Fade(age,.24f,.05f) : 0;
            // The set gives the attacker time to sweep both hands behind
            // the hips before the jump command. Follow the actual plant
            // once it starts, and abandon the draw if the player stays down.
            bool winding=attackIn>=0 && (action==BeachAction.Ready || spike || tip);
            // A loaded approach holds the backswing until takeoff.
            // Letting it fade with ETA would reverse both arms on release.
            float expected=!winding ? 0 : !grounded || launchIn>=0 || crouch>.32f && attackIn<.8f ? 1 :
                Fade(attackIn,.812f,.578f)*Fade(attackIn,.288f,.45f);
            approach=Mathf.MoveTowards(approach,expected,Dt*6.5f);
            bool draw=(spike || tip) && approach>.001f;
            float leadTime=action==BeachAction.Serve ? .30f : draw ? Mathf.Lerp(.24f,.332f,approach) : .24f;
            float lower=Mathf.Lerp(.508f,.37f,Fade(BeachMatch.Flat(velocity).magnitude,1.3f,4.8f));
            float net=hit ? Fade(age,-leadTime,-.123f)*Fade(age,.48f,.209f) :
                block ? Fade(age,-.49f,-.253f)*Fade(age,.27f,.065f) :
                setting ? Fade(age,-.248f,-.048f)*Fade(age,lower,.12f) : 0;
            // Preserve the order of the gym dive's contacts. Pressure must
            // leave the palms, and the pelvis must lift, before a foot can
            // step underneath. Compressing only the recovery blend lets
            // the ankle pass through the hip and reverses the knee pole.
            float saving=0,recover=age;
            if(dig)
            {
                if(start)
                {
                    plantedDive=false;
                    diveLine=BeachMatch.Flat(target-feet).normalized;
                    if(diveLine.sqrMagnitude<.1f) diveLine=BeachMatch.Face(yaw);
                    diveYaw=Mathf.Atan2(diveLine.x,diveLine.z)*Mathf.Rad2Deg;
                    diveLead=.427f;
                    diveDelay=0;
                }
                if(!plantedDive && age>-diveLead)
                {
                    // An early command can span several more strides. Time
                    // the last step from the visible pose on this tick.
                    diveLead=Mathf.Max(Dt-age,Body.BeachDiveLead());
                    diveDelay=Mathf.Max(0,diveLead+age-Dt);
                }
                if(age<0) diveRest=DiveRest(BeachMatch.Flat(velocity).magnitude);
                recover-=diveDelay*Fade(age,1.27f,.36f)+diveRest*Fade(age,.22f,.58f);
                if(recover>.22f) recover=.22f+(recover-.22f)*(1.35f/1.05f);
                saving=Fade(recover,-diveLead,0)*Fade(recover,1.57f,.99f);
                // One continuous facing from the plant through the brace.
                // Turn back to the court only as the feet take the load.
                var heading=Mathf.LerpAngle(diveYaw,yaw,Fade(recover,.87f,1.55f));
                // Ease off the initial turn before the wrists extend. A
                // hard stop in yaw also stops both hands at arm's length.
                float remaining=Mathf.Abs(Mathf.DeltaAngle(previousYaw,heading));
                float rateLimit=Mathf.Lerp(Mathf.Min(460,24*remaining),460,Fade(recover,.08f,.28f));
                yaw=Mathf.MoveTowardsAngle(previousYaw,heading,Dt*rateLimit);
            }
            bool holding=action==BeachAction.Hold;
            tossTime=holding ? 0 : tossTime+Dt;
            float free=tossTime-BeachMatch.LiftTime;
            held=holding && step==0 ? 1 : Mathf.MoveTowards(held,holding || free<=.045f ? 1 : 0,Dt*4.7f);
            if(grounded) balance=Vector3.zero;
            var local=Quaternion.Euler(0,-yaw,0)*(target-feet-balance);
            if (grounded==airborne) Body.StoreBeachTransition();
            Body.RememberBeachArms(step>0);
            if(!grounded)local=Body.BeachAim(local);
            // Choose the reaching shoulder on the way in. A turn or an
            // overrun after the contact must not raise the other hand.
            if(start || step==0)settingSide=sideVelocity=0;
            if(setting && age<0)
            {
                // A running setter can cross the line of the ball
                // during the draw. Choose the side from the remaining
                // stride as well as the current shoulder position.
                var drift=Quaternion.Euler(0,-yaw,0)*velocity;
                float x=local.x-Mathf.Clamp(drift.x*Mathf.Min(-age,.13f),-.304f,.304f)*
                    Fade(local.z,.166f,-.158f);
                float width=Mathf.Abs(x);
                float single=Mathf.Max(Fade(width,.306f,.439f),
                    Fade(local.z,.066f,-.105f)*Fade(width,.103f,.218f));
                // Get the near hand above the temple early on a pass
                // arriving across the shoulder. The far hand stays in front.
                if(allowCrownSet && action==BeachAction.Set)
                    single=Mathf.Max(single,Fade(local.z,.24f,.055f)*Fade(width,.10f,.237f));
                settingSide=Mathf.SmoothDamp(settingSide,Mathf.Sign(x)*single,
                    ref sideVelocity,.045f,12,Dt);
            }
            else if(setting && age<.18f && Mathf.Abs(sideVelocity)>.0001f)
            {
                // Brake the reaching arm continuously across release.
                // The other hand cannot take over after contact.
                const float decay=.021f;
                float tail=sideVelocity*Mathf.Exp(-Dt/decay);
                float coast=settingSide+(sideVelocity-tail)*decay;
                settingSide=settingSide>0 ? Mathf.Clamp01(coast) : -Mathf.Clamp01(-coast);
                sideVelocity=tail;
            }
            if (!grounded)
            {
                airborne=true;
                if(block) blockJump=true;
                landing=1;
                descent=Mathf.Max(0,-velocity.y);
                airTime=launchIn<=0 && launchIn>-.99f ? -launchIn : airTime+Dt;
            }
            else
            {
                // This last simulation interval can include both the end
                // of free fall and the first milliseconds of absorption.
                if(airborne)
                {
                    landing=-Dt*Mathf.Clamp01(-velocity.y/Mathf.Max(.1f,descent));
                    gait.Reset(feet,yaw);
                    Body.CatchSandFeet(gait,BeachMatch.Flat(velocity)*(-landing));
                }
                landing+=Dt;
                airborne=false;
                blockJump=false;
                airTime=0;
            }
            // Crouch on impact after the feet have reached the sand. Do not
            // move a held stance back to its full height in a single frame.
            flight=Fade(feet.y,0,.16f);
            float impactLoad=Fade(landing,0,.101f)*Fade(landing,.346f,.101f);
            float depth=Mathf.Lerp(.285f,.11f,held);
            float offset=Fade(Mathf.Abs(local.x),.095f,.356f);
            if (pass>0)
                depth=Mathf.Lerp(depth,Mathf.Clamp(.438f+.132f*offset+1.15f*(.90f-local.y),.08f,.94f),pass);
            if(pass>0) depth+=slowLift*pass*(.215f-.37f*Fade(age,-.089f,.055f));
            // Begin the leg drive while the hands rise. The setter needs
            // time to coast up against gravity before reaching full height.
            float extend=setting ? Fade(age,-.281f,.038f)*Fade(age,lower,.117f) :
                net*Fade(age,-.145f,-.014f);
            depth=Mathf.Lerp(depth,0,extend);
            depth=Mathf.Lerp(depth,.65f,saving);
            depth=Mathf.Max(depth,Mathf.Max(Mathf.Clamp01(crouch),.63f*impactLoad));
            if(step==0) load=depth;
            load=Mathf.MoveTowards(load,depth,Dt*8);
            motor.Feet=feet;
            motor.Yaw=yaw;
            motor.Velocity=Vector3.ProjectOnPlane(velocity,Vector3.up);
            // Accelerate upwards while the soles still support the body.
            // The motor starts its airborne parabola at toe-off, so don't
            // keep the deepest squat until the feet are already off the sand.
            // Start at the actual loaded posture. Jump release must not
            // skip the first part of a fixed leg or shoulder curve.
            bool planted=grounded && launchIn>=0 && toLand>0;
            if (!planted) driveSpan=0;
            else if (driveSpan==0)
            {
                driveSpan=launchIn+Dt;
                startCentre=Body.BodyCentre().y;
                startRate=Mathf.Clamp(previousRate,-.95f,.53f);
            }
            if(!planted)plantSpan=0;
            else if(plantSpan==0 && launchIn<=Mathf.Lerp(.084f,.154f,Fade(load,.33f,1)))
            {
                plantSpan=Mathf.Max(launchIn,Dt);
                plantDepth=load;
            }
            float extension=plantSpan>0 ? Mathf.InverseLerp(plantSpan,0,launchIn) : 0;
            motor.Crouch=grounded ? plantSpan>0 ? plantDepth*(1-extension*extension) : load : 0;
            motor.Grounded=grounded;
            float speed=motor.Speed;
            stride+=speed*Dt*3.45f;
            float run=grounded ? Fade(speed,.065f,1.86f) : 0;
            moving=Mathf.MoveTowards(moving,run,Dt*8);
            // Sliding on the chest is not another running stride. Rebase
            // both footprints during the brace, before the first push away.
            // Once the recovery steps have started, a stop has to
            // finish on their footprints. Reapplying the prone reset
            // at zero speed would teleport both shoes to the idle pose.
            bool braced=dig && recover>.6f && recover<1.30f;
            gait.Tick(motor,yaw,Dt,recovering:braced,turnInPlace:grounded && !dig,
                allowRedirect:true,sandJump:launchIn,receive:action==BeachAction.Pass);
            float playing=Mathf.Max(Mathf.Max(net,pass),Mathf.Max(held,saving));
            float arms=moving*(1-playing)*(1-flight)*(1-impactLoad);
            // A stationary pivot still needs a support foot. Let the gait
            // solver finish shifting weight even as horizontal speed falls.
            float rate=Mathf.Abs(Mathf.DeltaAngle(previousYaw,yaw))/Dt;
            previousYaw=yaw;
            float turn=grounded && !dig && !hit && !block && pass<=0 ? Fade(rate,9,60) : 0;
            pivot=Mathf.MoveTowards(pivot,turn,Dt*(turn>pivot ? 11 : 3.8f));
            float feetWeight=Mathf.Max(gait.SandSupport,Mathf.Max(moving,pivot*(1-playing)));
            float legs=feetWeight*(1-saving)*(1-flight)*(1-impactLoad);
            if(dig && saving>0 && !plantedDive)
            {
                // Save the *last moving stride* at the start of the plant.
                // The match may have announced the dive several ticks ago.
                plantedDive=true;
                Body.PlantBeachDive(diveLine,(feet-Body.Root.position)/Dt,diveLead);
            }
            // Use the dedicated stride for the moving joints. Keep the
            // calibrated pass pose and moving shoulder support independent.
            var drive=grounded ? motor.Velocity*(1-moving) : velocity;
            float side=Mathf.Clamp(local.x+.022f,-.32f,.32f);
            float platform=Mathf.Clamp(local.y-.181f+.262f*Fade(local.y,1.09f,1.35f)+brace*.16f+age*1.80f+.146f*slowLift*(Fade(age,-.097f,.060f)-.5f)
                +.066f*platformDrive*(Fade(age,-.085f,.085f)-.5f),.31f,1.45f+.10f*brace);
            if(lowReceive && action==BeachAction.Pass)
            {
                // Keep the wrists below the descending centre. Lifting
                // through chest height presents fingertips to the ball
                // before either forearm can support the upward pass.
                // A retreating defender meets a fast ball higher up the
                // forearms. Keep the rising brace for that jammed pass.
                float retreat=-Vector3.Dot(velocity,BeachMatch.Face(yaw));
                float rise=Fade(retreat,.48f,2.1f)*Fade(local.y,1.20f,1.45f);
                platform=Mathf.Lerp(Mathf.Clamp(local.y-.175f+age*1.65f,.31f,1.21f),platform,rise);
            }
            float cushion=Fade(age,.003f,.065f)*Fade(age,.178f,.069f)*pass*.58f;
            // A hitter transfers weight into the target on the downswing.
            // A setter or blocker stays much more upright under the ball.
            float reach=hit ? Mathf.Lerp(-.10f,.18f,Fade(age,-.139f,.01f)) : -.32f;
            // The beach motor has already taken the player to the ball.
            // Keep the near shoulder behind the platform, rather than
            // adding the indoor drill's second, pre-planned lateral step.
            float flank=.23f*pass*offset*Mathf.Sign(side);
            Body.Pose(feet,yaw,drive,grounded,motor.Crouch,pass,stride,firstPerson,
                platformHeight:platform,platformSide:side,extendedKnee:block ? 170 : 157,
                cushion:cushion,loadForward:reach*net-.08f*pass,blockFlight:block || blockJump ? airTime : -1,
                sideReach:flank,receiveReady:true);
            if (legs>0 || grounded && gait.SandBrake && saving<=0)
            {
                // On the first chase after a jump the arms may still be
                // settling when the next running step leaves the sand.
                // Let the stride carry the mass even during that overlap.
                float coast=grounded && action==BeachAction.Ready && !planted && impactLoad>0 ?
                    moving*Fade(landing,.207f,.265f) : 0;
                Body.ApplyGait(gait,arms,legs,0,coast,0,0);
            }
            if(pass>0) Body.SteerPlatform(platformTurn*3.14f*pass);
            Body.ResetStrikeSocket();
            float preSwing=(draw ? Fade(age,-.114f,-.155f) :
                action==BeachAction.Ready ? 1 : 0)*Fade(approach,0,1);
            float phase=grounded ? planted ? Mathf.Max(-.12f,-launchIn) : -.12f : airTime;
            // A late plant leaves less air time before contact. Lift the
            // arms during the final step instead of rushing the entire
            // backswing into the first few airborne ticks.
            bool anticipate=winding && grounded && (planted || crouch>.32f);
            if(anticipate)phase=Mathf.Max(phase,Mathf.Min(.108f,.287f-attackIn));
            // Braking near the net can postpone toe-off by another step.
            // Let the arms swing through that extra support, then ease them
            // back onto the flight clock without a reverse swing.
            if(planted && winding && launchIn<=Dt*1.01f && phase<=driveClock+.0001f)
                driveClock+=Mathf.Max(0,Mathf.Min(Dt,.032f-driveClock));
            else if(!grounded && driveClock+Dt>phase && carryingSwing)
                driveClock=Mathf.MoveTowards(driveClock+Dt,phase,Dt*.28f);
            else driveClock=grounded && !planted && !anticipate ? -.12f :
                Mathf.MoveTowards(driveClock,phase,Dt*1.18f);
            if(grounded)carryingSwing=preSwing>.01f;
            if(preSwing>0)
                Body.BeachJumpDrive(driveClock,preSwing);
            if (held>0)
            {
                // The guide hand continues upwards briefly after the toss.
                float rise=BeachMatch.LiftHeight+.114f*(1-Mathf.Exp(-Mathf.Max(0,free)/.024f));
                var centre=holding ? local : free<=.0001f ? Quaternion.Euler(0,-yaw,0)*(ball-feet) :
                    BeachMatch.Offset(BeachAction.Hold)+Vector3.up*rise;
                Body.HoldBeachBall(Fade(held,0,.62f),centre);
            }
            float tossing=holding || tossTime>=1.16f ? 0 :
                action==BeachAction.Serve ? Fade(age,-.105f,-.158f) :
                action==BeachAction.Ready ? Fade(tossTime,1.16f,.80f) : 0;
            if(tossing>0) Body.BeachTossFollow(tossTime,tossing);
            // A late service can start after the scheduled weight transfer.
            // Bring the toes and centre of mass in with the actual posture.
            float serviceEntry=action==BeachAction.Serve && entryTime<entryDuration ?
                Mathf.Lerp(1,Fade(entryTime+Dt,0,.098f),Fade(age-entryTime,-.25f,-.173f)) : 1;
            if (dig)
            {
                Body.StretchForSave(SaveMotion.Dive,diveLine,saving,recover,Fade(recover,.735f,1.188f),
                    0,0,1,1.5f-recover,beach:true);
                if(saving>0) Body.CarryBeachShoulders(recover);
            }
            else if (block || setting)
                Body.BeachOverhead(local,age,net,block,slowLift,settingSide,quickDelivery);
            else if (hit)
            {
                if (action==BeachAction.Serve && grounded)
                    Body.BeachToeRoll(Fade(age,-.16f,.01f)*Fade(age,.23f,.035f)*(1-moving)*serviceEntry);
                // Let a late approach change the shoulder arc while the
                // feet are still planted. Switching arcs at toe-off
                // would advance both wrists by a whole backswing.
                float standing=planted ? Fade(launchIn,0,.124f) : grounded ? 1 : 0;
                Body.BeachSwing(local,age,net,tip,action==BeachAction.Serve,airTime,stroke,leadTime,SwingTime(age-strokeStamp),shotYaw,standing,servePace);
            }
            if(tossing>0) Body.BeachGuideToss(free,tossing);

            // Blend the corrected target, since the entry snapshot
            // already includes the prior bend of the wrist.
            Body.FoldBeachReach(grounded && action==BeachAction.Pass,grounded && dig,age,recover,
                grounded ? arms : 0,grounded ? moving : 0,grounded && action==BeachAction.Serve);
            if (entryTime<entryDuration)
            {
                entryTime+=Dt;
                Body.BlendBeachEntry(Fade(entryTime,0,entryDuration),grounded,dig);
            }
            Body.NarrowGuard(block);
            if (airborne || landing<.101f)
                Body.BlendBeachTransition(airborne,airborne ? airTime : landing,descent,carryingSwing,block || blockJump);
            // A requested dive may still be waiting for the last step.
            // Keep the landing anchors until the save has captured them.
            if(grounded && landing<.695f && !(dig && plantedDive) && !planted)
                Body.FollowSandFeet(gait,landing,descent);
            bool diving=dig && saving>0;
            if(!diving) Body.AlignBeachAnkles(false,0);
            if(grounded && !dig && legs>0) Body.ClearSandKnees(legs);
            if(grounded && action==BeachAction.Ready)
            {
                Body.StepOverToes(null);
                if(legs>0 && !planted && landing>=.695f)Body.FollowBeachShins(false);
                Body.ClearRunningHand(arms);
            }
            float earRoom=tip ? .042f*Fade(age,-.089f,.061f)*Fade(age,.269f,.143f) :
                spike ? .023f*Fade(age,-.186f,-.041f)*Fade(age,.208f,.083f) : 0;
            if(setting && !block)Body.RaisePastChin(age);
            Body.MakeRoomForArm(earRoom,setting || block);
            if(diving)
            {
                Body.BalanceBeachDive(recover);
                Body.FollowBeachShins(true);
                Body.SettleBeachDiveArms(recover);
            }
            if(!grounded)balance=Body.BalanceBeachFlight(airTime,toLand,block || blockJump);
            else if(driveSpan>0)
                Body.FinishBeachDrive(startCentre,startRate,driveSpan,launchIn,(toLand-launchIn)*4.905f);
            if(grounded && action==BeachAction.Serve && !planted)
                Body.StandingService(age,Fade(speed,1.3f,.05f)*serviceEntry);
            if(setting)
            {
                // Keep tracking elevation. Near the forehead the incoming
                // ball can cross the eye line, so lead the gaze into the set.
                var rel=ball-Head;
                var ahead=BeachMatch.Face(yaw)*Mathf.Max(.22f,BeachMatch.Flat(rel).magnitude);
                ball=Vector3.Lerp(ball,Head+ahead+Vector3.up*rel.y,
                    Fade(age,-.196f,-.044f)*Fade(age,.33f,.16f));
            }
            if(eyeDirection.sqrMagnitude>.01f && saving<=.48f)
            {
                var localEye=Body.Root.InverseTransformDirection(eyeDirection);
                float pitch=-Mathf.Atan2(localEye.y,BeachMatch.Flat(localEye).magnitude)*Mathf.Rad2Deg;
                float yawOffset=Mathf.Atan2(localEye.x,localEye.z)*Mathf.Rad2Deg;
                Body.LookAround(yawOffset,pitch,1);
            }
            else
            {
                Body.LookAtBall(ball,saving>.48f);
                // The neutral gaze fades when the ball passes the shoulder.
                // During a turn, keep following a lateral ball to the neck
                // limit. A ball directly behind offers no clear turning side.
                if(!dig)
                {
                    var rel=Body.Root.InverseTransformDirection(ball-Head);
                    float follow=Fade(rel.z,.12f,-.24f)*Fade(Mathf.Abs(rel.x),.078f,.42f);
                    if(follow>0)
                    {
                        float pitch=-Mathf.Atan2(rel.y,BeachMatch.Flat(rel).magnitude)*Mathf.Rad2Deg;
                        Body.LookAround(54*Mathf.Sign(rel.x),.73f*pitch,follow);
                    }
                }
            }
            // The server starts with the ball already in the palm. There
            // is no transition from a previous rally's ready hand.
            Body.FinishArticulation(step==0 && holding ? 0 : step+1,beach:true);
            step++;
            Body.SettleBeachGaze(step==1);
            float finishedY=Body.BodyCentre().y;
            previousRate=grounded && step>1 ? (finishedY-previousCentre)/Dt : 0;
            previousCentre=finishedY;
            if (!dig || saving<=0) Body.TrackChase(step);
            // Preserve the chosen shoulder speed until a serve really
            // touches the ball. A whiff still completes the same arc.
            if(!stroke.Active && (spike && age>=-.0001f || action==BeachAction.Serve && age>=.027f))
                BeginFollow(spike,age,shotYaw,velocity,servePace);
            last=action;
            previousAge=actionAge;
        }

        private void BeginFollow(bool spike,float age,float shotYaw,Vector3 velocity,float pace=1)
        {
            stroke=Body.CapturePower(false,!spike,0,shotYaw);
            // Preserve the softer roll-shot tempo across the contact pose.
            // A full-speed follow-through would chase the slower outgoing
            // ball and strike it a second time with the leading fingers.
            arcRate=spike ? (pace<=BeachMatch.RollPace ? pace : 1f) : Body.ServiceArcRate(stroke);
            if(airborne)Body.UnwindBeachStroke(ref stroke);
            stroke.carry=spike;
            strokeStamp=age;
            // The gym assumes the net is ahead in +Z. The beach swing
            // solves clearance in either direction after a side change.
            stroke.clearanceWeight=0;
            if(spike)Body.StartBeachSweep(ref stroke,velocity);
        }
    }

    public sealed partial class AthleteView
    {
        internal Vector3 BeachPalm(int i) => limbs[i].hand.TransformPoint(Vector3.forward*.065f);
        internal Vector3 BeachElbow(int i) => limbs[i].fore.position;

        private Vector3 flightOffset,flightRecoil,spinImpulse,turnCorrection;
        private Vector3 pushOffset,naturalOffset,brakeVelocity;
        private readonly Vector3[] beachUpper=new Vector3[2],beachFore=new Vector3[2];
        private bool coastEntry;

        internal void RememberBeachArms(bool havePose)
        {
            for(int i=0;i<2;i++)
            {
                var l=limbs[i];
                beachUpper[i]=havePose ? l.fore.localPosition-l.upper.localPosition : Vector3.zero;
                beachFore[i]=havePose ? l.hand.localPosition-l.fore.localPosition : Vector3.zero;
            }
        }

        private void TakeBeachSnapshot(Support pose)
        {
            pose.Read(this);
            for(int i=0;i<2;i++)
            {
                pose.links[i].priorUpper=beachUpper[i];
                pose.links[i].priorFore=beachFore[i];
            }
        }
        private Quaternion correctionRotation;
        private Vector3 pivotCentre;
        internal Vector3 BeachAim(Vector3 point) =>
            pivotCentre+Quaternion.Inverse(correctionRotation)*(point-pivotCentre);
        internal void UnwindBeachStroke(ref PowerStroke stroke)
        {
            // The shoulder lives in the trunk frame. Store arm vectors in
            // their unbalanced frame, so the next step adds the turn once.
            var inverse=Quaternion.Inverse(correctionRotation);
            stroke.arm=inverse*stroke.arm;
            stroke.hand=inverse*stroke.hand;
            stroke.bend=inverse*stroke.bend;
        }

        internal void BeachRecoil(Vector3 impulse,Vector3 point,float tail)
        {
            if (root.position.y<=0) return;
            var arm=point-root.TransformPoint(BodyCentre());
            flightRecoil+=impulse;
            flightOffset+=impulse*tail;
            spinImpulse+=Quaternion.Inverse(launchPose.facing)*Vector3.Cross(arm,impulse);
        }

        // Integrate a finite support impulse. A short unweighting phase
        // lets the legs accept the last stride, then force rises, holds
        // and fades at the toes. Its duration follows the actual height
        // still to be gained, rather than a fixed crouch animation.
        internal void FinishBeachDrive(float initial,float rate,float span,float left,float launchSpeed)
        {
            const float sink=8.6f;
            float impulse=launchSpeed-rate+sink*span;
            float rise=.992f-initial-rate*span+.5f*sink*span*span;
            float width=Mathf.Clamp(2*rise/impulse,.37f*span,span);
            float time=span-left;
            float u=Mathf.Clamp01(1-left/width);
            const float edge=.19f;
            float Curve(float x)
            {
                if(x<=0)return 0;
                float t=Mathf.Min(x,edge);
                return t*(3*x*(x-t)+t*t)/(6*edge);
            }
            float displacement=(Curve(u)-Curve(u-1+edge))/(1-edge);
            float y=initial+time*(rate-.5f*sink*time)+impulse*width*displacement;
            // Roll onto the forefoot before the knee runs out of reach.
            float uHeel=Mathf.Clamp01(1-left/.082f);
            float push=uHeel*uHeel*(1.6f-.6f*uHeel);
            if(push>0)
            {
                for(int i=0;i<2;i++)
                {
                    var foot=limbs[i].shoe;
                    var fwd=foot.localRotation*Vector3.forward;
                    float pitch=-Mathf.Asin(Mathf.Clamp(fwd.y,-1,1))*Mathf.Rad2Deg;
                    float roll=push*Mathf.Max(0,24-pitch);
                    var turn=foot.localRotation*Quaternion.Euler(roll,0,0);
                    var mark=foot.localPosition+.151f*(fwd-turn*Vector3.forward);
                    if(foot.localPosition.y-SoleHeight(i,foot.localRotation)<.008f)mark.y=SoleHeight(i,turn);
                    LandShoe(i,mark,turn,true,true);
                }
            }
            // The motor carries the full horizontal velocity in the air.
            // At toe-off the body must therefore finish moving relative
            // to it. Gradually absorb the residual arm and trunk motion
            // over the final planted steps, with no snap at release.
            var centre=BodyCentre();
            var offset=root.TransformDirection(centre);
            if(time<=TrainingTrial.Dt*1.1f)pushOffset=offset;
            else pushOffset+=Ramp(left,-.004f,.067f)*(offset-naturalOffset);
            naturalOffset=offset;
            centre=root.InverseTransformDirection(pushOffset);
            centre.y=y;
            BalanceOverFeet(centre,true);
        }

        internal Vector3 BalanceBeachFlight(float elapsed,float left,bool block)
        {
            var dt=TrainingTrial.Dt;
            var axes=Quaternion.Inverse(launchPose.facing)*root.rotation;
            var centre=BodyCentre();
            currentFlight.Read(this,centre,axes);
            var target=(block ? new Vector3(.012f,0,0) : new Vector3(.038f,.014f,.046f))+spinImpulse;
            // Accumulate rotations in the launch frame, with the external
            // moment transformed back to the pose that produced the inertia.
            // Adding three Euler angles independently couples a fast midair
            // shoulder turn into an unexpected pitch impulse.
            Quaternion Turn(Vector3 a) => a.sqrMagnitude>1e-12f ?
                Quaternion.AngleAxis(a.magnitude,a.normalized) : Quaternion.identity;
            var before=Turn(turnCorrection);
            var increment=currentFlight.Difference(priorFlight,Quaternion.Inverse(before)*target,sand:true);
            var tmp=currentFlight;currentFlight=priorFlight;priorFlight=tmp;
            var next=before*Turn(increment);
            var axis=new Vector3(next.x,next.y,next.z);
            float length=axis.magnitude;
            // atan2 preserves very small rotations, including the start of
            // a jump when acos(w) rounds the rotation to zero.
            turnCorrection=length>1e-7f ?
                axis*(2*Mathf.Rad2Deg*Mathf.Atan2(length,next.w)/length) : Vector3.zero;
            turnCorrection.x=Mathf.Clamp(turnCorrection.x,-19,19);
            turnCorrection.y=Mathf.Clamp(turnCorrection.y,-22,22);
            turnCorrection.z=Mathf.Clamp(turnCorrection.z,-12,12);
            var angles=turnCorrection*Ramp(left,.008f,.147f);
            var q=Quaternion.Inverse(axes)*Turn(angles)*axes;
            correctionRotation=q;
            pivotCentre=centre;
            SpinLink(hips,centre,q);
            SpinLink(trunk,centre,q);
            SpinLink(head,centre,q);
            for (int i=0;i<2;i++)
            {
                var l=limbs[i];
                SpinLink(l.shoulder,centre,q);SpinLink(l.upper,centre,q);SpinLink(l.fore,centre,q);
                SpinLink(l.hand,centre,q);SpinLink(l.thigh,centre,q);SpinLink(l.calf,centre,q);
                SpinLink(l.shoe,centre,q);
                palmOffset[i]=root.TransformDirection(q*root.InverseTransformDirection(palmOffset[i]));
            }
            flightOffset+=flightRecoil*dt;
            var desired=root.InverseTransformDirection(launchPose.centre+flightOffset);
            var shift=desired-centre;
            TranslatePose(shift,false);
            if(left<.13f || elapsed<.085f)
            {
                for(int i=0;i<2;i++)
                {
                    var foot=limbs[i].shoe;
                    var mark=foot.localPosition;
                    var rotation=foot.localRotation;
                    // Prepare a forefoot landing when the extended body
                    // would otherwise reach the sand after the motor.
                    float toe=Ramp(left,.13f,.032f)*Ramp(desired.y,.981f,1.063f);
                    if(toe>0)
                    {
                        var fwd=rotation*Vector3.forward;
                        float pitch=-Mathf.Asin(Mathf.Clamp(fwd.y,-1,1))*Mathf.Rad2Deg;
                        rotation*=Quaternion.Euler(toe*Mathf.Max(0,21-pitch),0,0);
                        mark+=.15f*(fwd-rotation*Vector3.forward);
                    }
                    float floor=SoleHeight(i,rotation);
                    mark.y=Mathf.Lerp(mark.y,floor,Ramp(left,.127f,.012f));
                    LandShoe(i,mark,rotation,true,true);
                }
                BalanceOverFeet(desired,true);
            }
            return root.TransformDirection(shift);
        }

        internal void StoreBeachTransition()
        {
            TakeBeachSnapshot(launchPose);
            brakeVelocity=flightRecoil;
            priorFlight.Read(this,BodyCentre(),Quaternion.identity);
            flightOffset=flightRecoil=turnCorrection=spinImpulse=Vector3.zero;
            correctionRotation=Quaternion.identity;
        }

        private readonly Vector3[] diveShoulders=new Vector3[2],diveShoulderStep=new Vector3[2];
        internal void PlantBeachDive(Vector3 line,Vector3 velocity,float lead)
        {
            float push=.115f+Mathf.Max(0,lead-.29f);
            float speed=velocity.magnitude;
            float vertical=chaseVelocity.y;
            beachPelvis=hips.rotation;
            PlantSave(line,velocity,velocity,push,lead,false,0);
            departSpeed=vertical;
            // With both feet loaded, let the one ahead of the pelvis
            // swing clear first. The other foot completes the push.
            float gap=Vector3.Dot(saveFeet[1].origin-saveFeet[0].origin,line);
            int front=gap>0 ? 1 : 0;
            float split=Ramp(Mathf.Abs(gap),.09f,.31f)*Ramp(speed,1.45f,.30f)*
                Ramp(Mathf.Max(saveFeet[0].height,saveFeet[1].height),.036f,.006f);
            for(int i=0;i<2;i++)
            {
                diveShoulders[i]=nextFrame.shoulders[i];
                diveShoulderStep[i]=Vector3.ClampMagnitude(diveShoulders[i]-lastFrame.shoulders[i],.004f);
                var foot=saveFeet[i];
                // Unload a trailing foot before the knee locks. Carry
                // the trunk through the whole push on the other leg.
                if(speed>0)
                {
                    var leg=limbs[i];
                    var axis=leg.shoe.TransformPoint(Vector3.up*.097f)-leg.thigh.position;
                    float along=Vector3.Dot(axis,velocity/speed);
                    float across=axis.sqrMagnitude-along*along;
                    float room=along+Mathf.Sqrt(Mathf.Max(0,.836f*.836f-across));
                    foot.leave=Mathf.Clamp(room/speed,.012f,foot.leave);
                }
                foot.leave=Mathf.Lerp(foot.leave,i==front ? .035f : push,split);
                foot.leave=Mathf.Min(foot.leave,lead-.206f);
                foot.unload=Mathf.Clamp(lead-foot.leave+.021f,.124f,.237f);
                // A sprint can be between supports when the dive starts.
                if(foot.down<=0 && foot.height>.004f)
                {
                    foot.down=Mathf.Clamp(Mathf.Sqrt(2*foot.height/9.81f),.034f,.069f);
                    foot.mark+=foot.velocity*(.5f*foot.down);
                }
                if(foot.down>0)
                    foot.mark=foot.origin+Vector3.ClampMagnitude(foot.mark-foot.origin,foot.down*6.8f);
                saveFeet[i]=foot;
            }

            PlanBeachSupport(line,lead);
        }

        internal void CarryBeachShoulders(float time)
        {
            // StretchForSave builds its sockets from a neutral chest. Carry
            // the moving clavicles out of the last stride in that same frame.
            float elapsed=time+meetTime;
            if(elapsed>=.125f)return;
            float coast=.032f*(1-Mathf.Exp(-elapsed/.032f))/TrainingTrial.Dt;
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var socket=Quaternion.Inverse(trunk.localRotation)*(arm.upper.localPosition-trunk.localPosition);
                var start=diveShoulders[i]+coast*diveShoulderStep[i];
                var local=Vector3.Lerp(start,socket,Ramp(elapsed,0,.125f));
                var shoulder=MoveShoulder(arm,2*i-1,local.y-.483f,local.z,.201f-Mathf.Abs(local.x));
                var shift=shoulder-arm.upper.localPosition;
                arm.upper.localPosition=shoulder;
                arm.fore.localPosition+=shift;
                arm.hand.localPosition+=shift;
            }
        }

        internal void SettleBeachDiveArms(float time)
        {
            if(time<-.084f)
            {
                // During a sharp turn the trailing elbow has to pass the
                // ribs before it can cross in front. Rotate the whole chain
                // at the socket, preserving elbow flexion and wrist roll.
                for(int i=0;i<2;i++)
                {
                    var arm=limbs[i];
                    var shoulder=arm.upper.localPosition;
                    var elbow=arm.fore.localPosition;
                    var wrist=arm.hand.localPosition;
                    var outside=trunk.localRotation*Vector3.right*(2*i-1);
                    float Relief(Vector3 point)
                    {
                        var p=Quaternion.Inverse(trunk.localRotation)*(point-trunk.localPosition);
                        return GaitMotion.Margin(.214f-(2*i-1)*p.x,.031f)*
                            Ramp(Mathf.Abs(p.z),.219f,.092f)*Ramp(p.y,.59f,.46f);
                    }
                    float room=Mathf.Max(Relief(elbow),Relief(Vector3.Lerp(elbow,wrist,.25f)));
                    float push=Mathf.Min(.155f,room)*Ramp(time,-.084f,-.158f);
                    if(push<=0)continue;
                    var turn=Quaternion.FromToRotation(elbow-shoulder,elbow-shoulder+outside*push);
                    elbow=shoulder+turn*(elbow-shoulder);
                    wrist=shoulder+turn*(wrist-shoulder);
                    PlaceArm(arm,shoulder,elbow,wrist);
                    arm.hand.SetLocalPositionAndRotation(wrist,turn*arm.hand.localRotation);
                    palmOffset[i]=root.TransformDirection(turn*root.InverseTransformDirection(palmOffset[i]));
                }
            }
            // A split reach need not close into the two-hand clasp. Begin
            // opening before the floor catch, accounting for the finger
            // blend already applied by StretchForSave. Keep a tight grip
            // when the two wrists actually meet.
            if(time<=-.065f || time>=.049f)return;
            float gap=Vector3.Distance(limbs[0].hand.localPosition,limbs[1].hand.localPosition);
            float existing=Ramp(time,.003f,.049f);
            float open=Ramp(time,-.065f,.049f);
            float release=Ramp(gap,.078f,.101f)*(open-existing)/Mathf.Max(.0001f,1-existing);
            if(release>0)
                for(int i=0;i<2;i++)limbs[i].grip.Pose(HandShape.Floor,release);
        }

        // A high knee can sweep under the trailing fingertips even while
        // the wrist clears it. Curl the free forearm around its elbow
        // using the posed digits and the last part of the moving thigh.
        internal void ClearRunningHand(float weight)
        {
            if(weight<=0)return;
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var knee=arm.calf.position;
                var thigh=arm.thigh.position-knee;
                var wrist=arm.hand.position;
                if(wrist.y-knee.y>.415f || (wrist-knee).sqrMagnitude>.54f*.54f)continue;
                var elbow=arm.fore.position;
                var axis=Vector3.Cross(wrist-elbow,Vector3.up);
                float lever=axis.magnitude;
                if(lever<.08f)continue;
                arm.grip.ContactSkin(elbow,sandHand);
                float rise=0;
                for(int j=0;j<HandSurface.Wrist;j++)
                {
                    var offset=sandHand.centres[j]-knee;
                    float u=Mathf.Clamp(Vector3.Dot(offset,thigh)/thigh.sqrMagnitude,0,.46f);
                    float gap=(offset-u*thigh).magnitude-HandSurface.radii[j];
                    rise=Mathf.Max(rise,.070f*Ramp(gap,.218f,.008f));
                }
                if(rise<=0)continue;
                float angle=Mathf.Rad2Deg*Mathf.Atan2(rise,Mathf.Max(.246f,lever));
                var turn=Quaternion.AngleAxis(weight*angle,axis);
                var next=elbow+turn*(wrist-elbow);
                PlaceArm(arm,arm.upper.localPosition,arm.fore.localPosition,root.InverseTransformPoint(next));
                arm.hand.SetPositionAndRotation(next,turn*arm.hand.rotation);
                palmOffset[i]=turn*palmOffset[i];
            }
        }

        // During a chase or dive the knee can turn past the original
        // shoe heading. Rotate the unloaded foot about the solved ankle
        // and keep the sole clear of the sand without moving either leg.
        internal void FollowBeachShins(bool diving)
        {
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var shoe=leg.shoe;
                var turn=shoe.localRotation;
                float gap=shoe.position.y-SoleHeight(i,turn);
                if(gap<=.002f)continue;
                var ankle=shoe.localPosition+turn*Vector3.up*.097f;
                var shin=Quaternion.Inverse(turn)*(leg.calf.localPosition-ankle).normalized;
                float pitch=Mathf.Atan2(shin.z,Mathf.Max(.07f,shin.y))*Mathf.Rad2Deg;
                // The running shoe already follows the shin sideways.
                // Only relieve dorsiflexion as the knee comes forward.
                if(!diving && pitch<=32)continue;
                float side=diving ? Mathf.Clamp(shin.x,-.41f,.41f) : Mathf.Clamp(shin.x,-1,1);
                if(shin.y>0 && pitch>=-53 && pitch<=32 && side==shin.x)continue;
                float desired=Mathf.Clamp(pitch,-53,32)*Mathf.Deg2Rad;
                float length=Mathf.Sqrt(1-side*side);
                var flex=new Vector3(side,length*Mathf.Cos(desired),length*Mathf.Sin(desired));
                var goal=turn*Quaternion.FromToRotation(flex,shin);
                var next=Quaternion.Slerp(turn,goal,Ramp(gap,.002f,.056f));
                var mark=ankle-next*Vector3.up*.097f;
                float drop=gap-(root.position.y+mark.y-SoleHeight(i,next));
                if(drop>gap)
                {
                    next=Quaternion.Slerp(turn,next,.94f*gap/drop);
                    mark=ankle-next*Vector3.up*.097f;
                    if(root.position.y+mark.y<SoleHeight(i,next))continue;
                }
                shoe.SetLocalPositionAndRotation(mark,next);
            }
        }

        // The gym draw tucks the heel and rotates the sole separately.
        // A bare foot must pivot about the shin end, not about the floor.
        private readonly Vector3[] beachKnees=new Vector3[2];

        // Keep the hinge on the same side of the hip-ankle axis as the
        // supporting knee unloads. Use the same plane for the mass solve
        // and the final ankle placement, even if the player has turned.
        private Vector3 BeachDiveKnee(int i,Vector3 hip,Vector3 ankle,Vector3 knee)
        {
            var axis=ankle-hip;
            var prior=Vector3.ProjectOnPlane(root.InverseTransformDirection(beachKnees[i]),axis);
            if(prior.sqrMagnitude<=.0001f) return knee;
            float angle=Vector3.SignedAngle(prior,knee-.5f*(hip+ankle),axis);
            const float limit=TrainingTrial.Dt*905;
            if(Mathf.Abs(angle)<=limit) return knee;
            var pole=Quaternion.AngleAxis(Mathf.Sign(angle)*limit,axis)*prior;
            return SaveJoint(hip,ankle,pole,.427f,.09f,.012f);
        }

        internal void AlignBeachAnkles(bool diving,float recover)
        {
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var turn=leg.shoe.localRotation;
                var ankle=leg.calf.localPosition+leg.calf.localRotation*Vector3.up*leg.calf.localScale.y;
                var mark=ankle-turn*Vector3.up*.097f;
                if(root.position.y+mark.y<SoleHeight(i,turn)-.0001f)
                    LandShoe(i,mark,turn,true,true);
                else leg.shoe.localPosition=mark;
                var hip=leg.thigh.localPosition;
                ankle=leg.shoe.localPosition+turn*Vector3.up*.097f;
                var knee=leg.calf.localPosition;
                if(diving)
                {
                    // The mass solve can consume the final centimetres
                    // of reach. Ease off a stretched toe before locking
                    // the knee, including the first instant of toe-off.
                    var axis=ankle-hip;
                    float extra=axis.magnitude-.784f;
                    if(extra>0 && recover<0)
                    {
                        float weight=Ramp(recover+meetTime,0,.044f)*Ramp(recover,0,-.104f);
                        var pole=knee-.5f*(hip+ankle);
                        var pull=axis.normalized*((extra-.048f*(1-Mathf.Exp(-extra/.048f)))*weight);
                        ankle-=pull;
                        leg.shoe.localPosition-=pull;
                        knee=SaveJoint(hip,ankle,pole,.427f,.09f,.012f);
                    }
                    knee=SeparateBeachLeg(i,hip,ref ankle,knee,turn,recover);
                    if(knee!=leg.calf.localPosition)
                    {
                        Segment(leg.thigh,hip,knee);
                        Segment(leg.calf,knee,ankle);
                    }
                }
                beachKnees[i]=root.TransformDirection(knee-.5f*(hip+ankle));
            }
        }

        // Lying on a ball arrests the downward rotation about the hips.
        // Limit the rise to what the actual torso and proximal arm need,
        // allowing a small indentation of shirt, ball and sand.
        internal float ChestClearance(BodySurface skin,Vector3 centre)
        {
            var pivot=trunk.position;
            var spine=BeachMatch.Flat(trunk.up);
            if(spine.sqrMagnitude<.42f)return 0;
            var axis=Vector3.Cross(spine,Vector3.up).normalized;
            centre.y=VolleyBall.Radius;
            float tilt=0;
            void Test(int i)
            {
                var d=skin.position[i]-pivot;
                float reach=BodySurface.Radii[i]+VolleyBall.Radius-.008f;
                if(skin.position[i].y<centre.y-.005f ||
                    (skin.position[i]-centre).sqrMagnitude>=reach*reach)return;
                float lo=0,hi=17f;
                for(int j=0;j<8;j++)
                {
                    float mid=(lo+hi)*.5f;
                    var offset=pivot+Quaternion.AngleAxis(mid,axis)*d-centre;
                    if(offset.sqrMagnitude<reach*reach)lo=mid;else hi=mid;
                }
                tilt=Mathf.Max(tilt,hi);
            }
            for(int i=3;i<12;i++)Test(i);
            for(int i=0;i<2;i++)
            {
                Test(BodySurface.SideStart(i));
                Test(BodySurface.SideStart(i)+1);
            }
            return tilt;
        }

        internal void BraceChest(float angle)
        {
            var pivot=trunk.position;
            var q=Quaternion.AngleAxis(angle,Vector3.Cross(trunk.up,Vector3.up));
            void Turn(Transform part)
            {
                part.position=pivot+q*(part.position-pivot);
                part.rotation=q*part.rotation;
            }
            Turn(trunk);
            Turn(neckBone);
            Turn(head);
            foreach(var limb in limbs)
            {
                var shoulder=limb.upper.position;
                Turn(limb.shoulder);
                var shift=pivot+q*(shoulder-pivot)-shoulder;
                var axis=limb.hand.position-shoulder;
                var swing=Quaternion.FromToRotation(axis,axis-shift);
                void Arm(Transform part)
                {
                    part.position=shoulder+shift+swing*(part.position-shoulder);
                    part.rotation=swing*part.rotation;
                }
                Arm(limb.upper);
                Arm(limb.fore);
                Arm(limb.hand);
            }
        }

        private readonly Support beachEntry=new Support();
        private readonly Pose[] risingFeet=new Pose[2];
        private const float TakeoffBlend=.11f;
        internal void StartBeachEntry(bool carry,bool flying,float airTime)
        {
            coastEntry=carry || flying;
            var pose=beachEntry;
            TakeBeachSnapshot(pose);
            for(int i=0;i<2;i++)limbs[i].grip.CaptureGrip();
            if(!flying)return;
            // The snapshot is in the already balanced pose. Returning to
            // the unrotated flight frame prevents a late swing or a switch
            // from block to set from receiving the same body turn twice.
            var q=Quaternion.Inverse(correctionRotation);
            var centre=BodyCentre();
            pose.pelvis=pivotCentre+q*(pose.pelvis-centre);
            pose.trunk=q*pose.trunk;
            pose.hips=q*pose.hips;
            pose.headFromCollar=q*pose.headFromCollar;
            for(int i=0;i<2;i++)
            {
                ref var link=ref pose.links[i];
                // During takeoff BlendBeachTransition still owns part of
                // each leg. Re-use its input, before that weight was applied.
                if(airTime>0 && airTime<TakeoffBlend)
                {
                    link.foot=risingFeet[i].position;
                    link.sole=risingFeet[i].rotation;
                }
                else
                {
                    link.foot=pivotCentre+q*(link.foot-centre);
                    link.sole=q*link.sole;
                }
                link.shoulder=q*link.shoulder;
                link.upper=q*link.upper;
                link.fore=q*link.fore;
                link.priorUpper=q*link.priorUpper;
                link.priorFore=q*link.priorFore;
                link.pad=q*link.pad;
                link.hand=q*link.hand;
            }
        }
        internal void BlendBeachEntry(float weight,bool grounded,bool diving)
        {
            if(weight>=1) return;
            BlendSupport(beachEntry,weight,momentumTime:coastEntry ? Mathf.Sqrt(weight)*.078f : 0);
            for(int i=0;i<2;i++)limbs[i].grip.LeaveGrip(weight);
            for(int i=0;i<2;i++)
            {
                var foot=limbs[i].shoe;
                var old=beachEntry.links[i];
                var mark=foot.localPosition;
                var turn=foot.localRotation;
                // Keep a running ground contact. Only the tucked airborne
                // heels need a hand-off when a late swing starts.
                if(!grounded)
                {
                    // In flight the posed heel and the end of the shin
                    // initially use distinct pivots. Blend to the same
                    // ankle alignment used after this transition ends.
                    var shin=limbs[i].calf;
                    var ankle=shin.localPosition+shin.localRotation*Vector3.up*shin.localScale.y;
                    mark=Vector3.Lerp(old.foot,ankle-turn*Vector3.up*.097f,weight);
                    turn=Quaternion.Slerp(old.sole,turn,weight);
                }
                LandShoe(i,mark,turn,grounded,diving || !grounded);
            }
        }

        private Quaternion beachGaze;
        private Vector3 gazeVelocity;
        internal void SettleBeachGaze(bool reset)
        {
            // Account for both the trunk twist and the neck turning. The
            // existing neck constraint alone operates in the chest frame.
            if(reset)
            {
                beachGaze=head.rotation;
                gazeVelocity=Vector3.zero;
                return;
            }
            const float dt=TrainingTrial.Dt;
            var delta=head.rotation*Quaternion.Inverse(beachGaze);
            if(delta.w<0)delta=new Quaternion(-delta.x,-delta.y,-delta.z,-delta.w);
            delta.ToAngleAxis(out float angle,out Vector3 axis);
            var desired=angle>.001f ? axis*Mathf.Min(465,angle*36) : Vector3.zero;
            gazeVelocity=Vector3.MoveTowards(gazeVelocity,desired,dt*8800);
            float speed=gazeVelocity.magnitude;
            if(speed>.001f) beachGaze=Quaternion.AngleAxis(speed*dt,gazeVelocity/speed)*beachGaze;
            beachGaze=Quaternion.RotateTowards(trunk.rotation,beachGaze,78);
            head.rotation=beachGaze;
            PlaceNeck();
        }

        // Keep the last actual arm/leg positions as the boundary condition
        // when the jump solver takes over from footwork (or hands it back).
        internal void CatchSandFeet(GaitMotion gait,Vector3 carry)
        {
            for(int i=0;i<2;i++)
            {
                var foot=limbs[i].shoe;
                gait.CatchSandFoot(i,foot.position+carry,foot.rotation);
            }
        }

        private float landingHeight,landingSpeed;

        internal void FollowSandFeet(GaitMotion gait,float seconds,float descent)
        {
            // Absorb the landing with the legs, not with a blend between
            // two root-relative shoe positions. The unweighted foot can
            // already be lifting for the next step during this interval.
            float weight=Ramp(seconds,.368f,.202f);
            for(int i=0;i<2 && weight>0;i++)
            {
                var foot=limbs[i].shoe;
                var next=gait.shoes[i];
                var turn=Quaternion.Slerp(foot.localRotation,next.rotation,
                    weight*Ramp(seconds,0,.089f));
                var at=next.position;
                at.y+=SoleHeight(i,turn)-next.rise;
                LandShoe(i,Vector3.Lerp(foot.localPosition,at,weight),turn,true,true);
            }
            // Brake over the available leg travel, then hand height back
            // to the next stride. The load duration therefore depends on
            // both the actual descent rate and the landing configuration.
            float start=launchPose.centre.y;
            float speed=Mathf.Clamp(descent+.072f,2.37f,4.26f);
            float span=Mathf.Clamp(2*(start-.805f)/speed,.093f,.158f);
            float t=Mathf.Min(seconds,span);
            float y=start-speed*t*(1-.5f*t/span);
            var centre=BodyCentre();
            var carry=root.InverseTransformDirection(launchPose.centre+brakeVelocity*
                (.041f*(1-Mathf.Exp(-seconds/.041f))));
            carry.y=centre.y;
            centre=Vector3.Lerp(carry,centre,Ramp(seconds,0,.116f));
            // The next stride can compress while the landing is still
            // rising. Let the knees drive back up from zero vertical
            // velocity. The ground can push, but cannot pull us down.
            if(seconds<=span)
            {
                landingHeight=y;
                landingSpeed=0;
            }
            else
            {
                float h=Mathf.Min(TrainingTrial.Dt,seconds-span);
                float force=318*(centre.y-landingHeight)-32*landingSpeed;
                float next=landingSpeed+Mathf.Clamp(force,-8.6f,15)*h;
                landingHeight+=.5f*(landingSpeed+next)*h;
                landingSpeed=next;
            }
            centre.y=Mathf.Lerp(landingHeight,centre.y,Ramp(seconds,.44f,.695f));
            BalanceOverFeet(centre,true);
        }

        internal void BlendBeachTransition(bool rising,float seconds,float descent,bool driving,bool block)
        {
            float blend=Ramp(seconds,0,rising ? TakeoffBlend : .101f);
            if (blend>=1) return;
            // At a block the feet leave the sand mid-upswing. Apply the
            // incoming elbow and forearm angular speeds before blending.
            BlendSupport(launchPose,blend,freeSwing:rising && driving,
                momentumTime:rising && block ? seconds : 0);
            if(!rising)
            {
                // The soles stop first. Continue the downward hip velocity
                // into the knee bend and brake it to zero at full load.
                // A pose-only blend would stop the chest on impact and
                // accelerate it downwards again as the knees flex.
                float tail=1-seconds/.101f;
                float y=Mathf.Lerp(launchPose.pelvis.y,.896f-.32f*.63f,blend)
                    -Mathf.Min(4.2f,descent)*seconds*tail*tail;
                float correction=(y-hips.localPosition.y)*Ramp(seconds,.101f,.072f);
                TranslatePose(Vector3.up*correction,false);
            }
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var foot=leg.shoe.localPosition;
                var turn=leg.shoe.localRotation;
                if(rising)risingFeet[i]=new Pose(foot,turn);
                foot=Vector3.Lerp(launchPose.links[i].foot,foot,blend);
                turn=Quaternion.Slerp(launchPose.links[i].sole,turn,blend);
                if(!rising) foot.y=SoleHeight(i,turn);
                else
                {
                    // The forefoot still points down after it leaves the
                    // sand. Let the knees finish extending under the hips
                    // instead of forcing both heels up at trunk speed.
                    float height=root.position.y-launchPose.origin.y;
                    float speed=Mathf.Clamp(.8f*height/Mathf.Max(seconds,TrainingTrial.Dt),0,2.9f);
                    float coast=seconds*Mathf.Exp(-seconds/.024f)*Ramp(seconds,.102f,.060f);
                    float roll=302*coast;
                    turn*=Quaternion.Euler(roll,0,0);
                    foot.y-=coast*speed;
                }
                LandShoe(i,foot,turn,!rising);
            }
        }

        internal void HoldBeachBall(float weight,Vector3 target)
        {
            var offset=target-trunk.localPosition-trunk.localRotation*new Vector3(-.201f,.483f,0);
            float open=.38f+.235f*Ramp(target.y,1.414f,1.657f);
            float edge=.1215f+.0047f*Ramp(target.y,1.452f,1.692f);
            RaiseArms(weight,0,offset.z,offset.x,offset.y-edge,HandShape.Toss,open);
        }

        internal void BeachGuideToss(float toss,float weight)
        {
            // Apply this last so the start of the power stroke cannot
            // draw the guiding arm down and back up a second time.
            GuideArm(false,-.30f,.18f,Ramp(toss,.004f,.145f)*weight,
                toss:Mathf.Min(toss,.67f),toStrike:.30f);
        }

        internal void BeachTossFollow(float toss,float weight)
        {
            // Keep the releasing arm under the toss. The hitting elbow
            // draws back separately, without waiting for the strike click.
            float load=Ramp(toss,.121f,.558f)*weight;
            if(load<=0)return;
            var arm=limbs[1];
            var shoulder=arm.upper.localPosition;
            var upper=Vector3.Slerp(arm.fore.localPosition-shoulder,
                new Vector3(.25f,-.115f,-.153f).normalized*.315f,load);
            var fore=Vector3.Slerp(arm.hand.localPosition-arm.fore.localPosition,
                new Vector3(-.14f,.94f,.31f).normalized*.315f,load);
            var elbow=shoulder+upper;
            var wrist=elbow+fore;
            var turn=Quaternion.Slerp(arm.hand.localRotation,Quaternion.Euler(-74,0,-26),load);
            PlaceArm(arm,shoulder,elbow,wrist);
            arm.hand.SetLocalPositionAndRotation(wrist,turn);
            arm.grip.Pose(HandShape.Windup,load);
            palmOffset[1]*=1-load;
        }

        // A grounded server can extend at the ankles but cannot slide the
        // feet or jump implicitly. Roll over the ball of each foot while
        // transferring the body a few centimetres towards the toss.
        internal void BeachToeRoll(float push)
        {
            if (push<=0) return;
            var transfer=new Vector3(0,.057f*push,.044f*push);
            TranslatePose(transfer,false);
            for (int i=0;i<2;i++)
            {
                var foot=limbs[i].shoe;
                var turn=foot.localRotation*Quaternion.Euler(18*push,0,0);
                var toe=Vector3.forward*.18f;
                var mark=foot.localPosition-transfer+foot.localRotation*toe-turn*toe;
                LandShoe(i,mark,turn);
            }
        }

        // A running receiver flexes the elbows before joining the
        // forearms over the lead thigh. On the way up from a dive
        // the unloaded arm comes around the outside of the knee.
        private Vector2 foldWrist,foldRate;
        internal void FoldBeachReach(bool passing,bool dive,float age,float recovery,float running,float travel,bool serve)
        {
            // The gait remains active until the actual gathering
            // motion begins, including after a new ball is assigned.
            float gather=passing ? Ramp(age,-.227f,-.138f) : 0;
            float phase=passing ? Ramp(age,-.222f,-.146f)*Ramp(age,-.038f,-.107f) : 0;
            float step=running*(1-gather);
            float lift=dive ? Ramp(recovery,.890f,1.115f)*Ramp(recovery,1.538f,1.287f) : 0;
            float returnArm=serve ? travel*Ramp(age,.133f,.253f)*Ramp(age,.591f,.446f) : 0;
            if(step<=0 && phase<=0 && returnArm<=0)
            {
                foldWrist=foldRate=Vector2.zero;
                if(lift<=0)return;
            }
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var s=arm.upper.localPosition;
                var e=arm.fore.localPosition;
                var w=arm.hand.localPosition;
                var knee=arm.calf.localPosition;
                var thigh=arm.thigh.localPosition;
                Quaternion turn;
                if(lift>0)
                {
                    float fold=lift*Ramp(thigh.y-knee.y,.41f,.062f)*Ramp((2*i-1)*(knee.x-thigh.x),.06f,.26f);
                    if(fold<=0)continue;
                    turn=Quaternion.AngleAxis((2*i-1)*37*fold,Vector3.forward);
                    e=s+turn*(e-s);
                    w=s+turn*(w-s);
                }
                else
                {
                    // A crossover step may bring the other thigh
                    // underneath this hand. Read both lifting knees.
                    float Curl(int j)
                    {
                        var k=limbs[j].calf.localPosition;
                        float high=Ramp(limbs[j].thigh.localPosition.y-k.y,.35f,.069f);
                        float near=Ramp(Mathf.Abs(w.x-k.x),.55f,.165f);
                        return high*near*Ramp(w.y-k.y,.312f+.114f*gather,.123f-.008f*gather);
                    }
                    float goal=Mathf.Max(Curl(0),Curl(1));
                    float rate=foldRate[i];
                    float curl=Mathf.SmoothDamp(foldWrist[i],goal,ref rate,.031f,22,TrainingTrial.Dt);
                    foldWrist[i]=curl;
                    foldRate[i]=rate;
                    float swing=43*step;
                    float fold=48*phase;
                    float recoverArm=i==1 ? 24*returnArm : 0;
                    if(curl*(swing+fold)+recoverArm<.003f)continue;
                    var axis=Vector3.Cross(w-e,Vector3.up);
                    axis/=Mathf.Max(.139f,axis.magnitude);
                    var arc=axis*(swing+fold*travel)+Vector3.left*(fold*(1-travel));
                    // The follow-through ends by the abdomen. Fold the
                    // forearm into a run before the first high knee sweeps
                    // underneath, not after the hand enters the thigh.
                    arc=arc*curl+axis*recoverArm;
                    turn=Quaternion.AngleAxis(arc.magnitude,arc);
                    w=e+turn*(w-e);
                }
                PlaceArm(arm,s,e,w);
                arm.hand.SetLocalPositionAndRotation(w,turn*arm.hand.localRotation);
                palmOffset[i]=root.TransformDirection(turn*root.InverseTransformDirection(palmOffset[i]));
            }
        }

        // Move the thumbs past the chin on the way to the window.
        // A late start blends the setter's *previous* stride into the
        // reach and can otherwise cut straight through the cheek.
        internal void RaisePastChin(float age)
        {
            float guide=Ramp(age,-.213f,-.128f)*Ramp(age,-.018f,-.073f);
            if(guide<=0)return;
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var wrist=arm.hand.localPosition;
                var relative=wrist-head.localPosition;
                float near=Ramp(Mathf.Abs(relative.x),.305f,.151f)*
                    Ramp(relative.y,-.407f,-.178f)*Ramp(relative.y,.223f,.038f);
                float depth=.226f-relative.z;
                if(near<=0 || depth<=0)continue;
                wrist.z+=guide*near*depth*depth/(depth+.008f);
                var s=arm.upper.localPosition;
                var e=arm.fore.localPosition;
                PlaceArm(arm,s,BendArm(s,wrist,e,e-s,1),wrist);
                arm.hand.localPosition=wrist;
            }
        }

        internal void BeachOverhead(Vector3 target,float age,float weight,bool block,float lift,float settingSide,bool quick=false)
        {
            if(weight<=0) return;
            float push=Ramp(age,-.048f,.115f);
            float up=Ramp(age,-.132f,.042f);
            var offset=target-trunk.localPosition-trunk.localRotation*new Vector3(0,.483f,0);
            float side=Mathf.Clamp(offset.x,-.315f,.315f);
            float forward=Mathf.Clamp(offset.z,.192f,.62f);
            float height=Mathf.Clamp(offset.y,.14f,.97f);
            if(block)
            {
                // Reach above the tape before extending across it. Keep
                // both hands shoulder-width apart and thumbs facing inward.
                side=Mathf.Clamp(side,-.195f,.195f);
                float seal=Ramp(age,-.172f,-.012f);
                float guard=Mathf.Lerp(.125f,.02f,seal);
                // The hands travel up with the shoulders during toe-off,
                // then press over the ball after the head clears the tape.
                // Extend for a high set, keep some elbow travel for
                // a soft block. Start with the forearms upright. The
                // lateral read only develops as the hands clear the face.
                float high=Ramp(height,.535f,.779f);
                float finish=Ramp(age,-.21f,-.035f)*Ramp(age,.171f,.066f);
                side*=Ramp(age,-.318f,-.09f);
                float h=Mathf.Lerp(.067f,Mathf.Lerp(.528f,.645f,high),Ramp(age,-.401f,-.066f));
                float z=Mathf.Max(.242f+.059f*Ramp(Mathf.Abs(side),.065f,.185f),
                    Mathf.Lerp(.21f,forward-.075f,seal));
                for(int i=0;i<2;i++)
                {
                    int hand=i*2-1;
                    var arm=limbs[i];
                    var resting=arm.fore.localPosition-arm.upper.localPosition;
                    float outside=Mathf.Clamp01(hand*side/.17f);
                    float stretch=(.46f+high*.32f+.09f*outside)*finish*weight;
                    RaiseArms(i==0 ? weight : 0,i==1 ? weight : 0,z,
                        side+hand*(guard-.066f),h,HandShape.Block,.68f*seal,reachOpen:stretch);
                    // The inside elbow needs an outward pole even when the
                    // blocker is reaching across the face. Projecting the
                    // resting arm into that plane can otherwise flip sign.
                    var pole=Vector3.Lerp(resting.normalized,new Vector3(hand,-.46f,-.41f),weight);
                    var shoulder=arm.upper.localPosition;
                    var wrist=arm.hand.localPosition;
                    var elbow=BendArm(shoulder,wrist,arm.fore.localPosition,pole,1);
                    PlaceArm(arm,shoulder,elbow,wrist);
                    PresentHand(i,0,-hand*15*weight*seal);
                }
            }
            else
            {
                // Let the incoming ball meet the finger pads. Sink slightly
                // under its load, then extend the elbows through the set.
                // Don't thread the opposite forearm through the temple if
                // a late setter has run past the intended meeting point.
                float cross=Ramp(Mathf.Abs(side),.045f,.19f);
                forward=Mathf.Max(forward,.275f+.074f*cross);
                // Get the hands past the face before reaching back over
                // the hairline. A setter slightly under the pass can use
                // a compact window above the brow, then extend forwards.
                float crown=Ramp(target.z,.353f,.163f)*Ramp(target.y,1.88f,2.04f)*
                    Ramp(age,-.064f,.002f)*Ramp(age,.133f,.034f);
                // Once the setter has run underneath and past the
                // ball, finish the two-hand window in front. Only
                // a single reaching arm can follow behind a shoulder.
                float behind=Ramp(target.z,-.075f,-.393f);
                crown*=(1-behind)*(1-.65f*cross);
                forward=Mathf.Lerp(forward,Mathf.Max(.119f,offset.z+.026f),crown);
                side=Mathf.Clamp(side,-.205f,.205f)*(1-.53f*behind);
                float give=Ramp(age,-.029f,.032f)*Ramp(age,.106f,.034f);
                float h=Mathf.Lerp(.314f,height-.159f,up)+.100f*push-.024f*give;
                h+=lift*.102f*(Ramp(age,-.046f,.045f)-.47f);
                // Cushion behind the ball. The finger pads must already
                // be driving towards the partner when the ball departs.
                // Redirect a quicker set from the wrists. Keep the same
                // meeting point, then follow a flatter line with a shorter
                // upward extension. Blend out before the arms come down.
                float snap=quick ? (Ramp(age,-.044f,.068f)-Ramp(0,-.044f,.068f))*
                    Ramp(age,.238f,.118f) : 0;
                float send=Ramp(age,-.057f,.088f)+.24f*snap;
                h-=.043f*snap;
                push+=.18f*snap;
                RaiseArms(weight,weight,forward-.068f-.009f*give+.145f*send,side,h,HandShape.Set,push,true);
                OpenSetHands(weight,push,0,0,Ramp(age,-.152f,-.01f),Vector3.right*(17*send+13*snap));

                // If the set drifts outside the window, open the near
                // palm above that shoulder. The far arm stays in front
                // for balance instead of following it across the face.
                float single=Mathf.Abs(settingSide);
                // Carry both hands smoothly through a change of side.
                if(single<.33f)single*=1-Mathf.Pow(1-single/.33f,2);
                if(single>.0001f)
                {
                    bool left=settingSide<0;
                    // Keep the reaching forearm outside its own temple.
                    // The player may turn under the ball, but the arm
                    // should not cross the skull to keep chasing it.
                    float armSide=left ? -1 : 1;
                    float protect=Ramp(offset.z,.378f,.184f);
                    float width=Mathf.Clamp(armSide*offset.x,.056f+.202f*protect,.625f);
                    float across=armSide*(width-.201f);
                    float back=Mathf.Clamp(offset.z,-.264f,.517f);
                    float support=Mathf.Lerp(.178f,back,Ramp(age,-.139f,-.022f));
                    // Curl up beside the tape. Reserve room beyond the
                    // wrist for the outstretched fingers during the turn.
                    var sideAxis=root.InverseTransformDirection(Vector3.forward*Mathf.Sign(root.position.z));
                    float gap=Mathf.Abs(root.position.z)+sideAxis.x*(across+(left ? -.201f : .201f))+
                        sideAxis.z*support;
                    float stay=Mathf.Max(.169f-gap,0)*Ramp(Mathf.Abs(root.position.x),5.30f,4.74f);
                    across+=sideAxis.x*stay;
                    support+=sideAxis.z*stay;
                    float palm=weight*single;
                    RaiseArms(left ? palm : 0,left ? 0 : palm,support+.12f*(send-.29f),
                        across,h+.016f,HandShape.Set,push,overExisting:true);
                    OpenSingleSet(left,palm,push,Ramp(age,.014f,.119f));
                    BalanceSingleSet(left,palm*.86f);
                }
            }
            OverheadExtension(age>0,Ramp(age,0,.089f));
        }

        internal void BeachJumpDrive(float time,float weight)
        {
            // Backswing, then an uninterrupted upswing through toe-off.
            // The guide arm reaches first while the striking elbow opens
            // away from the ribs and its forearm starts to fold back.
            float guide=Ramp(time,-.121f,.139f);
            float hit=Ramp(time,-.112f,.155f);
            CounterSwing(0,Mathf.Lerp(-47,122,guide),21+9*guide,10,weight,.209f-.14f*guide);
            CounterSwing(1,Mathf.Lerp(-47,88,hit),21+38*hit,10+25*hit,weight,.209f);
        }

        internal void StandingService(float age,float still)
        {
            // Counterbalance the drawing arm at the pelvis. The centre
            // of mass travels over the forefeet without snapping back
            // as the shoulders turn from windup into the swing.
            float w=still*Ramp(age,-.255f,-.185f)*Ramp(age,.217f,.092f);
            if(w<=0)return;
            var current=BodyCentre();
            float step=Ramp(age,-.196f,.094f);
            float draw=Ramp(age,-.25f,-.15f);
            float coast=Ramp(age,-.01f,.128f);
            float up=Ramp(age,-.242f,.028f);
            var goal=new Vector3(.010f-.023f*draw-.020f*step+.014f*coast,
                .940f+.127f*up-.105f*Ramp(age,.020f,.166f),
                .040f-.034f*draw+.169f*step);
            BalanceOverFeet(Vector3.Lerp(current,goal,w),true);
        }

        internal float ServiceArcRate(PowerStroke stroke)
        {
            var plane=Quaternion.AngleAxis(-stroke.planeYaw,Vector3.up);
            var start=plane*stroke.arm;
            var recent=plane*lastFrame.spans[1];
            if(recent.sqrMagnitude<.01f)return 1;
            float angle=Mathf.Atan2(start.z,start.y);
            float speed=Mathf.DeltaAngle(Mathf.Atan2(recent.z,recent.y)*Mathf.Rad2Deg,
                angle*Mathf.Rad2Deg)*Mathf.Deg2Rad/TrainingTrial.Dt;
            // Initial slope of the standing service curve in PowerArc.
            float regular=(2.92f-angle)*1.9f/stroke.duration;
            return Mathf.Clamp(speed/Mathf.Max(1,regular),.61f,1.09f);
        }

        internal void BeachSwing(Vector3 target,float age,float weight,bool tip,bool serve,
            float air,PowerStroke stroke,float start,float elapsed,float shotYaw,float standing,float servePace)
        {
            if (weight<=0 && !stroke.Active) return;
            float clock=age+.18f;
            // The arm winds up on a standing overhand serve as well as
            // on an approach. Only the actual jump should tuck the heels.
            float raised=Mathf.Max(air,age+(serve ? .387f : .327f));
            // PrepareHit also tucks the legs. A standing serve must keep
            // the support already calculated by the footwork solver.
            bool planted=air<=0;
            if (planted) StoreBeachLegs();
            PrepareHit(age+start,raised,weight,false,clock,Mathf.Max(0,age),.75f,.18f,
                tip,standing,.13f,target.x-.2f);
            if (planted) RestoreBeachLegs();
            if (stroke.Active && age>0)
            {
                // The snapshot may be part-way through a simulation tick
                // after the scheduled impact. Don't advance that fraction
                // again on the very first frame of the follow-through.
                FinishPower(stroke,elapsed);
                if (!serve) BeachNetClearance(stroke,elapsed);
                return;
            }
            float swing=Ramp(age,tip ? -.143f : -.108f,-.019f)*Ramp(age,.287f,.096f);
            // The hand keeps rotating through impact even if the ball misses.
            // Ease into a slower arm during the forward phase, keeping the same
            // contact pose and the player's own full-power swing.
            float delivery=serve ? servePace : Mathf.Lerp(1,servePace,Ramp(age,-.123f,-.037f));
            float angle=age*(tip ? 4.6f : 12.8f)*delivery;
            float pulse=Ramp(age,-.041f,.059f);
            var socket=trunk.localPosition+trunk.localRotation*new Vector3(.201f,.483f,0);
            // The leading finger pads reach beyond the palm centre while
            // rolling over the ball. Leave clearance for that part of the arc.
            var line=Quaternion.AngleAxis(shotYaw,Vector3.up);
            bool lob=tip && servePace<.99f;
            var aim=target-socket-line*new Vector3(0,lob ? .141f : tip ? .107f : serve ? .044f : .012f,
                lob ? .102f : tip ? .134f : serve ? .136f : .149f);
            aim.x=Mathf.Clamp(aim.x-(tip ? 0 : serve ? -.0078f : .016f),-.52f,.451f);
            aim.y=Mathf.Clamp(aim.y,.03f,.91f);
            aim.z=Mathf.Clamp(aim.z,-.04f,.663f);
            // The chest is still rotating towards the net. Lead the
            // striking plane a little wider than the palm normal.
            float lead=tip || serve ? shotYaw : Mathf.Clamp(1.08f*shotYaw-1,-52,52);
            var axis=Quaternion.AngleAxis(lead,Vector3.up)*Vector3.right;
            var path=Quaternion.AngleAxis(angle*Mathf.Rad2Deg,axis)*aim;
            // A gentle high roll meets the underside on the rising hand.
            if(lob)
            {
                float t=Mathf.Clamp01((Mathf.Abs(age)-.025f)/.06f);
                float lift=Mathf.Min(Mathf.Abs(age),.025f)+.06f*t*(1-.5f*t);
                path.y+=Mathf.Sign(age)*lift*2.95f;
            }
            // At zero reach PrepareHit already owns the drawn shoulder.
            // Adding its offset again causes a step as the reach begins.
            if(swing>0) AttackReach(false,swing,path,tip,pulse,aim,.042f,serve ? -19 : -19.5f,shotYaw);
            // Draw the fingers around the ear on the way to cocking the
            // shoulder. Release the turn before the forward acceleration.
            float open=Ramp(age,-.236f,-.181f)*Ramp(age,-.104f,-.161f);
            if(open>0) TurnBeachArm(Quaternion.Euler(0,9*open,-24*open));
            if (tip)
            {
                // The poke opens beside the ear. Carry the elbow outwards
                // while the forearm rises instead of driving it ahead of
                // the shoulder and then pulling it back for a soft touch.
                float guide=Ramp(age,-.24f,-.17f)*Ramp(age,-.029f,-.072f);
                if(guide>0)
                {
                    var arm=limbs[1];
                    var shoulder=arm.upper.localPosition;
                    var wrist=arm.hand.localPosition;
                    var pole=Vector3.Lerp(new Vector3(1,-.42f,-.42f),new Vector3(1,-.24f,.12f),
                        Ramp(age,-.194f,-.102f));
                    var elbow=BendArm(shoulder,wrist,arm.fore.localPosition,pole,guide);
                    PlaceArm(arm,shoulder,elbow,wrist);
                }
                // Beach soft shots are knuckle pokes, not open finger dumps.
                limbs[1].grip.Pose(HandShape.Dig,swing,0);
            }
        }

        private struct BeachLeg
        {
            public Vector3 hip,knee,ankle,foot;
            public Quaternion rotation;
        }
        private readonly BeachLeg[] beachLegs=new BeachLeg[2];
        private void StoreBeachLegs()
        {
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                beachLegs[i]=new BeachLeg{
                    hip=leg.thigh.localPosition,
                    knee=leg.calf.localPosition,
                    ankle=leg.calf.localPosition+leg.calf.localRotation*Vector3.up*leg.calf.localScale.y,
                    foot=leg.shoe.localPosition,rotation=leg.shoe.localRotation
                };
            }
        }

        private void RestoreBeachLegs()
        {
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var stored=beachLegs[i];
                Segment(leg.thigh,stored.hip,stored.knee);
                Segment(leg.calf,stored.knee,stored.ankle);
                leg.shoe.SetLocalPositionAndRotation(stored.foot,stored.rotation);
            }
        }

        private float tapeRate,tapeTurn,netApproach;
        internal void StartBeachSweep(ref PowerStroke stroke,Vector3 speed)
        {
            // Pick the near side of the striking plane once. Deflecting
            // every wrist to the left can reverse a cross-court follow-through.
            tapeTurn=tapeRate=0;
            float side=root.position.z>0 ? -1 : 1;
            netApproach=side*speed.z;
            PowerArc(stroke,.071f,limbs[1].upper.localPosition,out var reach,out var hand);
            var line=root.TransformDirection(reach+hand*Vector3.forward*.165f);
            stroke.clearanceSide=line.x*side>.046f ? 1 : -1;
        }

        private void BeachNetClearance(PowerStroke stroke,float age)
        {
            var limb=limbs[1];
            float side=root.position.z>0 ? -1 : 1;
            var shoulder=limb.upper.localPosition;
            float room=-side*limb.upper.position.z;
            if(room>1.24f && tapeTurn<.001f)return;
            float along=stroke.clearanceSide;
            var tip=root.TransformDirection(limb.hand.localPosition-shoulder)+limb.hand.forward*.17f;
            // Once the elbow and fingertips sweep below the bottom tape
            // the hand can return freely to the ready position. Release
            // that constraint continuously before the stroke ends.
            float high=Mathf.Max(limb.fore.position.y,limb.hand.position.y+
                Mathf.Max(0,limb.hand.forward.y*.178f));
            float across=Ramp(high,1.18f,1.59f)*Ramp(age,.514f,.347f);
            // Read ahead along this same arc, and include the player's
            // momentum toward the tape. Start the deviation before the
            // tip would touch the net, with a finite angular acceleration.
            float aim=NetClearance(tip*side,room-.05f,along);
            if(age<.28f)
            {
                for(int j=1;j<=5;j++)
                {
                    float dt=j*.011f;
                    PowerArc(stroke,age+dt,shoulder,out var r,out var hand);
                    var reach=root.TransformDirection(r+hand*Vector3.forward*.17f);
                    float required=NetClearance(reach*side,room-.05f-dt*netApproach,along);
                    aim=Mathf.Max(aim,required*(1-.066f*j));
                }
            }
            float target=aim*Ramp(age,0,.027f)*across;
            tapeTurn=Mathf.SmoothDamp(tapeTurn,target,ref tapeRate,.035f,528,TrainingTrial.Dt);
            float yaw=along*tapeTurn;
            if(Mathf.Abs(yaw)<.001f) return;
            TurnBeachArm(Quaternion.Euler(0,yaw,0));
        }

        private void TurnBeachArm(Quaternion turn)
        {
            var limb=limbs[1];
            var shoulder=limb.upper.localPosition;
            var elbow=shoulder+turn*(limb.fore.localPosition-shoulder);
            var wrist=shoulder+turn*(limb.hand.localPosition-shoulder);
            PlaceArm(limb,shoulder,elbow,wrist);
            limb.hand.SetLocalPositionAndRotation(wrist,turn*limb.hand.localRotation);
            palmOffset[1]=root.TransformDirection(turn*root.InverseTransformDirection(palmOffset[1]));
        }
    }
}
