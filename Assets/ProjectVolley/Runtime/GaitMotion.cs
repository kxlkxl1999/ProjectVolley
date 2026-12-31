using UnityEngine;

namespace ProjectVolley
{
    // One clock per player. Anchors are flat shoe origins in court space. A
    // planted foot stays there even when the player turns to follow the ball.
    internal sealed class GaitMotion
    {
        internal struct Shoe
        {
            internal Vector3 position;
            internal Quaternion rotation;
            internal float rise;
            internal Vector3 Ankle => position + rotation * (Vector3.up * .097f);

            // When pushing sideways, the shoe rocks onto its edge. Use
            // the shin's side component, leaving normal dorsiflexion free.
            internal void FollowShin(Vector3 hip, Vector3 pole)
            {
                var axis = Ankle-hip;
                var shin = HingeOffset(axis,pole)-axis*.5f;
                float side = Vector3.Dot(shin,rotation*Vector3.right);
                float cant = Mathf.Clamp((side-Mathf.Clamp(side,-.112f,.112f))*2.1f,-.38f,.38f);
                if (cant==0) return;
                const float edge = .063f;
                position += rotation*new Vector3(edge*Mathf.Sign(cant)*(1-Mathf.Cos(cant)),0,0);
                rotation *= Quaternion.Euler(0,0,-cant*Mathf.Rad2Deg);
            }
        }

        internal static Vector3 HingeOffset(Vector3 axis, Vector3 pole)
        {
            float flex = Mathf.Sqrt(Mathf.Max(.0001f,.427f*.427f-.25f*axis.sqrMagnitude));
            return Vector3.ProjectOnPlane(pole,axis).normalized*flex;
        }

        private struct Foot
        {
            public Vector3 anchor, plant, target, flat, speed;
            public Vector3 avoidance, crossingMark, drift;
            public float avoidAt, stagger, unload, pinAt, pinSpan;
            public bool committed, swerved, softPlant, collecting;
            public float yaw, age, liftAt, roll, toeOff, travel, heading;
            public float swingYaw, swingEase, catchFrom, earlier;
            public bool swinging, touched, pivot, bracing;
            public float TouchAge => bracing ? 1 : 2-earlier;
        }

        private readonly bool sand;
        internal GaitMotion(bool sand=false) => this.sand=sand;
        internal float SandSupport { get; private set; }
        private float sandYaw,sandBrakeWeight;
        private const float SandPlantTime=.128f;
        private bool runningBack, sandPlant,sandReceive;

        private readonly Foot[] feet = new Foot[2];
        internal readonly Shoe[] shoes = new Shoe[2];
        internal Vector3 pelvis;
        internal Quaternion hips, chest, armFrame;
        internal float pump, effort, dash, shuffle, retreat, settle, breathe, armLead, relaxed;
        internal bool landed;

        private Vector3 origin, velocity, drive;
        private float facing, bearing, time, rate, duty, support, lastDistance;
        private float cut, turnRate, softLoad, hipDrop, regain;
        private bool releasing;
        private bool moving, first, square, freeRun;
        private float settleCadence;
        private int reachLead;
        private float chase, shuffleLoad;
        private float chaseCentre, chaseShift;
        private float gatherDrop, gatherSpeed;
        private bool gatherPending;
        private Vector3 lastMass, massSpeed;
        private const float CollectRate = 6.8f;
        private struct LateralBrake
        {
            internal Vector3 start, direction;
            internal float time, load, entry, roll, weight;
        }
        private LateralBrake sideBrake;
        private float DriveLoad => chase*Ease((velocity.magnitude-.8f)/1.65f);
        internal float ShuffleSupport => Ease(shuffleLoad);
        internal float ChaseLoad => sideBrake.weight>0 ? 1 : Mathf.Max(DriveLoad,ShuffleSupport);
        internal float ShuffleShift => ShuffleSupport*chaseShift;
        private Quaternion world, inverse;
        private Vector3 direction;

        // The motor stays responsive throughout a stride. The athlete can
        // redirect their mass during support, then coast to the next plant.
        private bool pending, measured, airborne, lastClear, load;
        // After touchdown, the trailing leg is still airborne. Allow it
        // to unfold over the same recovery interval as the hip offset.
        private bool redirect, setterChase;
        private bool steadyRelease;
        // When a new braking request comes after toe-off, even the
        // footwork reference must wait for a shoe to load again. Existing
        // drive and planned jumps already have their own support model.
        internal bool CoastOnRelease => airborne && steadyRelease;
        internal bool SandBrake => sand && sandBrakeWeight>0 &&
            ((airborne || absorb<release) && redirect || sandReceive && velocity.sqrMagnitude>4);
        internal bool FinishingSet => setterChase && (airborne || absorb<.202f && absorb<release);
        private float followSet;
        private float lastDrop, dropLine, dropRate;
        internal float FreeStride(int i)
        {
            if (!redirect && !setterChase) return 0;
            // The chase to a low pass has its own posture and landing
            // targets. Free only the unweighted leg above the sole line.
            float amount = airborne ? 1 : Ease((release-absorb)/.08f);
            if (amount<=0 || !feet[i].swinging) return 0;
            float gap = shoes[i].position.y-shoes[i].rise;
            float clear = Mathf.InverseLerp(setterChase ? .0025f : 0,.019f,gap);
            return amount*Mathf.Sqrt(Ease(clear));
        }
        private float flight, absorb, release;
        private float launchReach,launchDrop;
        private float catchStep;
        private bool brakeLanding;
        private Vector3 catchOffset,catchVelocity,catchGoal;
        private Vector3 acceleration, previousCentre, centreSpeed, shift;
        private Vector3 launch, launchSpeed, push, impact, impactSpeed;
        private float closingTime, closingStart, closingEnd, closingSpeed, closingPhase;
        private int closingFoot, closeTick, closeTicks;
        internal int JumpFoot { get; private set; }
        internal float JumpWait { get; private set; }
        private Vector3 lastStep, lastDrive, lastGoal;
        private float lastYaw, lastPhase, runningPhase;
        private struct EntryStep
        {
            public float start, blend, pitch, yaw, lift;
            public Vector3 mark, tangent;
        }
        private readonly EntryStep[] entry = new EntryStep[2];
        private struct Footprint
        {
            public Vector3 mark;
            public float yaw;
            public bool set;
        }
        private readonly Footprint[] firstSupport = new Footprint[2], middleSupport = new Footprint[2];
        private struct LongStride
        {
            public int age, lift, touch;
            public bool released, plant;
            public Vector3 lastMass, velocity, entrySpeed, releaseShift;
            public Vector3 approachDelta, lastDelta;
            public Vector3 start, goal, shift, prior, compression, arrivalSpeed;
        }
        private LongStride stride;
        private float rightPrint,leftPrint;
        private float priorRight,priorPlant,priorLeftRelease,priorLeftPlant,updateGap;
        internal bool BrakingContact { get; private set; }
        internal float HeelReserve { get; private set; }
        internal float RightPlant { get; private set; }
        internal float LeftRelease { get; private set; }
        private float leftPlant;

        // Place the braking shoe and the closing shoe around the projected
        // takeoff, not half a metre apart around the feed mark. A player
        // arriving late must pick up the last foot sooner and land short.
        internal void PlanPrints(float gap,float adjustFrom=0)
        {
            priorRight=rightPrint;
            priorPlant=RightPlant;
            priorLeftRelease=LeftRelease;
            priorLeftPlant=leftPlant;
            updateGap=adjustFrom;
            float early=Mathf.Clamp(gap,0,.62f);
            rightPrint=.316f+.73f*early;
            leftPrint=Mathf.Max(.045f,early-.105f+.061f*Ease((early-.51f)/.09f));
            RightPlant=rightPrint+.376f;
            leftPlant=.442f+.662f*early;
            LeftRelease=Mathf.Max(1.34f,RightPlant+.49f);
            if (adjustFrom>0) LeftRelease=Mathf.Min(LeftRelease,adjustFrom-.038f);
            HeelReserve=Ease((early-.16f)/.40f);
        }
        private bool approaching, serving;
        internal bool Coasting => (approaching || serving) && stride.touch>0;
        internal bool AttackCoast => approaching && stride.touch>0;
        internal bool JustPlanted => AttackCoast && stride.age==stride.touch+1;
        internal bool ServeCoast => serving && stride.touch>0;
        internal float KneeRelease
        {
            get
            {
                var shoe = shoes[1];
                float gap = shoe.position.y-shoe.rise;
                if (!AttackCoast || gap<=0) return 0;
                return lastDistance>1.95f && lastDistance<2.22f ? Ease(gap/.026f) : 1;
            }
        }
        internal bool EntryLift => entry[1].start>0 && lastDistance==entry[1].start && !Coasting;
        internal float ServeSupport => serving && stride.touch>0 ? (stride.age-1-stride.touch)/6f : 1;
        private const float PivotStep = .288f;
        private int turnFoot = -1;
        private float turnTime, turnSpan, turnLag, initialBend, turnBend;
        private Vector3 weightShift, initialShift, initialRate, shiftRate;
        internal Vector3 HeadOffset => Yaw(turnLag)*new Vector3(0,.185f,.058f);

        private static float Ease(float t) => Mathf.SmoothStep(0,1,t);
        // Time the last horizontal motion of the sole half a physics tick
        // ahead of full loading. Keep the initial velocity of the step.
        private static float CloseProgress(float t,float ticks) =>
            Mathf.Clamp01(t+.52f*Ease((t-.18f)/.69f)/ticks);
        private static Quaternion Yaw(float degrees) => Quaternion.Euler(0,degrees,0);
        internal static Vector3 Ready(int side) => new Vector3(side*.192f,0,side*.042f);

        // Begin a clearance adjustment before the surfaces meet. Match
        // both the value and the velocity of the unconstrained arc.
        internal static float Margin(float gap,float band)
        {
            if (gap>=band) return gap;
            float d = Mathf.Max(0,gap+band);
            return d*d/(4*band);
        }

        internal void Reset(Vector3 root, float yaw)
        {
            origin = root;
            sandYaw = yaw;
            sandBrakeWeight=1;
            runningBack=false;
            SandSupport = 0;
            facing = yaw;
            bearing = time = effort = dash = shuffle = retreat = settle = armLead = relaxed = 0;
            softLoad = cut = turnRate = lastDistance = closingTime = 0;
            settleCadence=0;
            rightPrint=.54f;
            updateGap=HeelReserve=0;
            BrakingContact=false;
            leftPrint=.06f;
            RightPlant=.90f;
            LeftRelease=1.33f;
            leftPlant=.42f;
            releasing = false;
            hipDrop = regain = 0;
            closingFoot = JumpFoot = -1;
            JumpWait = 0;
            entry[0] = entry[1] = default;
            firstSupport[0] = firstSupport[1] = middleSupport[0] = middleSupport[1] = default;
            stride = default;
            approaching = serving = false;
            turnFoot = -1;
            turnTime = turnSpan = turnLag = turnBend = 0;
            weightShift = shiftRate = Vector3.zero;
            moving = first = landed = false;
            sideBrake = default;
            chase = chaseCentre = chaseShift = shuffleLoad = 0;
            gatherDrop = gatherSpeed = 0;
            gatherPending = false;
            lastMass = root;
            massSpeed = Vector3.zero;
            pending = measured = airborne = lastClear = redirect = setterChase = false;
            steadyRelease=false;
            catchStep=0;
            brakeLanding=false;
            lastDrop = dropLine = dropRate = 0;
            absorb = 1;
            shift = Vector3.zero;
            world = Yaw(facing);
            inverse = Quaternion.Inverse(world);
            drive = velocity = direction = Vector3.zero;
            for (int i = 0; i < 2; ++i)
            {
                int side = i*2-1;
                var at = root+world*Ready(side);
                feet[i] = new Foot { anchor = at, flat = at, plant = root, yaw = yaw + side*9 };
                shoes[i] = Roll(Ready(side), side*9, 0);
            }
            Balance(0);
        }

        internal bool Moving => moving;

        // Resume the step clock on the two actual landing footprints.
        // A virtual running cycle during flight cannot own these marks.
        internal void CatchSandFoot(int i,Vector3 sole,Quaternion orientation)
        {
            var forward=orientation*Vector3.forward;
            float angle=Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg;
            float roll=Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y,-1,1))*Mathf.Rad2Deg,0,40);
            sole.y=0;
            var mark=sole-Yaw(angle)*Vector3.forward*(.181f*(1-Mathf.Cos(roll*Mathf.Deg2Rad)));
            feet[i]=new Foot {anchor=mark,flat=mark,plant=origin,yaw=angle,roll=roll};
            SandSupport=1;
        }

        internal void LeadSupport(Vector3 sole,float yaw)
        {
            sole.y=0;
            feet[0].flat=feet[0].anchor=sole;
            feet[0].yaw=yaw;
        }

        internal void OnMarks(Vector3 mark)
        {
            for (int i=0;i<2;i++)
                feet[i].flat = feet[i].anchor = mark+world*Ready(i*2-1);
        }

        internal void Tick(PlayerMotor player, float yaw, float dt, bool sidePass = false,
            bool recovering = false, bool turnInPlace = false, int reachSide = 0, float chaseDistance = 0,
            bool cutting = false, bool allowRedirect = false, bool runningSet = false, float throughSet = 0,
            float loosen = 0, bool serveExit = false, float sandJump = -1,bool receive=false)
        {
            relaxed=Mathf.Lerp(relaxed,loosen,1-Mathf.Exp(-dt*12));
            if (!approaching && !serving) stride = default;
            if (!approaching)
            {
                entry[0] = entry[1] = default;
                firstSupport[0] = firstSupport[1] = middleSupport[0] = middleSupport[1] = default;
            }
            approaching = serving = false;
            // A reset or a recorded start can put the same rig on another court mark.
            if ((player.Feet-origin).sqrMagnitude > .16f) Reset(player.Feet,yaw);
            origin = player.Feet;
            sandPlant=sand && player.Grounded && sandJump>=0 && sandJump<=SandPlantTime;
            // The jump takes over the feet immediately, but the preceding
            // stop can still hold the pelvis well ahead of the motor. Hand
            // that offset over during the push, even on a late jump command.
            if(sand) sandBrakeWeight=Mathf.MoveTowards(sandBrakeWeight,
                sandPlant || !player.Grounded ? 0 : 1,dt/SandPlantTime);
            sandReceive=sand && receive && !sandPlant;
            if (pending)
            {
                // A dedicated action owned the preceding frame.
                measured = airborne = lastClear = false;
                absorb = 1;
                shift = Vector3.zero;
            }
            load = player.Charging || player.Pushing;
            freeRun = allowRedirect;
            setterChase = runningSet && !load;
            followSet = setterChase ? throughSet : 0;
            softLoad = Mathf.MoveTowards(softLoad,freeRun ? 1 : 0,dt*12);
            reachLead = reachSide;
            if (!load) JumpFoot = -1;
            else if (JumpFoot==1) runningPhase = Mathf.Min(2,runningPhase+dt*rate);
            pending = true;
            // The gym boundary can cancel an entire velocity component in
            // one tick. Redirect the airborne shoe over a few frames.
            var previous = velocity;
            velocity = recovering ? Vector3.zero : Vector3.MoveTowards(velocity,player.Velocity,dt*22);
            velocity.y = 0;
            acceleration = Vector3.ClampMagnitude((velocity-previous)/dt,11);
            float speed = velocity.magnitude;
            float turn = Mathf.DeltaAngle(facing,yaw);
            cut = Mathf.MoveTowards(cut,cutting ? 1 : 0,dt*(cutting ? 9 : 5));
            turnRate = Mathf.Lerp(turnRate,turn/dt,1-Mathf.Exp(-18*dt));
            facing = yaw;
            world = Yaw(facing);
            inverse = Quaternion.Inverse(world);
            drive = Vector3.Lerp(drive,inverse*player.Drive,1-Mathf.Exp(-dt*25));
            time = Mathf.Repeat(time+dt,12f);
            landed = false;

            // Keep facing the net on short shuffles. Open the hips for the
            // crossover on a longer chase, with the shoulders still watching play.
            Vector3 local = inverse*velocity/Mathf.Max(speed,.7f);
            float side = Ease((Mathf.Abs(local.x)-.45f)/.47f);
            square = sidePass && side>.6f;
            chase = square ? chaseDistance : 0;
            // In a short shuffle the arms and the returning leg can move
            // sharply inwards on release. Keep their reaction in the hips
            // until weight has passed to the outside foot.
            // A brief reversal through zero speed is still one continuous
            // transfer of weight; release the support only after the step.
            bool activeSide = Mathf.Abs((inverse*velocity).x)>.08f || moving && shuffleLoad>0;
            float reaction = activeSide ? 1-Ease(2*chaseDistance) : 0;
            shuffleLoad = !sidePass || load ? 0 :
                Mathf.MoveTowards(shuffleLoad,reaction,dt*(reaction>shuffleLoad ? 14 : 5));
            gatherPending = sidePass;
            if (!sidePass) gatherDrop = gatherSpeed = 0;
            if (!sidePass || load) sideBrake = default;
            if (ChaseLoad<=0) chaseCentre = chaseShift = 0;
            float open = square ? 0 : Ease((speed-1.7f)/2.65f);
            float back = Ease((-local.z-.16f)/.52f);
            float angle = Mathf.Atan2(local.x,Mathf.Abs(local.z))*Mathf.Rad2Deg;
            float aim = angle * (.83f-.68f*side*(1-open)) * (1-2*back) * Ease(speed/1.7f);
            // The incoming velocity changes sides during a hard turn. Don't
            // use it to spin the hips a second time over the loaded ankle.
            aim *= 1-cut;
            if (sand)
            {
                // A player looking across a fast chase can turn through
                // side-on without changing from running to backpedalling.
                // Let the next slow step choose the new direction.
                if (speed<2.5f) runningBack=local.z<-.32f;
                float strideYaw=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
                if (runningBack) strideYaw=Mathf.DeltaAngle(180,strideYaw);
                aim=Mathf.Lerp(aim,Mathf.Clamp(strideYaw,-78,78),Ease((speed-2.5f)/1.85f));
            }
            bearing = Mathf.MoveTowards(bearing,Mathf.Lerp(bearing,aim,1-Mathf.Exp(-dt*20)),dt*280);
            direction = Yaw(-bearing)*local;
            float follow = 1-Mathf.Exp(-dt*16);
            armLead = Mathf.Lerp(armLead,Ease((local.z-.54f)/.41f),follow);
            shuffle = Mathf.Lerp(shuffle,side*(1-open),follow);
            // Match the arms to the chosen stride frame. A diagonal
            // chase may be a backpedal even while looking across the net.
            if(sand)back=Mathf.Lerp(back,runningBack ? 1 : 0,Ease((speed-2.5f)/1.85f));
            retreat = Mathf.Lerp(retreat,back,follow);
            effort = Mathf.Lerp(effort,Ease(speed/2.45f),follow);
            dash = Mathf.Lerp(dash,Ease((speed-2.9f)/3.9f),follow);
            settle = Mathf.Lerp(settle,Mathf.Max(0,-Vector3.Dot(local,drive)),follow);

            bool travel = speed > .08f;
            bool pivot = turnInPlace && !travel && !recovering && !load && effort<.08f;
            // The view can stop on a single mouse sample. Ease the torso
            // and arms into that heading without steering the player.
            if (pivot || turnLag!=0)
            {
                turnLag = Mathf.Clamp((turnLag-(pivot ? turn : 0))*Mathf.Exp(-28*dt),-8,8);
                if (Mathf.Abs(turnLag)<.001f) turnLag = 0;
            }
            if (!pivot) ShiftTo(-1,.20f);
            if (recovering)
            {
                // The landing solver owns both recovery steps. Keep the
                // braking lean and body clock running so that the return
                // to a ready stance preserves the trunk's velocity.
                for (int i=0;i<2;i++)
                {
                    int s = i*2-1;
                    var mark=origin+world*Ready(s);
                    if (sand)
                    {
                        // Both legs have been controlled by the dive. The
                        // returning step starts at the new brace, with no
                        // residual speed from the run before the save.
                        feet[i]=new Foot { anchor=mark, flat=mark, plant=origin, yaw=yaw+s*9 };
                    }
                    else
                    {
                        feet[i].anchor=mark;
                        feet[i].yaw=yaw+s*9;
                    }
                }
                if (sand) moving=first=false;
            }
            else if (!moving)
            {
                float errorLeft = RestError(0), errorRight = RestError(1);
                // Start transferring pressure as the hips begin to turn,
                // before the outside shoe leaves the floor.
                if (pivot && turnFoot<0 && Mathf.Abs(turn)>.04f && Mathf.Max(errorLeft,errorRight)>.09f)
                    ShiftTo(turn<0 ? 1 : 0,.235f);
                if (pivot && Mathf.Abs(turn)<.04f && Mathf.Max(errorLeft,errorRight)<=1)
                    ShiftTo(-1,.235f);
                if (travel || Mathf.Max(errorLeft,errorRight) > 1)
                {
                    // Push with the opposite leg. When pivoting, move the
                    // outside foot first, keeping the other planted until handover.
                    int swing = travel ? (Mathf.Abs(local.x) > .33f*Mathf.Abs(local.z) ? (local.x>0 ? 1 : 0) :
                        (local.z>0 ? 1 : 0)) : (errorRight-errorLeft+turn*.08f>0 ? 1 : 0);
                    // A reversal can pass through zero just as the returning
                    // shoe lands. Keep that new support and lift the previous
                    // one, preserving the phase of the opposite arm swing.
                    if (freeRun && travel && !load && effort>.08f && (feet[0].touched || feet[1].touched))
                        swing = feet[1].age>feet[0].age ? 1 : 0;
                    moving = first = true;
                    feet[1-swing].age = 0;
                    feet[1-swing].plant = origin;
                    feet[1-swing].travel = .34f;
                    feet[swing].age = 1;
                    Lift(ref feet[swing]);
                    if (pivot && (turnFoot>=0 || Mathf.Abs(turn)>.04f))
                    {
                        feet[swing].pivot = true;
                        ShiftTo(1-swing,.5f*PivotStep);
                    }
                }
            }
            if (sand)
            {
                // Keep the footprints through deceleration. Blend back to
                // the idle pose only once both feet have accepted weight.
                if (recovering || !player.Grounded) SandSupport=0;
                else SandSupport=Mathf.MoveTowards(SandSupport,moving ? 1 : 0,dt*(moving ? 24 : 5));
            }
            if (moving)
            {
                // Age counts steps, not seconds. One foot lands on each beat.
                // On stopping, finish the returning foot rather than freezing it.
                float cadence = 1.56f+.38f*speed+.62f*retreat+1.92f*shuffle;
                if(sand)
                {
                    // Shorter strides keep the returning foot close enough
                    // to arrest a cut. The long indoor flight leaves both
                    // feet off the ground through most of a sand stop.
                    float running=Ease((speed-1.36f)/2.14f);
                    float brake=Ease((-Vector3.Dot(velocity.normalized,acceleration)-2)/8);
                    cadence+=running*(.78f+.34f*brake)*(1-.46f*shuffle);
                }
                rate = Mathf.Lerp(cadence,5.4f,settle*(1-Ease(speed/1.5f)));
                if (!travel) rate = Mathf.MoveTowards(Mathf.Max(2.8f,rate),5.4f,dt*25);
                // A landing begins with a fast catch step. Lower cadence
                // over the next portion of swing, otherwise time-to-plant
                // and the predicted footprint jump together on touchdown.
                if (serveExit && first) settleCadence=1;
                else settleCadence=Mathf.Max(0,settleCadence-dt/.115f);
                if (first || settleCadence>0)
                    rate=Mathf.Lerp(rate,Mathf.Max(4.1f,rate),first ? 1 : Ease(settleCadence));
                if (travel) rate += Margin(4.9f*cut-rate,.37f);
                if (sand)
                {
                    // Finish a short gathering step even as speed falls.
                    // If a jump is announced between supports, bring the
                    // leading foot down in time for the final push.
                    rate=Mathf.Max(rate,3.3f);
                    if (sandPlant && feet[0].swinging && feet[1].swinging)
                    {
                        float steps=2-Mathf.Max(feet[0].age,feet[1].age);
                        rate=Mathf.Max(rate,Mathf.Min(5.2f,steps/Mathf.Max(dt,sandJump-.052f)));
                    }
                }
                if (pivot && (feet[0].pivot || feet[1].pivot)) rate = 1/PivotStep;
                // Keep one shoe down while reading a lateral pass. The wide
                // platform uses a quick close step rather than crossing over.
                if (square)
                {
                    // Start the gathering step sooner on a long chase. The
                    // blocking foot needs to be down before the hips brake.
                    float force = Vector3.Dot(velocity.normalized,acceleration);
                    float push = 5.9f*Ease(force/6);
                    // Keep the feet cycling through the stop. Coasting to
                    // walking cadence too soon can pull the inside foot off
                    // the floor as the trunk comes back up.
                    float collect = CollectRate*Ease(-force/8);
                    rate = Mathf.Max(rate,Mathf.Max(speed/.45f,chase*Mathf.Max(push,collect)));
                }
                support = .654f+.09f*dash-.145f*retreat-.357f*shuffle;
                if(sand)support+=.054f*shuffle;
                duty = square ? 1 : Mathf.Min(1,support*rate/Mathf.Max(.1f,speed));
                for (int i=0;i<2;i++) Advance(i,travel,dt);
                if (pivot && turnFoot>=0)
                {
                    // The moving foot will carry the next step. Transfer
                    // across the two footprints as the current foot lowers.
                    int swing = 1-turnFoot;
                    if (feet[swing].pivot && feet[swing].age>=1.5f)
                        ShiftTo(RestError(turnFoot)>.94f ? swing : -1,PivotStep);
                }
                // Complete the double support before restarting the arm
                // clock or lifting an outside foot that is still braking.
                if (!travel && !feet[0].swinging && !feet[1].swinging &&
                    feet[0].age>=0 && feet[1].age>=0) moving = false;
            }
            else for (int i=0;i<2;i++)
            {
                feet[i].roll = Mathf.MoveTowards(feet[i].roll,0,dt*105);
                shoes[i] = Roll(inverse*(feet[i].anchor-origin),feet[i].yaw-facing,feet[i].roll);
            }
            TurnBalance(dt);
            if (player.Charging && JumpFoot>=0)
                JumpWait = Mathf.Max(0,closeTicks-closeTick)*dt;
            Balance(player.Crouch);
            SeparateShoes();
            if (sand) AlignSandHips(dt);
            else SettleCrossing();
            LimitReach();
        }

        private void ShiftTo(int foot,float span)
        {
            if (turnFoot==foot) return;
            turnFoot = foot;
            turnSpan = span;
            turnTime = 0;
            initialShift = weightShift;
            initialRate = Vector3.ClampMagnitude(shiftRate,.85f);
            initialBend = turnBend;
        }

        private void TurnBalance(float dt)
        {
            if (turnSpan<=0) return;
            var target = Vector3.zero;
            if (turnFoot>=0)
            {
                var leg = feet[turnFoot];
                var mark = leg.swinging ? leg.target : leg.anchor;
                var offset = mark-origin-world*Yaw(turnLag)*(Vector3.forward*.037f);
                target = Vector3.ClampMagnitude(offset*.72f,.135f);
            }
            turnTime = Mathf.Min(turnSpan,turnTime+dt);
            float phase = turnTime/turnSpan;
            float mix = .5f-.5f*Mathf.Cos(phase*Mathf.PI);
            var before = weightShift;
            weightShift = Vector3.Lerp(initialShift,target,mix)+initialRate*(turnTime*(1-phase)*(1-phase));
            shiftRate = (weightShift-before)/dt;
            // The knees flex through double support and extend slightly
            // as the new supporting foot takes the weight.
            float depth = turnFoot<0 ? 0 : .034f;
            turnBend = Mathf.Lerp(initialBend,depth,mix)+2.1f*Mathf.Max(initialBend,depth)*mix*(1-mix);
            if (turnTime>=turnSpan && turnFoot<0)
            {
                turnSpan = 0;
                shiftRate = Vector3.zero;
            }
        }

        // The running serve enters this step from the ordinary gait, with
        // no preceding LongStride. Integrate support from the last complete
        // sample recorded by the rig, then coast under gravity to touchdown.
        internal void CoastTo(Vector3 goal,int lift,int touch,Vector3 serveCentre,Vector3 serveVelocity)
        {
            stride=new LongStride { goal=goal, lift=lift, touch=touch, plant=true,
                start=serveCentre, entrySpeed=serveVelocity };
        }

        internal void CoastTo(Vector3 goal,int lift,int touch,bool plant=false)
        {
            // A new plan can overlap the end of the previous absorption.
            // Carry its last displacement into the next push and ease it
            // out before toe-off, instead of losing it in one sample.
            var incoming = Vector3.ClampMagnitude(stride.lastDelta,.009f);
            stride = new LongStride { goal = goal, lift = lift, touch = touch,
                plant=plant && (JustPlanted || stride.plant && stride.age<=stride.lift),
                start=stride.lastMass, entrySpeed=stride.velocity,
                prior = stride.shift+incoming, approachDelta = incoming, shift = stride.shift };
        }

        // If a turn took the planted knee to its limit, the body may have
        // left the floor slightly below the planned arc. Start free flight
        // at the measured centre. The knee cannot add an impulse in midair.
        internal void ReleaseFromSupport(Vector3 residual)
        {
            if (!Coasting || stride.released || stride.age!=stride.lift+1 || stride.touch<=stride.lift) return;
            stride.released = true;
            if (stride.plant) stride.releaseShift=world*residual;
            else stride.start += world*residual*((float)stride.touch/(stride.touch-stride.lift));
        }

        // A serving approach is driven by the ordinary running clock, but
        // its hands are already carrying the toss. Anticipate the loss of
        // support from the real stance foot and the returning ankle.
        internal bool ServeStride(int lead,out int lift,out int touch,out int side)
        {
            serving = true;
            lift = touch = side = 0;
            if (lead!=43 || rate<=0 || velocity.magnitude<1 || feet[0].swinging==feet[1].swinging)
                return false;
            int swing = feet[0].swinging ? 0 : 1;
            side = swing*2-1;
            var stance = feet[1-swing];
            float travel = stance.travel-(origin-stance.plant).magnitude;
            float remaining = Mathf.Min(travel/velocity.magnitude,(duty-stance.age)/rate);
            lift = Mathf.Max(1,Mathf.FloorToInt(remaining/TrainingTrial.Dt));
            touch = Mathf.RoundToInt((2-feet[swing].age)/(rate*TrainingTrial.Dt));
            // Leave six ticks to absorb the landing and the final eleven
            // for extension. A slower toss can land late in this window.
            return lift>=3 && touch-lift>=6 && touch<=lead-17;
        }

        // Both feet leave the court between the penultimate push and the
        // braking step. Counterbalance the arm swing and lowering trunk so
        // the body mass follows a free arc, then allow the knee to yield.
        internal Vector3 LongStep(Vector3 centre)
        {
            if (!pending) return inverse*stride.shift;
            pending = false;
            const float dt = TrainingTrial.Dt;
            int frame = stride.age++;
            var before = stride.shift;
            if (frame<=stride.touch)
            {
                var raw = origin+world*centre;
                if (frame==0 && !stride.plant) stride.start = raw+stride.prior;
                float u = frame/(float)stride.touch;
                float span = stride.touch*dt;
                var target = Vector3.Lerp(stride.start,stride.goal,u)+Vector3.up*(4.905f*span*span*u*(1-u));
                if (stride.plant)
                {
                    // On the first support after the short stride, keep
                    // the arriving velocity. Integrate floor force only
                    // until toe-off, followed by the same free parabola as
                    // the ball. This avoids a second bounce before closing.
                    float time=(frame+1)*dt, end=span+dt;
                    float load=(stride.lift+1)*dt, active=Mathf.Min(time,load);
                    var gravity=Vector3.down*4.905f;
                    var pressure=(stride.goal-stride.start-(stride.entrySpeed+gravity*end)*end)/
                        (load*(end-.5f*load));
                    pressure.y=Mathf.Max(0,pressure.y);
                    target=stride.start+(stride.entrySpeed+gravity*time)*time+
                        pressure*(active*(time-.5f*active))+
                        stride.releaseShift*((end-time)/(end-load));
                }
                var error = target-raw;
                float gap = error.magnitude;
                if (gap>.072f) error *= (.072f+.018f*(1-Mathf.Exp((.072f-gap)/.018f)))/gap;
                float remain = 1-Mathf.Clamp01(frame/(float)stride.lift);
                stride.shift = Vector3.Lerp(error,stride.prior,Ease(remain))+
                    stride.approachDelta*(frame*remain*remain);
                if (stride.plant) stride.shift=error;
                var mass=raw+stride.shift;
                if (frame>0) stride.velocity=(mass-stride.lastMass)/dt;
                stride.lastMass=mass;
                if (frame==stride.touch)
                {
                    stride.compression = stride.shift;
                    stride.arrivalSpeed = Vector3.ClampMagnitude((stride.shift-before)/dt,2.1f);
                }
            }
            else
            {
                float age = (frame-stride.touch)*dt;
                float u = Mathf.Clamp01(age/.067f);
                stride.shift = ((1+2*u)*stride.compression+age*stride.arrivalSpeed)*((1-u)*(1-u));
                if (u>=1) stride = default;
            }
            if (stride.touch>0) stride.lastDelta = stride.shift-before;
            return inverse*stride.shift;
        }

        // Use the mass of the animated rig, including the alternating arms
        // and legs. The correction is computed once per physical tick, so
        // refreshing a camera cannot advance either flight or absorption.
        internal Vector3 Carry(Vector3 centre,float blend,float platformDrop)
        {
            const float dt = TrainingTrial.Dt;
            if (pending)
            {
                pending = false;
                var before = shift;
                Vector3 raw = origin+world*centre;
                // The low platform is applied after the running pose. Keep
                // its release velocity, then offset only the extra motion
                // introduced by unfolding the torso after ball release.
                if (!airborne || !setterChase)
                {
                    dropLine = platformDrop;
                    dropRate = Mathf.Clamp((platformDrop-lastDrop)/dt,-1.25f,1.25f);
                }
                else dropLine += dt*dropRate;
                lastDrop = platformDrop;
                bool clear = feet[0].swinging && feet[1].swinging;
                if (clear && !lastClear && measured && !load && (blend>.95f || sandReceive && (blend>.58f || velocity.sqrMagnitude>4)))
                {
                    ref var lead=ref feet[feet[0].age>feet[1].age ? 0 : 1];
                    float span = dt+(lead.TouchAge-lead.age)/rate;
                    if(sand && !sandPlant && span>.162f && lead.earlier==0)
                    {
                        // A foot that landed behind the hips cannot carry
                        // the athlete for a full stride. Lower the returning
                        // foot early to accept that load. Keep the next
                        // support beat so the arm cycle does not reset.
                        lead.catchFrom=lead.age;
                        lead.earlier=Mathf.Min(.42f,rate*(span-.153f));
                        span-=lead.earlier/rate;
                    }
                    // A short load on a trailing foot sometimes leaves almost
                    // a full step until the opposite sole takes weight.
                    if (span>.06f && span<(sand ? .272f : .21f))
                    {
                        launch = previousCentre;
                        // A quick return stride can begin while the previous
                        // step still holds the hips behind the motor. Keep
                        // that existing travel at toe-off. Clipping it to
                        // the normal stride allowance moves the pelvis in
                        // one tick, before the new support foot can load.
                        launchReach=sand ? Vector3.ProjectOnPlane(shift,Vector3.up).magnitude : 0;
                        launchDrop=sand ? Mathf.Abs(shift.y) : 0;
                        // Account for the push into the next step and the
                        // remaining lean from the last one. Freeze this
                        // heading at toe-off, including on a sharp turn.
                        // On sand a short braking step can reverse before
                        // the next footprint loads. Absorb more of the
                        // requested slowdown at this last toe push, while
                        // both the lean and the old speed still point ahead.
                        float braking=sand && freeRun && !sandPlant && !sandReceive ?
                            Ease((-Vector3.Dot(velocity.normalized,acceleration)-3)/7) : 0;
                        var pace = velocity+acceleration*((.5f+.17f*braking)*span)-.75f*shift/span;
                        launchSpeed = Vector3.Lerp(pace,centreSpeed,.23f-.10f*braking);
                        launchSpeed.y = 4.905f*Mathf.Min(span,.21f);
                        push = Vector3.ClampMagnitude(centreSpeed-launchSpeed,1.5f);
                        flight = 0;
                        redirect = freeRun;
                        steadyRelease=Vector3.Dot(acceleration,velocity)>-.05f;
                        airborne = true;
                    }
                }
                if (airborne)
                {
                    flight += dt;
                    // A short toe roll links the measured support velocity
                    // to a free arc of constant horizontal momentum.
                    var target = launch+launchSpeed*flight-Vector3.up*(4.905f*flight*flight)
                        +push*(.011f*(1-Mathf.Exp(-flight/.011f)));
                    var delta = target-raw;
                    float up = delta.y;
                    delta.y = 0;
                    float reach = delta.magnitude;
                    // Preserve the live controls if a sudden input or a wall
                    // puts the original landing beyond a normal stride.
                    // On releasing a low set, let the hips coast as the
                    // torso unfolds. The approach and the collision use
                    // the original platform target right through contact.
                    float give = redirect ? 1 : followSet;
                    float span = Mathf.Max(launchReach,Mathf.Lerp(.115f,.245f,give));
                    float reserve = Mathf.Lerp(.035f,.047f,give);
                    if (reach>span) delta *= (span+reserve*(1-Mathf.Exp((span-reach)/reserve)))/reach;
                    float slack = sandReceive ? .082f :
                        up<0 ? (redirect ? .068f : .053f) : (redirect ? .052f : .026f);
                    slack=Mathf.Max(slack,launchDrop);
                    if (Mathf.Abs(up)>slack)
                        up = Mathf.Sign(up)*(slack+.014f*(1-Mathf.Exp((slack-Mathf.Abs(up))/.014f)));
                    shift = delta+Vector3.up*up;
                    if (setterChase && (followSet>0 || platformDrop>0))
                    {
                        // The feet stay on their own arcs. The upper body,
                        // thighs and half the shins carry 85% of body mass.
                        float recover = Mathf.Clamp(platformDrop-dropLine,-.05f,.05f);
                        shift += world*new Vector3(0,1,.28f)*(.85f*recover);
                    }
                    // Arm swing fades as the motor slows. A running
                    // stride still needs a foot on the sand to brake.
                    bool freeSand=sand && redirect && freeRun && !sandPlant;
                    if (!clear || load || (!setterChase && !sandReceive && !freeSand && blend<.92f) || flight>(sand ? .272f : .21f))
                    {
                        airborne = false;
                        impact = shift;
                        impactSpeed = Vector3.ClampMagnitude((shift-before)/dt,2.1f);
                        release = .165f+.07f*Ease((impact.magnitude-.056f)/.07f);
                        catchStep=setterChase && followSet==0 && !load ?
                            Ease((platformDrop-.025f)/.052f)*Ease((-Vector3.Dot(velocity.normalized,acceleration)-3)/6)*
                            Ease((3.65f-velocity.magnitude)/1.10f) : 0;
                        float lateralSpeed = Mathf.Abs((inverse*launchSpeed).x);
                        bool lateral=cut<=0 && lateralSpeed>Mathf.Max(1.5f,.86f*launchSpeed.magnitude);
                        bool hardStop=sand && !sandPlant && launchSpeed.magnitude>2.3f &&
                            (shift.x*shift.x+shift.z*shift.z)>.057f*.057f;
                        // A change of direction can leave little position
                        // error at touchdown but substantial relative speed.
                        // Include that case in the longer support transfer.
                        var slip=Vector3.ProjectOnPlane((raw+shift-previousCentre)/dt-velocity,Vector3.up);
                        bool turning=freeSand && !sandReceive && slip.sqrMagnitude>.68f*.68f &&
                            Vector3.Dot(slip.normalized,acceleration)<-4;
                        brakeLanding = redirect && freeRun && !load && !setterChase &&
                            (turning || (lateral || hardStop) && Vector3.Dot(launchSpeed.normalized,acceleration)<-4);
                        if (brakeLanding)
                        {
                            // A lateral landing has to brake the incoming mass,
                            // even as the shoulders turn back over the new base.
                            impact = raw+shift-origin;
                            impactSpeed = Vector3.ClampMagnitude((raw+shift-previousCentre)/dt-velocity,2.1f);
                            float entry=hardStop ? launchSpeed.magnitude : lateralSpeed;
                            release = Mathf.Lerp(.30f,.48f,Ease((entry-1.45f)/1.15f));
                            if(turning)release=Mathf.Max(release,Mathf.Lerp(.36f,.51f,Ease((slip.magnitude-.68f)/1.1f)));
                        }
                        else if (catchStep>0)
                        {
                            // As the arms leave the running cycle, the
                            // shoulders square to the incoming pass. Brake
                            // the mass over the loaded foot during this turn
                            // rather than following both shoulders sideways.
                            catchOffset=raw+shift-origin;
                            catchVelocity=Vector3.ClampMagnitude(Vector3.ProjectOnPlane(
                                (raw+shift-previousCentre)/dt-velocity,Vector3.up),1.14f);
                            catchGoal=world*Vector3.forward*.071f-.018f*velocity.normalized;
                            release=Mathf.Lerp(release,.214f,catchStep);
                        }
                        absorb = 0;
                    }
                }
                else if (absorb<release)
                {
                    absorb = Mathf.Min(absorb+dt,release);
                    float u = absorb/release;
                    // For a lateral stop measure the incoming velocity and
                    // displacement relative to the moving footwork reference.
                    // Ease the changing posture back in with the same curve.
                    var start = brakeLanding ? impact+origin-raw : impact;
                    shift = ((1+2*u)*start+absorb*impactSpeed)*((1-u)*(1-u));
                    if(sand && brakeLanding)
                    {
                        // Carry the incoming descent through the load.
                        // A lateral stop can reverse before the arms swing
                        // again. Arm swing weight must not raise and then
                        // drop the pelvis over the same support foot.
                        float t=absorb;
                        float height=impact.y+impactSpeed.y*.044f*(1-Mathf.Exp(-t/.044f));
                        shift.y=(height+origin.y-raw.y)*(1-Ease(t/Mathf.Min(release,.335f)));
                    }
                    if (catchStep>0)
                    {
                        var offset=Vector3.Lerp(catchOffset,catchGoal,Ease(u))+
                            catchVelocity*absorb*(1-u)*(1-u);
                        var line=origin+offset-raw;
                        line.y=shift.y;
                        shift=Vector3.Lerp(shift,line,catchStep*(1-Ease((u-.74f)/.26f)));
                    }
                }
                // The visible platform can unwind earlier than the running
                // pose. Remember the amount actually applied; the next
                // stride cannot launch from a hidden, unweighted offset.
                var applied=sand ? AppliedShift(blend) : shift;
                centreSpeed = (raw+applied-previousCentre)/dt;
                previousCentre = raw+applied;
                measured = true;
                lastClear = clear;
            }
            return inverse*AppliedShift(blend);
        }
        private Vector3 AppliedShift(float blend)
        {
            float strength=Ease(blend);
            if (setterChase)
            {
                float carry=airborne ? 1 : 1-Ease(absorb/.2f);
                strength=Mathf.Lerp(strength,1,carry);
            }
            if(SandBrake)
            {
                // Lowering the arms can finish earlier than the stop. Keep
                // lateral momentum through that pose change while releasing
                // the vertical allowance for the low passing platform.
                // A braking landing already eases the mass back to the
                // stance over its own release time. A second fade tied to
                // arm swing would pull it back before the next step lands.
                float follow=airborne || brakeLanding ? 1 : 1-Ease((absorb-.045f)/.285f);
                var carried=shift*Mathf.Lerp(strength,1,follow);
                // The final footfall often happens after the arms have
                // stopped pumping. Let its vertical offset unload through
                // the support knee instead of vanishing at touchdown.
                float weight=airborne ? (sandPlant ? 0 : 1) :
                    brakeLanding ? 1 : 1-Ease(absorb/.115f);
                carried.y=shift.y*Mathf.Lerp(strength,1,weight);
                return sandBrakeWeight>=1 ? carried : Vector3.Lerp(shift*strength,carried,Ease(sandBrakeWeight));
            }
            return shift*strength;
        }

        // A fast lateral dig needs one short step towards the ball.
        // Changing just one footprint uses the ordinary swing and return
        // arcs. The opposite sole stays on its original court mark.
        private Vector3 RestTarget(int side) => Ready(side)+(reachLead==side ?
            new Vector3(side*.132f,0,.058f) : Vector3.zero);

        // Split braking between the two outside-foot contacts. During
        // the intervening swing the inside shoe is behind the hips, so
        // it can support their weight but cannot supply a hard stop.
        internal void BrakeChase(bool released)
        {
            const float dt = TrainingTrial.Dt;
            if (sideBrake.weight>0)
            {
                sideBrake.time += dt;
                float remaining = sideBrake.time-sideBrake.load-1/CollectRate;
                sideBrake.weight = Mathf.Min(sideBrake.weight,1-Ease((remaining-.21f)/.18f));
                if (!released || sideBrake.weight<1 && remaining<.21f)
                    sideBrake.weight = Mathf.Max(0,sideBrake.weight-dt/.105f);
                return;
            }
            if (!released || DriveLoad<.95f || velocity.magnitude<3) return;
            var leading = feet[(inverse*velocity).x<0 ? 0 : 1];
            if (leading.swinging || leading.age>.22f) return;
            var axis = velocity.normalized;
            float brake = -Vector3.Dot(acceleration,axis);
            if (brake<7) return;
            float entry = Vector3.Dot(massSpeed,axis);
            if (entry<2 || entry>6) return;
            float supportTime = dt+(1-leading.age)/CollectRate;
            var end = origin+velocity*(.5f*(velocity.magnitude/brake-dt));
            float distance = Vector3.Dot(end-lastMass,axis);
            // The area under both linear decelerations and the free
            // portion must equal the distance to the motor's stop point.
            float roll = (distance-.5f*supportTime*entry)/(.5f*(supportTime+.21f)+1/CollectRate);
            if (roll<=0 || roll>=entry) return;
            sideBrake = new LateralBrake { start=lastMass, direction=axis, time=dt, weight=1,
                load=supportTime, entry=entry, roll=roll };
        }

        // The motor already supplies the lateral push and braking force.
        // Slow the side-to-side motion of mass *relative* to that track:
        // a leg reaching the end of its swing must not brake the whole
        // player before the sole is down. Pose refreshes reuse the shift.
        internal Vector3 BraceChase(Vector3 centre)
        {
            if (pending)
            {
                pending = false;
                float response = Mathf.Lerp(.089f,.072f,ShuffleSupport);
                chaseCentre = Mathf.Lerp(chaseCentre,centre.x,1-Mathf.Exp(-TrainingTrial.Dt/response));
                chaseShift = chaseCentre-centre.x;
                var b = sideBrake;
                if (b.weight>0)
                {
                    float firstLoad = Mathf.Min(b.time,b.load);
                    float coast = Mathf.Clamp(b.time-b.load,0,1/CollectRate);
                    float stop = Mathf.Clamp(b.time-b.load-1/CollectRate,0,.21f);
                    float distance = firstLoad*(b.entry-.5f*(b.entry-b.roll)*firstLoad/b.load)
                        +b.roll*(coast+stop*(1-.5f*stop/.21f));
                    float goal = (inverse*(b.start+b.direction*distance-origin)).x;
                    chaseShift = Mathf.Lerp(chaseShift*DriveLoad,Mathf.Clamp(goal-centre.x,-.12f,.12f),b.weight);
                }
                var mass = origin+world*(centre+Vector3.right*(chaseShift*ChaseLoad));
                massSpeed = (mass-lastMass)/TrainingTrial.Dt;
                lastMass = mass;
            }
            return Vector3.right*chaseShift;
        }

        private float RestError(int i)
        {
            int side = i*2-1;
            float distance = (feet[i].anchor-origin-world*RestTarget(side)).magnitude;
            float yaw = Mathf.Abs(Mathf.DeltaAngle(feet[i].yaw,facing+side*9));
            return Mathf.Max(distance/.045f,yaw/13);
        }

        // The free leg folds as soon as the other foot takes weight.
        // The pelvis needs a push to recover the wide stance's lost height.
        // Integrate once per simulation tick, including during replay.
        internal float RecoverGather(float required)
        {
            if (!gatherPending) return Mathf.Max(required,gatherDrop);
            gatherPending = false;
            const float dt = TrainingTrial.Dt;
            if (required>=gatherDrop)
            {
                gatherSpeed = Mathf.Min(.24f,(required-gatherDrop)/dt);
                gatherDrop = required;
            }
            else
                gatherDrop = Mathf.SmoothDamp(gatherDrop,required,ref gatherSpeed,.106f,1,dt);
            return gatherDrop;
        }

        private static void Lift(ref Foot foot)
        {
            foot.swinging = true;
            foot.bracing = false;
            foot.earlier=0;
            foot.avoidance = Vector3.zero;
            foot.stagger = 0;
            foot.committed = foot.swerved = foot.softPlant = foot.collecting = false;
            foot.pinSpan = 0;
            foot.liftAt = foot.age;
            foot.toeOff = foot.roll;
            foot.swingYaw=foot.yaw;
            foot.swingEase=0;
        }

        private Vector3 Landing(int side)
        {
            float stride = Ease(velocity.magnitude/1.68f);
            float width = .096f+.035f*retreat+(square ? .25f : .212f)*shuffle;
            // Place the foot under the body as it descends. The heel rolls
            // forward during support, so a retreat needs more reach behind.
            float length = .166f+.031f*dash+.126f*retreat+.030f*settle;
            var reach = new Vector3(side*width+direction.x*(.158f-.037f*shuffle),0,direction.z*length);
            var goal = Vector3.Lerp(RestTarget(side),Yaw(bearing)*reach,stride);
            if (chase>0)
            {
                // Bring the inside foot under the pelvis during the drive,
                // then step just beyond the shoulder to accept the load.
                // The closing step reopens a stable base after braking.
                float place = direction.x*side>0 ? .30f : .104f+.25f*settle;
                var target = new Vector3(side*place,0,side*.042f);
                goal = Vector3.Lerp(goal,target,chase*Ease((velocity.magnitude-1.62f)/.98f));
                if (first) goal.x += side*.097f*chase;
            }
            return goal;
        }

        // Select the foot in early swing. On a running toss both feet
        // can be in the air as the penultimate step is about to land.
        internal void CloseStride(Vector3 goal, int ticks, bool jump = false)
        {
            int i = feet[0].swinging && (!feet[1].swinging || feet[0].age<feet[1].age) ? 0 : 1;
            var swing = feet[i];
            if (!swing.swinging || swing.age>1.85f) return;
            closingFoot = i;
            if (jump)
            {
                JumpFoot = i;
                JumpWait = ticks*TrainingTrial.Dt;
                runningPhase = swing.age;
            }
            lastStep = swing.flat;
            lastGoal = goal+world*new Vector3((2*i-1)*(jump ? .158f : .146f),0,jump ? 0 : .035f);
            lastDrive = Vector3.ClampMagnitude(swing.speed*(ticks*TrainingTrial.Dt),(lastGoal-lastStep).magnitude*1.8f);
            closeTick = 0;
            closeTicks = ticks;
            lastPhase = Mathf.InverseLerp(swing.liftAt,swing.TouchAge,swing.age);
            lastYaw = facing+(2*i-1)*8;
        }

        // When the inside foot alone would land behind the moving mass,
        // shorten the outside step to the same beat. Commit only if the
        // unweighted shoe has time to reach a wide braking stance.
        private void PlanSideStop(ref Foot foot, int side, float dt)
        {
            float span = (1-foot.age)/rate;
            float speed = velocity.magnitude;
            if (span<=.10f || side*(inverse*velocity).x<=.88f*speed) return;
            float brake = -Vector3.Dot(velocity.normalized,acceleration);
            if (brake<=4) return;
            var stop = origin+velocity*(.5f*Mathf.Max(0,speed/brake-dt));
            var mark = stop+world*new Vector3(side*.26f,0,side*.042f);
            if ((mark-foot.anchor).magnitude>=5.6f*span) return;
            foot.target = mark;
            foot.heading = facing+side*9;
            foot.bracing = foot.collecting = true;
        }

        private void Advance(int i, bool travel, float dt)
        {
            ref Foot foot = ref feet[i];
            float priorRoll=foot.roll;
            foot.touched = false;
            int side = i*2-1;
            foot.age += dt*rate;
            float low = Mathf.Max(shuffle,retreat);
            float touch = effort*(3+5*dash+10*retreat);
            float height = 0;
            Vector3 flat = foot.anchor;
            float yaw = foot.yaw;
            if (!foot.swinging)
            {
                foot.stagger = Mathf.MoveTowards(foot.stagger,0,dt*4);
                // Near a stop the movement vector no longer indicates a
                // side step. Finish the support beat before lifting its toe.
                bool sideStep = square || shuffleLoad>0 && velocity.sqrMagnitude<.49f;
                float progress = Mathf.Clamp01(sideStep ? foot.age :
                    Mathf.Max(foot.age/duty,(origin-foot.plant).magnitude/foot.travel));
                if (sand) progress=SandLoad(i,side,progress);
                // On the first retreat after a sprint the old plant can be
                // well ahead of a normal back step. Release the toe before
                // the hip reaches full extension over that longer lever.
                else if (freeRun && !load && (inverse*velocity).z<-.8f)
                    progress = Mathf.Max(progress,Mathf.Clamp01((inverse*(foot.anchor-origin)).z/.316f));
                // A crossed footprint can be farther out than a standard
                // side step. Push off that outside toe before the pelvis
                // outruns the supporting leg and drags it back in midair.
                if (!square && !load && foot.committed && !foot.softPlant)
                {
                    var toe = foot.anchor+Yaw(foot.yaw)*new Vector3(0,0,.181f);
                    float lateral = -side*(inverse*velocity).x;
                    if (lateral>2.25f)
                        progress = Mathf.Max(progress,Mathf.Clamp01(side*(inverse*(toe-origin)).x/.484f));
                }
                // A wide lateral footprint can already exceed the reach
                // heuristic on the step it lands. Let a newly loaded foot
                // take weight before treating it as the trailing toe.
                // Loading does not end just because the passing arms
                // have returned to ready. Allow the same transfer for a
                // recovery run or a cut with no ball.
                if(sand && feet[1-i].swinging && foot.age<.076f*rate)
                {
                    var lever=foot.anchor-origin;
                    lever.y=0;
                    if(lever.sqrMagnitude<.555f*.555f &&
                        Vector3.Dot(lever,velocity.normalized)>-.31f)
                        progress=Mathf.Min(progress,.997f);
                }
                float push = effort*(37+8*dash-25*low);
                foot.roll = touch*(1-Ease(progress/.31f)) + push*Ease((progress-.36f)/.65f);
                if (sand)
                {
                    // Raise the heel before turning on the ball of the foot.
                    // Rotate around that point instead of dragging the toes.
                    float error=Mathf.DeltaAngle(foot.yaw,sandYaw+side*(9-6*effort));
                    float pressure=Ease((Mathf.Abs(error)-22)/22);
                    foot.roll=Mathf.Max(foot.roll,17*pressure);
                    float turn=Ease((priorRoll-2)/12)*pressure*Mathf.Clamp(error,-245*dt,245*dt);
                    yaw=foot.yaw+turn;
                    foot.anchor+=(Yaw(foot.yaw)*Vector3.forward-Yaw(yaw)*Vector3.forward)*.166f;
                    foot.yaw=yaw;
                    flat=foot.anchor;
                }
                if (travel && progress >= 1 && closingFoot<0)
                {
                    Lift(ref foot);
                    if (!sand && freeRun && !load && !square && cut<=0 && feet[1-i].swinging)
                        PlanSideStop(ref foot,side,dt);
                }
            }
            if (foot.swinging)
            {
                float touchAge = foot.TouchAge;
                float t = Mathf.InverseLerp(foot.liftAt,touchAge,foot.age);
                if(foot.earlier>0)
                {
                    float carry=Mathf.InverseLerp(foot.catchFrom,touchAge,foot.age);
                    t=Mathf.Lerp(Mathf.InverseLerp(foot.liftAt,2,foot.age),t,Ease(carry/.72f));
                }
                // Unload the toes before accelerating horizontally. Stop
                // the forward motion just before the sole takes weight.
                float easeOut = 1-Ease(t/.17f);
                float easeIn = Ease((t-.72f)/.20f);
                float u = Ease(t-(freeRun ? .021f : .012f)*easeOut+(.022f+.007f*(1-effort))*easeIn);
                float until = (touchAge-foot.age)/rate;
                // Re-estimate the next foothold while airborne. At constant
                // speed it is stationary in world space. A small negative
                // time on touchdown accounts for the fractional physics tick.
                // Open the returning foot towards the next support angle.
                // Once loaded, the same sole stays fixed in the court.
                float lag = foot.pivot ? turnLag : turnRate*cut*Mathf.Clamp(until+.071f,.06f,.128f);
                var target = origin + velocity*until + world*Yaw(lag)*Landing(side);
                if (airborne && freeRun && !load)
                {
                    // A sprint command in mid-stride changes the motor's
                    // pace now, but the hips cannot accelerate until the
                    // next contact. Bring the heel back under that arc.
                    var front = world*Vector3.forward;
                    float change = Vector3.Dot(front,velocity-launchSpeed);
                    float running = Ease((Vector3.Dot(front,velocity)-2.1f)/1.2f);
                    float push = Ease(drive.z/.38f)*Ease(flight/.065f)*Ease((change-.44f)/.31f);
                    target -= front*(running*push*Mathf.Min(.11f,.081f*Mathf.Max(0,change-.23f)));
                }
                // In a tight turn, the shoe on the outside of the arc has
                // to open past the other toe before taking weight. Measure
                // the width in the projected landing frame rather than the
                // present one: the hips are still rotating during swing.
                if (cut>0 && side*turnRate>0)
                {
                    var across = world*Yaw(turnRate*Mathf.Clamp(until,0,.15f))*Vector3.right*side;
                    var other = feet[1-i];
                    var supportMark = other.swinging && other.age>foot.age ? other.flat : other.anchor;
                    float gap = Vector3.Dot(target-supportMark,across);
                    float open = cut*Ease((t-.18f)/.42f)*Ease(side*turnRate/55);
                    target += across*(open*Margin(.12f-gap,.064f));
                }
                if (chase>0 && side*direction.x<0 && !feet[1-i].swinging)
                {
                    // Aim the inside shoe beside the planted one, rather
                    // than swinging through it and needing a late swerve.
                    float width = side*(inverse*(target-feet[1-i].anchor)).x;
                    target += world*Vector3.right*(side*chase*Margin(.211f-width,.026f));
                }
                float toe = facing+bearing+side*(9-6*effort)+lag;
                if (foot.collecting)
                {
                    // Keep this footprint as a shuffle slows through walking
                    // speed. A reversal belongs to the following step.
                    target = foot.target;
                    toe = foot.heading;
                }
                else if (chase>0 && side*direction.x>0)
                {
                    // The last outside step lands at the stopping mark.
                    // Forecast the remaining distance under the measured
                    // braking force, accounting for discrete velocity steps.
                    float brake = -Vector3.Dot(velocity.normalized,acceleration);
                    if (brake>4)
                    {
                        float coast = velocity.magnitude/brake;
                        float finish = chase*Ease((.36f-coast)/.12f)*Ease((brake-4)/4);
                        var stop = origin+velocity*(.5f*Mathf.Max(0,coast-dt));
                        target = Vector3.Lerp(target,stop+world*Ready(side),finish);
                        toe = Mathf.LerpAngle(toe,facing+side*9,finish);
                        if (finish>.995f)
                        {
                            // A late release cannot pull an extended ankle
                            // back underneath the player in one tick. Limit
                            // the change at the actual point along the arc.
                            if (u>.01f) target=Vector3.MoveTowards(foot.target,target,.008f/u);
                            foot.collecting = true;
                        }
                    }
                }
                // Commit as the sole approaches the court. Recalculating
                // a whole stride on the final tick pulls a planted shoe
                // backwards if the player brakes or turns during touchdown.
                float adjust = t<.55f ? 1 : Ease(until/.07f);
                foot.target = Vector3.Lerp(foot.target,target,adjust);
                foot.heading = Mathf.LerpAngle(foot.heading,toe,adjust);
                if (sand)
                {
                    flat=SandStep(foot,until,dt);
                    // Interpolate the remaining angle from this tick's yaw.
                    // A target crossing 180 degrees must not flip the arc.
                    float blend=Mathf.InverseLerp(foot.swingEase,1,u);
                    float gap=Mathf.Abs(Mathf.DeltaAngle(foot.swingYaw,foot.heading));
                    blend=Mathf.Max(blend,dt*12*Ease((gap-27)/44));
                    float turn=Mathf.LerpAngle(foot.swingYaw,foot.heading,blend);
                    yaw=Mathf.MoveTowardsAngle(foot.swingYaw,turn,dt*610);
                    foot.swingYaw=yaw;
                    foot.swingEase=u;
                }
                else
                {
                    flat = Vector3.Lerp(foot.anchor,foot.target,u);
                    // A braking crossover can leave the support on the far
                    // side of both hips. Step past its toes, rather than driving
                    // the other foot sideways out of reach of the pelvis.
                    if (!feet[1-i].swinging && !foot.pivot && !square && direction.x*side<-.35f)
                    {
                        float behind = side*(inverse*(feet[1-i].anchor-origin)).x;
                        float cross = Ease((behind-.12f)/.30f)*Ease((3.55f-velocity.magnitude)/1.9f);
                        foot.stagger = Mathf.Max(foot.stagger,cross);
                    }
                    flat += world*Vector3.forward*(.109f*foot.stagger*Ease((t-.18f)/.54f));
                    if (foot.avoidance.sqrMagnitude>0)
                    {
                        float span = Mathf.Clamp(2-foot.avoidAt,.001f,.68f);
                        flat += foot.avoidance*(1-Ease((foot.age-foot.avoidAt)/span));
                    }
                    yaw = Mathf.LerpAngle(foot.yaw,foot.heading,u);
                }
                if (closingFoot==i)
                {
                    // Shorten the swing, preserving its incoming speed and
                    // bringing the foot to rest on the court before loading.
                    closeTick++;
                    float close = (float)closeTick/closeTicks;
                    float smooth = Ease(close);
                    float slide = JumpFoot==i ? close : CloseProgress(close,closeTicks);
                    flat = Vector3.Lerp(lastStep,lastGoal,Ease(slide))+lastDrive*(slide*(1-slide)*(1-slide));
                    yaw = Mathf.LerpAngle(yaw,lastYaw,smooth);
                    t = Mathf.Lerp(t,Mathf.Lerp(lastPhase,1,close),smooth);
                    if (closeTick<closeTicks) t = Mathf.Min(t,.9999f);
                    else
                    {
                        foot.age = 2;
                        until = 0;
                        closingFoot = -1;
                    }
                }
                // Rolling off the toe already raises the heel. Do not stack
                // a full sprint's shin recovery on top of that rise at a jog.
                // Keep the plant, takeoff and landing marks unchanged.
                // An attack drill retains its role after ball-down. Its
                // return run uses the same reduction as free training.
                // A jump request redirects a foot that is already swinging.
                // Keep the heel on its current arc as the plant closes.
                float jog = Mathf.Max(softLoad,relaxed)*(1-Ease(dash/.86f))*(1-low);
                float fold = effort*(51+20*dash-33*low-13*jog);
                foot.roll = Mathf.Lerp(foot.toeOff,fold,Ease(t/.23f));
                foot.roll = Mathf.Lerp(foot.roll,touch,Ease((t-.23f)/.69f));
                float clearance = .032f+effort*(.085f+.132f*dash-.054f*low);
                height = clearance*Arc(t)*(1-.40f*jog);
                if (t >= 1)
                {
                    foot.anchor = flat;
                    foot.plant = origin+velocity*until;
                    foot.travel = support;
                    foot.yaw = yaw;
                    // A bracing foot lands a beat early and keeps that extra
                    // beat of support. Preserve the two-beat arm cycle.
                    foot.age -= 2;
                    foot.swinging = first = false;
                    foot.pivot = false;
                    landed = foot.touched = true;
                }
            }
            if (sand) foot.roll=Mathf.MoveTowards(priorRoll,foot.roll,dt*405);
            foot.speed = (flat-foot.flat)/dt;
            foot.flat = flat;
            shoes[i] = Roll(inverse*(flat-origin)+Vector3.up*height, yaw-facing, foot.roll);
        }

        private float SandLoad(int i,int side,float progress)
        {
            // Release a trailing or crossed foot before it locks the knee.
            // For a short stop keep the last support until the opposite
            // foot is down, subject to the same reach limits.
            var offset=feet[i].anchor-origin;
            offset.y=0;
            float reach=offset.magnitude;
            float behind=-Vector3.Dot(offset,velocity.normalized);
            float release=Ease((behind+.04f)/.20f);
            progress=Mathf.Max(progress,release*Ease((reach-.19f)/.25f));
            float crossed=-side*(Yaw(-bearing)*(inverse*offset)).x;
            progress=Mathf.Max(progress,Ease((crossed+.023f)/.165f));
            bool gather=velocity.sqrMagnitude<4.41f && feet[1-i].swinging && reach<.43f && crossed<.09f;
            return (sandPlant && reach<.595f) || gather ? Mathf.Min(progress,.997f) : progress;
        }

        // Solve the remaining swing from the actual footprint and speed.
        // A late change of direction can shorten this step, but cannot
        // reverse it instantly. Leave any residual error for the next step.
        private static Vector3 SandStep(in Foot foot,float until,float dt)
        {
            float count=Mathf.Max(1,until/dt+1);
            var delta=foot.target-foot.flat;
            delta.y=0;
            var speed=foot.speed;
            speed.y=0;
            // Minimum squared acceleration for N discrete samples, with
            // zero speed at touchdown. Bound the remaining braking distance.
            var next=speed*(1-1/count)+(delta/dt-.5f*(count-1)*speed)*(6/(count*(count+1)));
            // A late cut can move the next footprint by several hand
            // widths. Reserve a quicker swing and braking phase when
            // the current foot would otherwise land behind the hip.
            float demand=(next-speed).magnitude/dt;
            float acceleration=140+48*Ease((demand-111)/65);
            next=Vector3.MoveTowards(speed,next,dt*acceleration);
            next=Vector3.ClampMagnitude(next,Mathf.Min(12,Mathf.Max(0,until)*acceleration));
            return foot.flat+dt*next;
        }

        // Let the pelvis turn with the loaded stance. Turning both knees
        // straight towards the ball while the feet straddle the old heading
        // folds one knee through the opposite thigh. Ease this limit away
        // with sole clearance, and share the turn with the spine.
        private void AlignSandHips(float dt)
        {
            var across=shoes[1].Ankle-shoes[0].Ankle;
            float body=hips.eulerAngles.y;
            float line=Mathf.Atan2(-across.z,across.x)*Mathf.Rad2Deg;
            float difference=Mathf.DeltaAngle(line,body);
            float support=1-Ease((Mathf.Max(shoes[0].position.y-shoes[0].rise,
                shoes[1].position.y-shoes[1].rise)-.01f)/.13f);
            float goal=body+support*(Mathf.Clamp(difference,-56,56)-difference);
            float trunk=Mathf.LerpAngle(0,chest.eulerAngles.y,Ease(velocity.magnitude/1.85f));
            goal=trunk+Mathf.Clamp(Mathf.DeltaAngle(trunk,goal),-39,39);
            sandYaw=Mathf.MoveTowardsAngle(sandYaw,facing+goal,dt*405);
            hips=Yaw(sandYaw-facing-body)*hips;
        }

        private static Shoe Roll(Vector3 flat, float yaw, float pitch)
        {
            // Sole profile from BuildShoe. The rocker transfers contact
            // from the ball of the foot to the upturned tip without sinking it.
            float s = Mathf.Sin(pitch*Mathf.Deg2Rad), c = Mathf.Cos(pitch*Mathf.Deg2Rad);
            float rise = Mathf.Max(.135f*s, .161f*s-.004f*c);
            rise = Mathf.Max(rise,Mathf.Max(.183f*s-.011f*c,.199f*s-.018f*c));
            return new Shoe {
                position = flat + Yaw(yaw)*new Vector3(0,rise,.181f*(1-c)),
                rise = rise,
                rotation = Quaternion.Euler(pitch,yaw,0)
            };
        }

        // Use the distance marks of ApproachPose. The short adjustment
        // leads into left, long right and closing left. Measure each footprint
        // from the plant line so it stays put through the braking stride.
        internal void AttackSteps(float distance,float weight,int ticks,int duration,float braking)
        {
            const float dt = TrainingTrial.Dt;
            approaching = true;
            float mix = weight*Ease((3.40f-distance)/.31f)*Ease((distance+.25f)/.20f);
            BrakingContact=mix>.9f && lastDistance>RightPlant && distance<=RightPlant;
            if (ticks<=0 || ticks==duration) closingTime = 0;
            if (mix >= .5f)
            {
                bool Crossed(float mark) => lastDistance>mark && distance<=mark;
                landed = Crossed(2.87f) || Crossed(1.95f) || Crossed(RightPlant) ||
                    (closingTime<=0 && Crossed(leftPlant));
            }
            // On a deep run-up, the athlete can enter the approach while
            // already planted on the right shoe. Take that actual footprint
            // into the next stride. Blending towards the nominal starting
            // pose would drag the planted toes forward before lifting.
            if (distance>3.40f || distance<=2.87f)
                entry[0] = entry[1] = default;
            if (distance<=3.40f && distance>3.25f && entry[1].start==0 &&
                feet[0].swinging && !feet[1].swinging && velocity.magnitude>2)
            {
                float speed = Mathf.Max(1,Vector3.Dot(velocity,world*Vector3.forward));
                for (int i=0;i<2;i++)
                {
                    var leg = feet[i];
                    float progress = leg.swinging ? Mathf.InverseLerp(leg.liftAt,2,leg.age) : 0;
                    entry[i] = new EntryStep {
                        start = distance, mark = leg.flat, pitch = leg.roll,
                        tangent = leg.speed*((distance-3.02f)/speed),
                        yaw = Mathf.LerpAngle(leg.yaw,leg.heading,Ease(progress)),
                        lift = Mathf.Max(0,shoes[i].position.y-shoes[i].rise)
                    };
                }
            }
            lastDistance = distance;
            for (int i=0;i<2;i++)
            {
                bool left = i==0;
                float a = left ? (2.87f-distance)/.92f : (3.09f-distance)/.22f;
                float b = left ? (LeftRelease-distance)/(LeftRelease-leftPlant) :
                    (2.22f-distance)/(2.22f-RightPlant);
                float start = left ? 3.132f : 3.048f;
                float firstMark = left ? 1.75f : 2.65f;
                float lastMark = left ? leftPrint : rightPrint;
                if (!left && updateGap>RightPlant)
                {
                    // If the sprint is released mid-approach, change the
                    // swing path without moving the foot already on court.
                    float adjust=Ease((updateGap-distance)/(updateGap-RightPlant));
                    b=Mathf.Lerp((2.22f-distance)/(2.22f-priorPlant),b,adjust);
                    lastMark=Mathf.Lerp(priorRight,lastMark,adjust);
                }
                float glide = b-.008f*(1-Ease(b/.14f));
                float anchor = Mathf.Lerp(Mathf.Lerp(start,firstMark,Ease(a)),lastMark,Ease(glide));
                // An earlier release can shorten the approach substantially.
                // Preserve the closing foot's current velocity, but bring it
                // to a fixed mark just ahead of the expected take-off point.
                if (left && ticks==duration && b>0 && b<1 && mix>.5f)
                {
                    float pace = Mathf.Max(0,Vector3.Dot(velocity,world*Vector3.forward));
                    float travel = (duration-1)*dt*Mathf.Max(0,pace-.5f*braking*duration*dt);
                    closingPhase = b;
                    closingStart = anchor;
                    // Allow the hips to brake behind the lead ankle while
                    // the rear leg is still driving off the court.
                    closingEnd = Mathf.Clamp(distance-travel-.13f,lastMark,anchor);
                    closingSpeed = pace/(LeftRelease-leftPlant);
                    float speed = (firstMark-lastMark)*6*b*(1-b)*closingSpeed;
                    closingTime = Mathf.Clamp(2*(anchor-closingEnd)/Mathf.Max(.1f,speed),4*dt,(duration-2)*dt);
                }
                if (left && closingTime>0)
                {
                    float age = (duration-ticks)*dt;
                    float t = Mathf.Clamp01(age/closingTime);
                    float slope = closingSpeed*closingTime;
                    float travel = (firstMark-lastMark)*6*closingPhase*(1-closingPhase)*slope;
                    float slide = CloseProgress(t,closingTime/dt);
                    anchor = Mathf.Lerp(closingStart,closingEnd,Ease(slide))-
                        Mathf.Min(travel,2.8f*(closingStart-closingEnd))*slide*(1-slide)*(1-slide);
                    b = Mathf.Lerp(closingPhase,1,Ease(t))+Mathf.Min(slope,2.8f*(1-closingPhase))*t*(1-t)*(1-t);
                    if (age>=closingTime && age-dt<closingTime) landed = true;
                }
                float width = Mathf.Lerp(Mathf.Lerp(.192f,.13f,Ease(a)),.172f,Ease(b));
                float lift = (left ? .119f : .052f)*Arc(a) + (left ? .085f : .137f)*Arc(b);
                float anklePhase=b;
                if (left && updateGap>LeftRelease && priorLeftRelease>priorLeftPlant)
                {
                    // A change in approach speed can move the planned
                    // toe-off. Carry the current ankle velocity into the
                    // new timing, without sliding a foot on the court.
                    float old=(priorLeftRelease-distance)/(priorLeftRelease-priorLeftPlant);
                    anklePhase=Mathf.Lerp(old,b,Ease((updateGap-distance)/.241f));
                }
                float roll = (left ? 40 : 45)*Ease((anklePhase+.32f)/.51f)*(1-Ease((anklePhase-.19f)/.71f));
                if (left) roll += 18*Ease((a+.19f)/.41f)*(1-Ease((a-.22f)/.67f));
                else roll += 29*Ease((.35f-distance)/.36f);
                // Save the final plantar flexion for extension. Rolling the
                // heel to its limit during braking makes the knee alone
                // supply the last few centimetres of the push.
                float press = ticks>0 ? Mathf.Clamp01((6-ticks)/5f) : 0;
                roll += 12*press*press*Ease((b-.48f)/.4f);
                if (ticks>0)
                    roll+=(left ? 22 : 14)*HeelReserve*Ease((duration-ticks)/(float)(duration-1))*Ease((b-.42f)/.55f);
                // A diagonal approach can keep drifting sideways even as
                // the player looks at the set. The distance marks govern
                // the timing, but each supporting sole stays on the court.
                int side = i*2-1;
                var basePoint = new Vector3(side*width,lift,distance-anchor);
                float toe = side*8-16*Ease(b);
                ref var initial = ref firstSupport[i];
                ref var middle = ref middleSupport[i];
                if (mix<=0 || a>=1) initial = default;
                if (mix<=0 || a<.8f || b>=1) middle = default;
                if (mix>0 && a<=.03f && !feet[i].swinging && !initial.set && entry[i].start==0)
                    initial = new Footprint { mark=feet[i].flat,yaw=feet[i].yaw,set=true };
                if (initial.set)
                {
                    var nominal = new Vector3(side*.192f,0,distance-start);
                    basePoint += (inverse*(initial.mark-origin)-nominal)*(1-Ease(a));
                    toe += Mathf.DeltaAngle(facing+side*8,initial.yaw)*(1-Ease(a));
                }
                // When the player is still crossing into the approach,
                // aim the first right step under the moving hip. Otherwise
                // the body drifts out of reach of the stationary foot.
                float lateral = left || entry[1].start>0 ? 0 :
                    Mathf.Clamp((inverse*velocity).x*.095f,-.102f,.102f)*Ease(weight)*Ease(a);
                if (a>=.94f && b<=0 && mix>.99f && !middle.set)
                    middle = new Footprint { mark=origin+world*new Vector3(side*.13f+lateral,0,distance-firstMark),
                        yaw=facing,set=true };
                if (middle.set)
                {
                    var nominal = new Vector3(side*.13f,0,distance-firstMark);
                    basePoint += (inverse*(middle.mark-origin)-nominal)*(1-Ease(b));
                    toe += Mathf.DeltaAngle(facing,middle.yaw)*(1-Ease(b));
                }
                else basePoint.x += lateral*(1-Ease(b));
                var target = Roll(basePoint,toe,roll);
                float blend = mix;
                ref var step = ref entry[i];
                if (step.start>0)
                {
                    step.blend = Mathf.Max(step.blend,weight);
                    blend = weight/step.blend;
                    float t = Mathf.InverseLerp(step.start,left ? 3.02f : 2.87f,distance);
                    float u = Ease(t);
                    var at = inverse*(step.mark-origin);
                    var to = new Vector3(left ? -.192f : .13f,0,distance-(left ? start : firstMark));
                    var flat = Vector3.Lerp(at,to,u);
                    if (left)
                    {
                        flat += Vector3.ClampMagnitude(inverse*step.tangent,(to-at).magnitude*2.5f)*(t*(1-t)*(1-t));
                        flat.y = step.lift*(1-u);
                        roll = Mathf.Lerp(step.pitch,roll,t*(1.5f-.5f*t));
                    }
                    else
                    {
                        flat.y = .126f*Arc(t);
                        roll = Mathf.Lerp(step.pitch,46,Ease(t/.25f))*(1-Ease((t-.25f)/.69f));
                    }
                    target = Roll(flat,Mathf.LerpAngle(step.yaw-facing,(i*2-1)*8,u),roll);
                }
                shoes[i].position = Vector3.Lerp(shoes[i].position,target.position,blend);
                shoes[i].rise = Mathf.Lerp(shoes[i].rise,target.rise,blend);
                shoes[i].rotation = Quaternion.Slerp(shoes[i].rotation,target.rotation,blend);
            }
        }

        private static float Arc(float t)
        {
            float s = Mathf.Max(0,Mathf.Sin(Mathf.PI*Mathf.Clamp01(t)));
            return s*Mathf.Sqrt(s);
        }

        private void SeparateShoes()
        {
            // A reversal can bring the returning foot across the instep of
            // the loaded one. Redirect only the free foot, in the hip plane.
            if (!moving && !landed) return;
            var frame = Yaw(bearing);
            var lateral = frame*Vector3.right;
            var delta = shoes[1].Ankle-shoes[0].Ankle;
            float depth = Mathf.Abs(Vector3.Dot(delta,frame*Vector3.forward));
            float stagger = Mathf.Max(feet[0].stagger,feet[1].stagger);
            float near = 1-Ease((depth-.22f)/Mathf.Lerp(.46f,.205f,stagger));
            if (near<=0) return;

            // A raised ankle can still cross the supporting shin on a turn.
            // Give it a continuous outside arc even at full heel lift. Close
            // to the floor, allow for the inside toe and heel of both shoes.
            float clearance=sand ? .182f : .170f;
            if (sand)
            {
                // Reserve braking room before an inward swing reaches the
                // loaded shin. A closing foot cannot turn on the spot.
                float closing=Mathf.Max(0,Vector3.Dot(inverse*(feet[0].speed-feet[1].speed),lateral));
                clearance+=Mathf.Min(.095f,closing*closing/300)*Ease((.55f-depth)/.29f);
            }
            float ankleGap = Margin(clearance-Vector3.Dot(delta,lateral),.078f);
            float Inside(int i)
            {
                float toe = (1-i*2)*Vector3.Dot(shoes[i].rotation*Vector3.forward,lateral);
                return Mathf.Max(.136f*toe,-.044f*toe);
            }
            var heels = shoes[1].position-shoes[0].position;
            float shoeGap = Margin(.152f+Inside(0)+Inside(1)-Vector3.Dot(heels,lateral),.085f);
            shoeGap *= 1-Ease((Mathf.Abs(heels.y)-.09f)/.15f);
            // Smooth maximum so the foot keeps its momentum as it passes
            // from evading the shoe edge to clearing the supporting calf.
            float gap = Mathf.Pow(Mathf.Pow(ankleGap,4)+Mathf.Pow(shoeGap,4),.25f);
            if (gap<=0) return;
            float Mobility(Foot f,Foot other)
            {
                if (sand) return f.swinging ?
                    Ease((f.age-f.liftAt)/.34f)*Ease((f.TouchAge-f.age)/.32f) : 0;
                // Transfer clearance to the rising leg continuously as
                // the other heel approaches its new support mark.
                float passing=0;
                if (other.swinging)
                {
                    float rise=other.age-other.liftAt;
                    passing=freeRun && !load ? Ease((rise-.045f)/.307f) : rise>.25f ? 1 : 0;
                }
                if (f.touched) return 1-passing;
                if (!f.swinging) return 0;
                float unload = other.swerved ? .012f : .009f*stagger;
                float up = Ease((f.age-f.liftAt-unload)/.50f);
                float release=Ease((f.TouchAge-f.age)/.22f);
                return up*(passing>=1 ? release : Mathf.Lerp(1,release,passing));
            }
            float left = Mobility(feet[0],feet[1]), right = Mobility(feet[1],feet[0]);
            float total = Mathf.Max(1,left+right);
            for (int i=0;i<2;i++)
            {
                var shift = lateral*(gap*near*(i==0 ? -left : right)/total);
                if (sand)
                {
                    // Keep the detour in the trajectory when the support
                    // changes. Remove only incoming velocity so that the
                    // clearance cannot propel a free foot away from its hip.
                    shift=Vector3.ClampMagnitude(shift,.024f);
                    shoes[i].position+=shift;
                    var course=world*shift;
                    feet[i].flat+=course;
                    var normal=course.normalized;
                    float approach=-Vector3.Dot(feet[i].speed,normal);
                    float brake=Mathf.Min(1.52f,course.magnitude/TrainingTrial.Dt);
                    if (approach>0) feet[i].speed+=normal*Mathf.Min(approach,brake);
                    continue;
                }
                shoes[i].position += shift;
                if (shuffle>.8f && feet[i].swinging && feet[i].age>1.5f &&
                    shift.sqrMagnitude>.015f*.015f)
                    feet[i].swerved = true;
                if (feet[i].touched) feet[i].anchor += world*shift;
                // When a correction to one sole becomes its permanent
                // footprint, keep the other ankle's share of the separation.
                // Fade it as the free leg completes its swing.
                if (feet[i].swinging && feet[1-i].touched &&
                    ((i==0 ? right : left)>0 || feet[1-i].committed))
                {
                    feet[i].avoidance = world*shift;
                    // Near a stop the free ankle is still moving outwards.
                    // Carry part of that motion into the next swing sample
                    // as the other sole settles. Taper out at running speed.
                    if (freeRun && !load && feet[1-i].committed &&
                        Vector3.Dot(feet[i].speed,feet[i].avoidance)>0)
                    {
                        float brake=-Vector3.Dot(velocity.normalized,acceleration);
                        float stopping=Ease(.20f*brake-velocity.magnitude);
                        // Only the part lost as the support settles needs
                        // replacing. The next clearance pass will still
                        // supply the rest where the ankles cross in depth.
                        var away=feet[i].avoidance.normalized;
                        float drift=Vector3.Dot(feet[1-i].flat-feet[1-i].crossingMark,away);
                        float carry=Mathf.Max(0,drift)*(.5f+.5f*near)/Mathf.Max(.05f,1-near);
                        float advance=TrainingTrial.Dt*Vector3.Dot(feet[i].speed,away);
                        var arc=Vector3.ClampMagnitude(feet[i].avoidance,carry) +
                            away*Mathf.Min(.5f*advance,.018f);
                        feet[i].avoidance=Vector3.Lerp(feet[i].avoidance,arc,stopping);
                    }
                    feet[i].avoidAt = feet[i].age;
                }
            }
        }

        // The shins keep separating while a crossed step is coming down.
        // Finish the lateral movement before the sole takes weight, not
        // on the first frame of the next step. Keep the toe roll free.
        private void SettleCrossing()
        {
            for (int i=0;i<2;i++)
            {
                ref var foot = ref feet[i];
                if (!foot.swinging && !foot.touched) continue;
                var shoe = shoes[i];
                float height = shoe.position.y-shoe.rise;
                if (!foot.committed)
                {
                    var before = foot.crossingMark;
                    foot.crossingMark = origin+world*shoe.position;
                    var drive = Vector3.ProjectOnPlane(foot.crossingMark-before,Vector3.up);
                    if (height>.018f || foot.age<1.65f) continue;
                    if (!foot.swerved && foot.stagger<=.2f)
                    {
                        // A late braking or restart command can still move
                        // the target. Let the toes complete the current step
                        // and put the new command on the following foot.
                        if (!freeRun || foot.pivot || load || square || drive.sqrMagnitude<.004f*.004f) continue;
                        foot.softPlant = true;
                    }
                    foot.committed = true;
                    // Keep some incoming speed as the knee takes the load.
                    if (freeRun && drive.sqrMagnitude>.018f*.018f)
                    {
                        // Brake the returning ankle from its own velocity.
                        // Merely interpolating to a mark can reverse a fast
                        // foot during the last centimetre of the descent.
                        foot.pinAt = foot.age;
                        foot.pinSpan = Mathf.Max(.001f,2-foot.age-1.2f*rate*TrainingTrial.Dt);
                        foot.drift = Vector3.ClampMagnitude(drive*(.5f*foot.pinSpan/(rate*TrainingTrial.Dt)),.081f);
                        foot.crossingMark += foot.drift;
                    }
                    else foot.crossingMark += Vector3.ClampMagnitude(1.5f*drive,.036f);
                }
                var shift = inverse*(foot.crossingMark-origin)-shoe.position;
                if (foot.pinSpan>0)
                {
                    float left = foot.touched ? 0 : 1-Mathf.Clamp01((foot.age-foot.pinAt)/foot.pinSpan);
                    shift -= inverse*foot.drift*(left*left);
                }
                else shift *= Ease((.018f-height)/.014f)*(foot.swerved || foot.softPlant ? 1 :
                    Mathf.Max(cut,Ease((foot.stagger-.2f)/.6f)));
                shift.y = 0;
                shoes[i].position += shift;
                if (foot.touched) foot.anchor += world*shift;
            }
        }

        private void LimitReach()
        {
            // After a long braking step the supporting hip can be several
            // centimetres below its ordinary height. Continue unloading over
            // the first part of swing instead of popping up at toe-off.
            float freeHeight = pelvis.y;
            for (int i=0;i<2;i++)
            {
                ref var leg = ref feet[i];
                if (!leg.swinging) leg.unload = .2f;
                // A fast bound is already balanced by the free-flight
                // solver. Only a low-speed change of support needs this.
                if (!freeRun || load || leg.age!=leg.liftAt || !leg.swinging || velocity.sqrMagnitude>5.29f) continue;
                var joint = pelvis+hips*(Vector3.right*((i*2-1)*.094f));
                float stretch = Vector3.Distance(shoes[i].Ankle,joint);
                leg.unload = Mathf.Lerp(.2f,Mathf.Clamp(.134f*rate,.2f,.68f),Ease((stretch-.85f)/.048f));
                if (leg.unload>.24f && hipDrop>.015f) releasing = true;
            }
            // A late change of direction can carry the hips past the reach
            // of a previously planned step. Yield through the support knee,
            // then draw the recovering ankle in on a shorter arc.
            for (int pass=0;pass<2;pass++)
            for (int i=0;i<2;i++)
            {
                if (feet[i].swinging != (pass==1)) continue;
                Vector3 hip = pelvis+hips*(Vector3.right*((i*2-1)*.094f));
                Vector3 axis = shoes[i].Ankle-hip;
                float length = axis.magnitude;
                // A fast lateral stride straightens the trailing knee
                // rapidly at toe-off. Reserve some flexion sooner while
                // leaving the footprint and the push-off clock intact.
                float reserve=0;
                if (!sand && freeRun && !load && !square)
                    reserve=.045f*(Ease((Mathf.Abs((inverse*velocity).x)-2.3f)/1.5f)*
                        Ease((Mathf.Abs(axis.x)-.23f)/.18f));
                float band=.029f+reserve;
                float start=.817f-reserve;
                if (length <= start) continue;
                float limit = start+band*(1-Mathf.Exp((start-length)/band));
                // Transfer reach continuously from the loaded hip to the
                // swinging ankle through toe-off, and back before landing.
                var foot = feet[i];
                // The square shuffle has a much shorter step clock. Let the
                // hip keep taking the load as the trailing heel first rises.
                float unload = square ? .39f : Mathf.Max(.2f,foot.unload);
                float free = foot.swinging ? Ease((foot.age-foot.liftAt)/unload)*Ease((foot.TouchAge-foot.age)/.20f) : 0;
                shoes[i].position += axis*(free*(limit-length)/length);
                pelvis.y += (1-free)*(limit-length)*length/Mathf.Max(.5f,-axis.y);
            }
            // The stance knee is free to bend more, while the hip needs a
            // finite push to recover the height lost in a stretched plant.
            // Leave enough travel to decelerate before standing up again.
            float drop = freeHeight-pelvis.y;
            if (releasing && !load && hipDrop>drop)
            {
                float speed = Mathf.Sqrt(13*(hipDrop-drop));
                bool supported = !feet[0].swinging || !feet[1].swinging;
                regain = Mathf.Min(speed,regain+(supported ? 14 : 0)*TrainingTrial.Dt);
                drop = Mathf.MoveTowards(hipDrop,drop,regain*TrainingTrial.Dt);
                pelvis.y = freeHeight-drop;
            }
            else regain = 0;
            hipDrop = drop;
            if (drop<=0 || load) releasing = false;
        }

        private void Balance(float crouch)
        {
            float phase = feet[1].age;
            // A last-minute request to jump can cut a step almost in half.
            // Keep the original shoulder and trunk rhythm through the load.
            // Fast-forwarding them with the ankle reverses the forearm as
            // the hands start drawing back for the jump.
            if (JumpFoot==1) phase = runningPhase;
            else if (closingFoot==1) phase = Mathf.Lerp(phase,2,Ease((float)closeTick/closeTicks));
            float roll = effort*Mathf.Cos(Mathf.PI*(phase-.27f));
            // The opposite arm drives with the rising knee, ahead of foot
            // extension. A backward recovery keeps the shorter arm rhythm.
            float drivePhase = phase+(.135f+.06f*dash)*effort*(1-retreat)*(1-shuffle);
            float twist = effort*Mathf.Cos(Mathf.PI*(drivePhase+.19f))*(1-2*retreat)*(1-.66f*shuffle);
            pump = effort*Mathf.Cos(Mathf.PI*(drivePhase+.12f))*(1-1.64f*retreat)*(1-.66f*shuffle);
            float compression = .5f+.5f*Mathf.Cos(2*Mathf.PI*(phase-.295f));
            float rest = 1-effort;
            float rock = rest*Mathf.Sin(time*Mathf.PI*.5f);
            breathe = rest*Mathf.Sin(time*Mathf.PI*2/3);
            // Passing through zero acceleration should not jolt the hips.
            // Round off the cusp but preserve full-load compression.
            float force = drive.magnitude;
            float pressure = Mathf.Lerp(force,force*force*(2-force),softLoad);
            float depth = .047f*effort*compression + .034f*settle + .022f*pressure
                + effort*(.075f*shuffle + .026f*retreat) + .32f*crouch + turnBend;
            var transfer = inverse*weightShift;
            pelvis = Yaw(turnLag)*new Vector3(.014f*roll+.014f*rock+.027f*drive.x,
                .893f+.012f*effort-depth+.004f*breathe+.024f*relaxed*rest,-.039f-.166f*crouch+.028f*drive.z)+transfer;
            hips = Quaternion.Euler(4*effort,bearing-9*twist+turnLag,2.6f*roll+rock+15*transfer.x);
            float lean = 11+5*effort+5.3f*dash+11*drive.z+17*crouch+.8f*breathe-relaxed*(8-6*dash);
            float pivot = .56f*bearing+9*twist+turnLag;
            chest = Quaternion.Euler(lean,pivot,-1.8f*roll-10*drive.x-.8f*rock-24*transfer.x);
            armFrame = Yaw(.74f*bearing+5*twist+turnLag);
        }
    }
}
