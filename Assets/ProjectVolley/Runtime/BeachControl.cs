using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        // The player's mouse heading, the camera and the torso are distinct.
        // The setter can square up to the partner without rotating a held W.
        internal float ViewYaw, LookAssist, MoveYaw;
        internal float ViewPitch => gazePitch-overheadLift;
        private float gazePitch,overheadLift,liftRate,lookDownUntil;
        internal Vector3 AssistedMove, Intent;
        internal int CameraMode;
        internal Vector3 SideCamera => new Vector3(13,7.65f,-3.1f*Forward(0));
        internal Vector3 SideRight => Vector3.Cross(SideCamera,Vector3.up).normalized;
        internal bool ManualView {get; private set;}

        internal void SetManualView(bool manual)
        {
            if(ManualView==manual)return;
            ManualView=manual;
            if(!manual)return;
            // T means "let me look from here". Hand the current bearing
            // to the player, even midway through an assisted overhead turn.
            turnEnd=carryPanUntil=-1;
            Players[0].controlYaw=yawTarget=ViewYaw;
            Pitch=pitchTarget=gazePitch=ViewPitch;
            overheadLift=liftRate=0;
            yawRate=pitchRate=eyeTurn=eyeLift=LookAssist=lowLook=0;
            lastLook=-10;
        }
        private float yawTarget,pitchTarget,yawRate,pitchRate,eyeTurn,eyeLift;
        private float suppressLook,lastLook,releaseYaw,releasePitch;
        private float releaseLow,lowLook,manualPitch;
        private bool walking,keepBearing;
        private int lastLookHits;
        internal bool Steer {get;private set;}

        private void ResetControl()
        {
            ViewYaw=MoveYaw=yawTarget=Players[0].controlYaw;
            pitchTarget=Pitch=gazePitch=yawRate=pitchRate=eyeTurn=eyeLift=LookAssist=0;
            overheadLift=liftRate=0;
            lookDownUntil=-10;
            walking=keepBearing=Steer=false; lastLook=suppressLook=manualPitch=-10;
            releaseLow=lowLook=0;
            lastLookHits=-1;
            earlySetHit=overpassHit=-1;
            platformRead=-1;
            recoveryHit=-1;turnEnd=carryPanUntil=-1;recoveryMouse=Vector2.zero;
            AssistedMove=Intent=Vector3.zero;
        }
        // Anticipate a player moving through a teammate's passing lane.
        // This only changes the prompt. It never claims the ball, changes
        // the view or adds a step on behalf of the player.
        internal bool CuttingIn
        {
            get
            {
                if(!Rules.Live || GoalTeam!=0 || Receiver!=1 || Rules.LastTeam==0 ||
                    Blocker==0 || Until>.47f || Until<-.08f)return false;
                var p=Players[0];
                var path=Flat(Ball.Velocity-p.velocity);
                var delta=Flat(Ball.Position-p.feet);
                float t=Mathf.Clamp(-Vector3.Dot(delta,path)/Mathf.Max(.01f,path.sqrMagnitude),0,.32f);
                var future=Ball.Position+VolleyBall.FeedTravel(Ball.Velocity,t,true);
                return future.y<2.1f && future.y>0 &&
                    Flat(future-p.feet-p.velocity*t).sqrMagnitude<.63f*.63f;
            }
        }
        internal bool HomeRescue => Rules.Live && GoalTeam==0 && Receiver==0 && Until<-.065f &&
            Rules.LastTeam==0 && Rules.Touches<3 && Rules.LastPlayer!=0 &&
            Ball.Position.z*Forward(0)<0 && Ball.Velocity.y<0;

        private bool LocalPlay(Runner p)
        {
            if(!Rules.Live || Receiver!=0 || GoalTeam!=0 || Until<-.055f)return false;
            float reach=.62f+Mathf.Max(0,Until)*(p.Air ? Flat(p.velocity).magnitude : 4.45f);
            return Flat(Spot-p.feet).sqrMagnitude<reach*reach;
        }

        internal bool VisualReady(Runner p)
        {
            if(p.id!=0 || Auto || !LocalPlay(p) || p.turn==Hits || Until<0 ||
                p.action!=BeachAction.Ready || p.recover>Clock)return false;
            return Need==BeachAction.Set ? Until<=.265f : Need==BeachAction.Pass ? Until<=(HandsHigh ? .29f : frontRead==Hits ? .245f : .19f) :
                Need==BeachAction.Spike && p.Air && Until<=.31f;
        }

        // An assigned player's last step is still accelerated and braked
        // by Drive. Visual guidance and movement use the same limits.
        private float StepRange => Easy ? (High(Need) ? Mathf.Lerp(.92f,1.07f,Mathf.InverseLerp(.59f,.79f,Until)) : Need==BeachAction.Set ? .86f : .87f) :
            (Need==BeachAction.Set ? .52f : .63f);
        private float StepSpeed => Easy ? 3.05f : 2.46f;
        private float StepTime => Easy ? .48f : .37f;
        private float PlayLead(BeachAction act) => High(act) ? (Easy ? .58f : .46f) :
            act==BeachAction.Dive ? (Easy ? .57f : .415f) : (Easy ? .64f : .50f);

        private int earlySetHit=-1;
        private float earlySetUntil;
        internal string SetPressHint => earlySetHit==Hits && Clock<earlySetUntil && IsSecondBall &&
            Need==BeachAction.Set && Players[0].turn!=Hits ?
            (Until>PlayLead(Need) ? "按早了，松开后等球落近再点" : "现在松开再点，左键高球 / 右键快球") : null;

        // The player still chooses when to jump and swing. A tap within
        // reach can be buffered while the last step finishes.
        private bool OurSet => !Auto && Easy && Rules.Live && Receiver==0 && GoalTeam==0 &&
            High(Need) && OutsideLane==0 && Rules.LastTeam==0 && Rules.Touches==2;
        private int jumpClaim=-1,queuedStroke,loadTicks;
        internal bool Gathering => jumpClaim==Hits && charging && OurSet;
        private bool AtLaunchMark
        {
            get
            {
                var p=Players[0];
                if(!OurSet || Until<.37f || p.recover>Clock || p.landAt>Clock-.13f ||
                   p.turn==Hits || Goal.y<2.53f)return false;
                return CanPlant(p);
            }
        }
        internal bool PressForAttack => !charging && AtLaunchMark && Until<=1.065f;
        private int overpassHit=-1;
        internal bool AttackingOverpass => overpassHit==Hits && Rules.Live && High(Need) &&
            GoalTeam==0 && Receiver==0 && Rules.LastTeam==1 && !Rules.LastServe && Crossed;

        // The receiver can choose to attack a high overpass. Only claim
        // it after it has cleared the net, on an intentional jump or swing.
        // An existing block, serve or fast driven approach stays defensive.
        private void ReadOverpass(Runner p,MotionInput input)
        {
            if(AttackingOverpass || !Rules.Live || !Crossed || !fullyAcross || Rules.LastServe ||
                Rules.LastBlock || Rules.LastTeam!=1 || GoalTeam!=0 || OutsideLane!=0 ||
                p.action==BeachAction.Block || p.turn==Hits || p.recover>Clock ||
                !(input.JumpDown || (charging || p.landAt>Clock) && (input.Pass || input.RightClick)) ||
                Ball.Position.y<2.54f || Mathf.Abs(p.feet.z)>2.25f ||
                Flat(Ball.Velocity).sqrMagnitude>6.2f*6.2f)return;
            bool outside=outsideForecast;
            var mark=Forecast(2.79f,out float t);
            outsideForecast=outside;
            if(t<.025f || t>.87f || mark.y<2.54f || mark.z*Forward(0)>-VolleyBall.Radius ||
                Mathf.Abs(mark.z)>2.08f || Mathf.Abs(mark.x)>4 ||
                Flat(mark-p.feet).magnitude>1.0f+Mathf.Min(.52f,Flat(p.velocity).magnitude*t))return;
            Receiver=0;
            Blocker=-1;
            overpassHit=Hits;
            Need=BeachAction.Spike;
            Goal=mark;
            Spot=Stance(Goal,Need,0);
            arrival=Clock+t;
            queuedStroke=0;
            queuedSave=frontRead=-1;
        }

        private void ReadJump(Runner p,ref MotionInput input)
        {
            if(jumpClaim!=-1 && !Gathering)
            {
                jumpClaim=-1;
                queuedStroke=0;
                charging=false;
            }
            if(input.JumpDown && !charging && p.recover<Clock && !p.Air && p.landAt<Clock-.09f)
            {
                if(PressForAttack)jumpClaim=Hits;
                // The press commits one jump. Prepare a fixed countermovement
                // for the play, independent of when the key comes back up.
                bool attack=GoalTeam==0 && Receiver==0 && High(Need);
                bool blockingNow=Rules.LastTeam==1 && !Rules.LastServe && Mathf.Abs(p.feet.z)<1.18f;
                loadTicks=attack && Until>.54f ? 17 : blockingNow ? 5 : 3;
                holdStart=Clock;
                charging=true;
            }
            if(!charging)return;
            float h=Mathf.Clamp01((Clock-holdStart)/.24f);
            if(AttackingOverpass)
            {
                // A quick tap can fall between the plant and toe-off.
                // Buffer one edge without turning a held block into a swing.
                if(queuedStroke==0 && (input.Pass || input.RightClick))
                    queuedStroke=input.RightClick ? 2 : 1;
                input.Pass=input.RightClick=false;
                p.squat=.32f+.62f*Mathf.Clamp01((Clock-holdStart)/.085f);
                if(Clock-holdStart<.024f || Easy && Until>.51f)return;
                Jump(p,Clock+Mathf.Clamp(Until-.35f,.070f,.15f),.706f);
                charging=false;
                input.Pass=queuedStroke==1;
                input.RightClick=queuedStroke==2;
                queuedStroke=0;
                return;
            }
            if(Gathering)
            {
                if(queuedStroke==0 && (input.Pass || input.RightClick))
                    queuedStroke=input.RightClick ? 2 : 1;
                input.Pass=input.RightClick=false;
                float load=Mathf.Max(h,Mathf.InverseLerp(.72f,.51f,Until));
                p.squat=.33f+.67f*load;
                if(Until>.51f)return;
                Jump(p,Clock+Mathf.Max(.10f,Until-.39f),.71f);
                charging=false;
                jumpClaim=-1;
                input.Pass=queuedStroke==1;
                input.RightClick=queuedStroke==2;
                queuedStroke=0;
                return;
            }
            p.squat=.33f+.67f*h;
            if(Clock-holdStart<(loadTicks-.5f)*Dt)return;
            bool block=Rules.Live && Rules.LastTeam==1 && !Rules.LastServe &&
                Mathf.Abs(p.feet.z)<1.18f && (Blocker==0 || !Crossed);
            bool spike=Receiver==0 && GoalTeam==0 && High(Need);
            float rise=block ? .676f : spike ? Mathf.Lerp(.38f,.75f,Mathf.Max(h,.59f)) :
                Receiver==0 && Need==BeachAction.Set ? .29f : .43f;
            float delay=block ? .102f : spike ? Mathf.Lerp(.089f,.154f,Mathf.Max(h,.59f)) : .10f;
            if(Receiver==0 && High(Need) && Until<.69f && Until>.35f)
                delay=Mathf.Clamp(Until-Mathf.Sqrt(2*rise/9.81f),delay,Easy ? .23f : .19f);
            Jump(p,Clock+delay,rise);
            charging=false;
        }

        // Keep the visible cue spatial. Releasing a movement key permits a
        // short plant, not a full run to the ball. The step budget is also
        // used by Movement; the extra few centimetres are shoulder reach.
        private bool CanPlant(Runner p)
        {
            var gap=HittingBase(p)-Flat(p.feet);
            var v=Flat(p.velocity);
            var braking=v*Mathf.Min(.5f*v.magnitude/14.8f,Mathf.Max(0,Until-.36f));
            float reach=Mathf.Lerp(.37f,StepRange,Mathf.InverseLerp(.365f,.69f,Until));
            return gap.sqrMagnitude<=StepRange*StepRange && (gap-braking).sqrMagnitude<=reach*reach;
        }

        private bool InStep(Runner p)
        {
            var desired=Flat(Spot-p.feet);
            var v=Flat(p.velocity);
            float span=Mathf.Clamp(Until,0,StepTime);
            var residual=desired-v*Mathf.Min(span,.5f*v.magnitude/14.8f);
            bool set=Need==BeachAction.Set;
            // A short set can finish during the last supported step. With
            // little time left the hands alone cover a smaller distance.
            float extend=set ? Mathf.Lerp(.29f,.45f,Mathf.InverseLerp(.12f,.34f,span)) : .45f;
            if(set && IsCrownSet(p))extend=Mathf.Max(extend,.61f);
            float range=extend+RangeToStop(span,0,StepSpeed);
            if(set)
            {
                float turn=Mathf.Abs(Mathf.DeltaAngle(p.yaw,p.setYaw));
                if(turn>64+span*330)range*=.72f;
            }
            return desired.sqrMagnitude<=StepRange*StepRange && residual.sqrMagnitude<=range*range;
        }

        internal bool StandardPosition
        {
            get
            {
                if(PlayableNow)return true;
                var p=Players[0];
                return Easy && !Auto && Rules.Live && OutsideLane==0 && Rules.LastTeam==1 &&
                    p.landAt<=Clock && p.recover<=Clock && Ball.Position.y<=4.5f &&
                    (p.turn!=Hits || p.action==BeachAction.Pass || p.action==BeachAction.HighPass) &&
                    ReadReachPoint(p,out _,out _);
            }
        }

        internal bool PlayableNow
        {
            get
            {
                var p=Players[0];
                bool block=Blocker==0 && Rules.LastTeam==1 && !Rules.LastServe;
                if(Auto || !Rules.Live || OutsideLane!=0 ||
                    !block && (GoalTeam!=0 || Receiver!=0 || Rules.LastPlayer==0 && !Rules.LastBlock ||
                    Rules.LastTeam==0 && Rules.Touches>=3))return false;
                float t=block ? blockAt-Clock : Until;
                bool committed=p.turn==Hits;
                if(t<0 || !committed && p.recover>Clock)return false;
                if(!block && OurSet && p.landAt<=Clock)return CanPlant(p);
                if(block || High(Need))
                {
                    if(!block && committed && !High(p.action))return false;
                    if(p.landAt<=Clock)
                    {
                        // Still in position to jump. Space and the stroke
                        // remain the player's choice even with a green line.
                        if(t<(block ? .235f : .295f) || p.landAt>Clock-.09f)return false;
                    }
                    else
                    {
                        float air=Clock+t-p.jumpAt;
                        float rise=air*(Mathf.Sqrt(19.62f*p.jumpHeight)-4.905f*air);
                        if(air<=0 || rise<(block ? .24f : Goal.y-Offset(Need).y-.19f))return false;
                    }
                    if(block)
                    {
                        var d=Flat(blockPoint-p.feet)-Flat(p.velocity)*(p.Air ? t : Mathf.Min(.10f,t));
                        return Mathf.Abs(d.x)<.50f && Mathf.Abs(p.feet.z)<1.18f &&
                            Mathf.Abs(d.z-Forward(0)*Offset(BeachAction.Block).z)<.37f;
                    }
                    float margin=Easy ? (p.Air ? .46f : StepRange) : p.Air ? .32f : walking ? .37f : StepRange;
                    return GuidanceGap.sqrMagnitude<margin*margin;
                }
                if(p.landAt>Clock || Need==BeachAction.Hold)return false;
                if(Easy && (Need==BeachAction.Pass || Need==BeachAction.Set) && InStep(p))return true;
                if(Need==BeachAction.Dive)
                    return !DiveBehind && !DiveTight && !DiveAir && (committed || t>.22f) &&
                        DiveGap(Goal-p.feet,p.velocity,t)<1.42f && DiveLaneOpen(p,Mathf.Max(t,Dt));
                var v=Flat(p.velocity);
                var delta=Flat(Spot-p.feet);
                float span=Mathf.Min(t,StepTime);
                // Estimate momentum through a supported stop. A player
                // still sprinting past the ball may have to turn back.
                var residual=delta-v*Mathf.Min(span,.5f*v.magnitude/14.8f);
                // A lateral platform can turn to either side. The same
                // extra distance directly behind the chest is not playable.
                float lateral=Mathf.Abs(Vector3.Dot(Right(p.yaw),residual.normalized));
                float reach=Need==BeachAction.Set ? .39f : .40f+.14f*lateral*lateral;
                if(!walking && delta.magnitude<=StepRange)
                    reach=Mathf.Min(StepRange,reach+RangeToStop(span,0,StepSpeed));
                if(Need==BeachAction.Pass && Vector3.Dot(Face(p.yaw),Flat(Goal-p.feet))<.05f)return false;
                return residual.sqrMagnitude<reach*reach;
            }
        }

        // A diagonal attack can pass the wrists well before descending to
        // the nominal .91 m platform. Read it once, before the arms join.
        // The replacement is another point on the identical incoming arc.
        private int platformRead;
        private void ReadPlatform(Runner p)
        {
            if(!Rules.Live || Receiver!=0 || GoalTeam!=0 || Need!=BeachAction.Pass ||
                OutsideLane!=0 || p.turn==Hits || platformRead==Hits || Until>.24f || Until<.118f)return;
            platformRead=Hits;
            var basePoint=p.feet+Flat(p.velocity)*.085f+Face(p.controlYaw)*Offset(Need).z;
            var error=Flat(Goal-basePoint);
            if(error.sqrMagnitude<.40f*.40f || error.sqrMagnitude>1.16f*1.16f)return;
            var velocity=Flat(Ball.Velocity);
            if(velocity.sqrMagnitude<16)return;
            float lead=Mathf.Clamp(Vector3.Dot(error,velocity)/velocity.sqrMagnitude,0,.069f);
            if(lead<.012f)return;
            float height=Mathf.Min(1.24f,Goal.y+lead*Mathf.Max(0,9.81f*Until-Ball.Velocity.y));
            var point=Forecast(height,out float dt);
            if(dt<.07f || dt>=Until || point.z*Forward(0)>0 ||
                Flat(point-basePoint).magnitude+.14f>=error.magnitude)return;
            Goal=point;
            Spot=Stance(Goal,Need,0);
            arrival=Clock+dt;
        }

        private void ReadLook(Runner p,MotionInput input)
        {
            // Observe the press edge only. The actual stroke still needs
            // a fresh click inside Human's normal play window.
            if(!Easy && (input.Pass || input.RightClick) && IsSecondBall && Need==BeachAction.Set &&
                p.turn!=Hits && p.recover<=Clock && Until>PlayLead(Need))
            {
                earlySetHit=Hits;
                earlySetUntil=Clock+.58f;
            }
            bool move=input.Move.sqrMagnitude>.01f;
            bool serve=Serving && Rules.Server==0 && Tossed;
            bool block=Rules.Live && p.Air && Mathf.Abs(p.feet.z)<1.18f && Rules.LastTeam==1 && input.Held;
            bool taking=LocalPlay(p);
            // Pro consumes the shot trim only after an intentional wind-up.
            Steer=!Easy && (serve && (input.Pass || serveClick) && UntilServe<.39f ||
                taking && Until<.36f && (input.Pass || input.RightClick || p.turn==Hits) || block);
            if(!Steer)BlockLookInput(p,ref input);
            bool manual=!Steer && input.Mouse.sqrMagnitude>.001f;
            if(manual || move && !walking)
            {
                // Hand off at the visible bearing. Never unwind the camera
                // back through an earlier yaw once the player takes over.
                // A vertical look adjusts pitch without dragging the hips
                // sideways into the camera's previous assisted bearing.
                keepBearing=manual && !move && Mathf.Abs(input.Mouse.x)<.001f;
                if(!keepBearing && Mathf.Abs(Mathf.DeltaAngle(ViewYaw,p.controlYaw))>.01f)
                {
                    yawTarget=p.controlYaw=ViewYaw;
                    yawRate=eyeTurn=0;
                }
                if(manual)
                {
                    // Turning horizontally to meet a low ball should
                    // not cancel the independent downward head motion.
                    bool vertical=Mathf.Abs(input.Mouse.y)>Mathf.Abs(input.Mouse.x)*.23f;
                    if(vertical)manualPitch=Clock+(input.Mouse.y<0 ? .022f : .115f);
                    if(input.Mouse.y<0)lookDownUntil=Clock+.115f;
                    if((vertical || lowLook==0) && Mathf.Abs(gazePitch-Pitch)>.01f)
                    {
                        Pitch=pitchTarget=gazePitch;
                        pitchRate=eyeLift=0;
                    }
                    suppressLook=Clock+.115f;
                }
            }
            walking=move;
            if(Steer)
            {
                // During a manual serve X trims the line. Y remains
                // available to look up throughout the toss and swing.
                if(serve && ManualView)
                    pitchTarget=Mathf.Clamp(pitchTarget-.092f*input.Mouse.y,-81,76);
                Trim=Mathf.Clamp(Trim+input.Mouse.x/370,-1,1);
                if(taking && !block && Rules.LastTeam!=0 && (Need==BeachAction.Pass || Need==BeachAction.Dive))
                    PassDrive=Mathf.Clamp(PassDrive+input.Mouse.y/285,-1,1);
            }
            else
            {
                yawTarget=Mathf.DeltaAngle(0,yawTarget+.105f*input.Mouse.x);
                pitchTarget=Mathf.Clamp(pitchTarget-.092f*input.Mouse.y,-81,76);
            }
            if(p.turn==Hits && p.action==BeachAction.Pass)
            {
                p.platformDrive=Mathf.MoveTowards(p.platformDrive,PassDrive,Dt*16);
                p.platformTurn=Mathf.MoveTowards(p.platformTurn,Trim,Dt*14);
            }
            p.controlYaw=Mathf.SmoothDampAngle(p.controlYaw,yawTarget,ref yawRate,.029f,750,Dt);
            Pitch=Mathf.SmoothDamp(Pitch,pitchTarget,ref pitchRate,.029f,650,Dt);
            // First person and behind share the mouse heading. The side camera
            // uses screen-relative movement and leaves the athlete facing court.
            MoveYaw=CameraMode==2 ? Mathf.Atan2(-SideCamera.x,-SideCamera.z)*Mathf.Rad2Deg : p.controlYaw;
        }

        // The forearm platform and the striking shoulder have different
        // ideal foot positions. Show the *remaining* step, accounting for
        // momentum the player will actually carry through the plant.
        private Vector3 HittingBase(Runner p)
        {
            var mark=Flat(Goal)-Quaternion.Euler(0,p.yaw,0)*Flat(Offset(BeachAction.Spike));
            mark.z=-Forward(0)*Mathf.Max(.38f,-Forward(0)*mark.z);
            return mark;
        }
        internal Vector3 GuidanceGap
        {
            get
            {
                var p=Players[0];
                bool attack=High(Need);
                var d=(attack ? HittingBase(p) : Spot)-Flat(p.feet);
                float left=Mathf.Max(0,Until);
                var v=Flat(p.velocity);
                if(attack && (p.Air || p.landAt>Clock || charging || left<.76f))
                {
                    if(p.landAt<=Clock)left=Mathf.Min(left,.53f);
                    float brake=p.Air ? 0 : p.landAt>Clock ? Mathf.Clamp(p.jumpAt-Clock,0,left) : Mathf.Min(.105f,left);
                    var carry=Vector3.MoveTowards(v,.27f*Intent,19*brake);
                    d-=(carry+v)*(.5f*brake)+carry*(left-brake);
                }
                return Quaternion.Euler(0,-MoveYaw,0)*d;
            }
        }

        // Freeze a correction only for an actual unconnected swing. Keep
        // the point winner and last-touch information separate from it.
        internal string MissAdvice { get; private set; }
        private void CheckSwingSpace()
        {
            var p=Players[0];
            if(Auto || !Rules.Live || p.turn!=Hits || !High(p.action) ||
                Rules.LastTeam!=0 || Rules.Touches!=2 || Receiver!=0 || MissAdvice!=null)return;
            float age=Clock-p.meet;
            if(age<0 || age>=Dt+.0001f)return;
            var local=Quaternion.Euler(0,-p.yaw,0)*(p.target-p.feet);
            var gap=local-Offset(BeachAction.Spike);
            string advice;
            if(Mathf.Abs(gap.x)>Mathf.Max(.38f,Mathf.Abs(gap.z)))
                advice=gap.x>0 ? "起跳前再向右调整" : "起跳前再向左调整";
            else if(gap.z>.38f)advice="球在前方，再往前上一步起跳";
            else if(gap.z<-.36f)advice="跑到球下方了，提前收步起跳";
            else if(gap.y>.24f)advice=p.velocity.y>0 ? "触球时还在上升，提早起跳" :
                p.velocity.y<-.25f ? "触球时已经下落，稍晚起跳" : "球在手上方，稍晚挥臂";
            else if(gap.y<-.29f)advice="球已低于击球点，提早挥臂";
            else advice="按 V 回看手与球擦过的位置";
            MissAdvice=(p.action==BeachAction.Tip ? "轻拍挥空" : "扣球挥空")+"    ·    "+advice;
        }

        private Vector3 Movement(Runner p,MotionInput input)
        {
            AssistedMove=Vector3.zero;
            Intent=(Face(MoveYaw)*input.Move.y+Right(MoveYaw)*input.Move.x).normalized*(input.Sprint ? 5.65f : 3.72f);
            // Neither looking at a ball nor a held direction gives the
            // motor permission to steer. Commit with the click or crouch.
            if(input.Move.sqrMagnitude>.01f || p.Air || p.recover>Clock || !Rules.Live || GoalTeam!=0 ||
                Receiver!=0 || OutsideLane!=0 || Until<=0 || p.landAt>Clock)return Intent;
            bool approach=High(Need) && charging && Until>.32f && (Gathering || Until<.84f);
            bool take=(Need==BeachAction.Pass || Need==BeachAction.Set) && Until<StepTime &&
                (input.Pass || input.RightClick && IsSecondBall || p.turn==Hits && (p.action==Need || p.action==BeachAction.HighPass));
            if(!approach && !take)return Intent;
            var d=(approach ? HittingBase(p) : Spot)-Flat(p.feet);
            float gap=d.magnitude;
            if(gap<=StepRange && gap>.012f)
            {
                float speed=Mathf.Min(StepSpeed,Mathf.Sqrt(24*gap));
                AssistedMove=d.normalized*Mathf.Min(speed,14*gap);
            }
            return Intent+AssistedMove;
        }

        // A missed block is a short, specific look over the shoulder.
        // The camera can finish turning before the feet touch down. Airborne
        // momentum and the body yaw are still governed by Move / FacePlay.
        private int recoveryHit=-1;
        private float trackEnd,turnEnd,turnSide,carryPanUntil;
        private Vector2 recoveryMouse;

        private void BlockLookInput(Runner p,ref MotionInput input)
        {
            if(ManualView || recoveryHit<0 || CameraMode==2)return;
            float across=turnSide*input.Mouse.x;
            if(Clock<carryPanUntil)
            {
                // Consume only the tail of the same swipe across touchdown.
                // Walking immediately uses the new bearing. A reversal or
                // lifting the mouse releases the next gesture.
                if(across>2)input.Mouse=Vector2.zero;
                else carryPanUntil=-1;
            }
            if(Clock>=turnEnd)return;
            if(p.Air && across>14)
            {
                carryPanUntil=p.landAt+.14f;
                input.Mouse=Vector2.zero;
            }
            // Finish the existing turn when the mouse is travelling the same
            // way. Adding the raw displacement again spins past the receiver.
            // T or a sustained counter-turn always releases the camera.
            recoveryMouse.x=Mathf.Max(0,recoveryMouse.x-across);
            recoveryMouse.y+=input.Mouse.y;
            if(recoveryMouse.x>=55 || Mathf.Abs(recoveryMouse.y)>=205 && Clock>trackEnd ||
                !p.Air && Clock>trackEnd && input.Move.sqrMagnitude>.01f)
            {
                turnEnd=-1;
                return;
            }
            if(!p.Air && Clock>trackEnd && (Mathf.Abs(input.Mouse.x)>9 || Mathf.Abs(input.Mouse.y)>9))
            {
                turnEnd=-1;
                return;
            }
            input.Mouse=Vector2.zero;
        }
        private bool RecoverBlock(Runner p,Vector3 eye)
        {
            bool eligible=Rules.Live && !Auto && !ManualView && CameraMode!=2;
            if(eligible && Hits!=recoveryHit && Rules.LastTeam==1 && !Rules.LastServe &&
                !Rules.LastBlock && (LastAction=="扣球" || LastAction=="控制球") && p.action==BeachAction.Block &&
                p.landAt>Clock && GoalTeam==0 && Receiver==1 && Until>.20f && Clock-hitAt<.032f)
            {
                recoveryHit=Hits;
                recoveryMouse=Vector2.zero;
                trackEnd=hitAt+(arrival-hitAt)/3;
                turnEnd=Mathf.Min(arrival+.05f,Mathf.Max(trackEnd,p.landAt)+.24f);
                var lane=Flat(Goal-p.feet);
                // Choose the shoulder the ball actually passes first. A
                // diagonal can finish on the far side of the receiver and
                // used to reverse the camera in mid-turn, above the head.
                var lead=Ball.Position-eye+VolleyBall.FeedTravel(Ball.Velocity,.110f,true);
                float across=Vector3.Dot(Right(ViewYaw),lead);
                turnSide=Mathf.Sign(Mathf.Abs(across)>.16f ? across : Vector3.Dot(Right(ViewYaw),lane));
                eyeTurn=eyeLift=0;
                suppressLook=manualPitch=-10;
                keepBearing=false;
            }
            if(recoveryHit<0 || Clock>=turnEnd)return false;
            if(!eligible || walking || Hits!=recoveryHit &&
                (Hits!=recoveryHit+1 || Rules.LastPlayer!=1))
            {
                turnEnd=-1;
                return false;
            }

            var ball=Ball.Position-eye;
            var mate=Players[1].feet+Vector3.up*1.48f-eye;
            // Lead the overhead pass briefly, then ease from ball to partner.
            // A fixed yaw limit relative to the frozen airborne feet used to
            // leave the view pointing sideways at touchdown.
            var look=ball+VolleyBall.FeedTravel(Ball.Velocity,.110f,true);
            float change=Mathf.SmoothStep(0,1,Mathf.InverseLerp(trackEnd,trackEnd+.135f,Clock));
            look=Vector3.Lerp(look,mate,change);
            float delta=Mathf.DeltaAngle(ViewYaw,Mathf.Atan2(look.x,look.z)*Mathf.Rad2Deg);
            if(Mathf.Abs(delta)>155 || Mathf.Abs(delta)>104 && turnSide*eyeTurn>95)
                delta=turnSide*Mathf.Abs(delta);
            float tilt=Mathf.Clamp(-Mathf.Atan2(look.y,Mathf.Max(.3f,Flat(look).magnitude))*Mathf.Rad2Deg,-54,38);
            ViewYaw=Mathf.SmoothDamp(ViewYaw,ViewYaw+delta,ref eyeTurn,.086f,397,Dt);
            gazePitch=Mathf.SmoothDamp(gazePitch,tilt,ref eyeLift,.105f,255,Dt);
            yawTarget=p.controlYaw=ViewYaw;
            pitchTarget=Pitch=gazePitch;
            yawRate=pitchRate=0;
            LookAssist=Mathf.MoveTowards(LookAssist,1,Dt*6);
            releaseYaw=ViewYaw;releasePitch=gazePitch;
            lastLook=-10;
            return true;
        }

        private bool WatchBlock(Runner p)
        {
            if(!Rules.Live || Mathf.Abs(p.feet.z)>1.45f || Rules.LastServe)return false;
            if(Rules.LastBlock)return Rules.LastPlayer==0 && Clock-hitAt<1.05f;
            if(Rules.LastTeam!=1)return false;
            if(Rules.Touches==3)return p.action==BeachAction.Block && Clock-hitAt<.18f;
            if(GoalTeam!=1 || Crossed)return false;
            // Start as the ball drops to a nearby setter. Waiting for
            // the jump leaves too little time to see the rising set.
            if(Need==BeachAction.Set)return Until<.47f && Mathf.Abs(Goal.z)<2.5f &&
                Mathf.Abs(Goal.x-p.feet.x)<2.7f;
            return Need==BeachAction.Spike && (Blocker==0 || Mathf.Abs(Goal.x-p.feet.x)<1.4f);
        }

        internal void UpdatePlayerEye(Vector3 eye)
        {
            UpdateGaze(eye);
            // Keep this pitch offset separate from the mouse baseline. Tiny
            // horizontal corrections must neither cancel it nor accumulate it.
            if(ManualView || CameraMode!=0)
            {
                overheadLift=liftRate=0;
                return;
            }
            float lift=0;
            var p=Players[0];
            bool closeSet=Need==BeachAction.Set && Flat(Spot-p.feet).sqrMagnitude<1;
            bool block=WatchBlock(p);
            if(block || (Need==BeachAction.Set || Need==BeachAction.Spike) &&
                Until>0 && Until<(closeSet ? 1.25f : .95f) && LocalPlay(p))
            {
                var rel=Ball.Position-eye;
                float depth=Vector3.Dot(Face(ViewYaw),rel);
                if(block ? rel.y>.1f && depth>.04f && Mathf.Abs(Vector3.Dot(Right(ViewYaw),rel))<1.3f*depth+.4f :
                    rel.y>.35f && rel.y>Flat(rel).magnitude)
                {
                    // A ball just behind the crown can be above the frame
                    // even at modest elevation. Use depth along the gaze.
                    float angle=Mathf.Atan2(rel.y,depth)*Mathf.Rad2Deg;
                    float nearEdge=Mathf.SmoothStep(0,1,Mathf.InverseLerp(23,34,angle+gazePitch));
                    float target=Mathf.Min(76,angle-16);
                    if(block && !Rules.LastBlock)target=Mathf.Max(16,target);
                    lift=nearEdge*Mathf.Clamp(gazePitch+target,0,block ? 68 : 42);
                    if(Clock<lookDownUntil && (!block || lift>=overheadLift))
                    {
                        lift=overheadLift;
                        liftRate=0;
                    }
                }
            }
            overheadLift=Mathf.SmoothDamp(overheadLift,lift,ref liftRate,.105f,174,Dt);
            overheadLift=Mathf.Clamp(overheadLift,0,Mathf.Max(0,81+gazePitch));
        }

        private void UpdateGaze(Vector3 eye)
        {
            var p=Players[0];
            if(RecoverBlock(p,eye))return;
            bool serve=Serving && Rules.Server==0 && Tossed;
            bool block=p.action==BeachAction.Block && blocking && p.Air;
            float left=serve ? UntilServe : Until;
            bool overhead=Need==BeachAction.Set || Need==BeachAction.Spike;
            float window=serve ? .89f : Mathf.Clamp((arrival-hitAt)/3f,.15f,overhead ? .56f : .46f);
            bool local=serve || block || LocalPlay(p);
            bool finish=Rules.RallyOver && Tossed && !ManualView;
            bool active=!ManualView && local && (block || left<window) && Clock>=suppressLook;
            if(active)
            {
                lastLook=Clock; lastLookHits=Hits;
            }
            // Keep the exit in view briefly after a personal touch. A manual
            // look cancels this and must not re-engage when the mouse stops.
            if(Clock<suppressLook || ManualView)lastLook=-10;
            bool setExit=Rules.LastPlayer==0 && !walking && (LastAction=="二传" || LastAction=="快传");
            bool tail=!ManualView && Clock-lastLook<(setExit ? .45f : Rules.LastPlayer==0 ? .24f : .14f) && Clock>=suppressLook &&
                (Hits==lastLookHits || Rules.LastPlayer==0);
            float influence=active || tail || finish ? 1 : 0;
            // Ease into overhead play over a longer portion of the last
            // third. Body and camera have time to turn without snapping.
            float engage=overhead && !block && !serve && !finish ? 4.5f : 8;
            LookAssist=Mathf.MoveTowards(LookAssist,influence,Dt*(influence>0 ? engage : 5.6f));
            var rel=Ball.Position-eye;
            // A self-initiated toss begins just below the eyes. Lead the
            // rising arc in pitch to account for neck/camera inertia while
            // keeping the player's serve bearing and WASD axes untouched.
            if(serve && active && Ball.Velocity.y>0)
            {
                float lead=Mathf.Min(.12f,Ball.Velocity.y/10.5f);
                rel+=VolleyBall.FeedTravel(Ball.Velocity,lead,true);
            }
            // On a low pass the ball dives through the bottom of the
            // frame more quickly than a reactive neck can follow. Lead
            // pitch only. The walking direction and free mouse stay intact.
            var ahead=rel;
            bool low=!ManualView && local && !serve && !block && !finish &&
                (Need==BeachAction.Pass || Need==BeachAction.Dive) &&
                Ball.Velocity.y<0 && Until>0 && Until<Mathf.Min(window,.26f) &&
                Clock>=manualPitch && Vector3.Dot(Face(p.controlYaw),rel)>.12f;
            lowLook=Mathf.MoveTowards(lowLook,low ? 1 : 0,Dt*(low ? 19 : 7.5f));
            bool rising=tail && Rules.LastPlayer==0 && Ball.Velocity.y>0 &&
                (LastAction=="一传" || LastAction=="扑救") && !finish;
            if(rising)
                ahead+=VolleyBall.FeedTravel(Ball.Velocity,.053f,true)-p.velocity*.053f;
            if(low)
            {
                float lead=Mathf.Min(.089f,Until);
                ahead+=VolleyBall.FeedTravel(Ball.Velocity,lead,true)-p.velocity*lead;
            }
            float flat=Flat(rel).magnitude;
            float horizontal=Mathf.Atan2(rel.x,rel.z)*Mathf.Rad2Deg;
            float vertical=Mathf.Clamp(Mathf.Atan2(-ahead.y,Mathf.Max(.08f,Flat(ahead).magnitude))*Mathf.Rad2Deg*.92f,-80,66);
            if(low)releaseLow=vertical=Mathf.Min(vertical,36);
            else if(lowLook>0 && Rules.LastPlayer==0)
                releaseLow=Mathf.Clamp(vertical,-27,36);
            float manualDelta=Mathf.DeltaAngle(p.controlYaw,horizontal);
            if(active || finish)
            {
                // Near the crown the azimuth is ill-conditioned. The torso
                // gives the intended delivery bearing even at that singularity.
                float align=SetLook(0);
                float front=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.09f,.36f,flat))*
                    Mathf.SmoothStep(0,1,Mathf.InverseLerp(151,80,Mathf.Abs(manualDelta)));
                float intent=p.controlYaw+Mathf.Clamp(manualDelta,-56,56)*front;
                releaseYaw=finish ? horizontal : serve ? p.controlYaw : Mathf.LerpAngle(intent,p.yaw,align);
                releasePitch=vertical;
            }
            else if(tail && Rules.LastPlayer==0)
            {
                releasePitch=vertical;
                if(p.setLook>.8f && (LastAction=="二传" || LastAction=="快传"))releaseYaw=p.yaw;
                else if(Mathf.Abs(manualDelta)<85 && flat>.21f)
                    releaseYaw=p.controlYaw+Mathf.Clamp(manualDelta,-48,48);
                // Don't rebound into an empty sky when a player looked
                // almost straight up to judge the ball's descent.
                if(Pitch<-35 && vertical>-32)
                {
                    pitchTarget=Mathf.Max(pitchTarget,Mathf.Min(-18,vertical));
                    Pitch=Mathf.MoveTowards(Pitch,pitchTarget,Dt*185);
                }
            }
            if(LookAssist==0 && lowLook==0 && Mathf.Abs(Mathf.DeltaAngle(ViewYaw,p.controlYaw))<.08f &&
                Mathf.Abs(gazePitch-Pitch)<.08f)
            {
                eyeTurn=eyeLift=0;
                ViewYaw=p.controlYaw; gazePitch=Pitch;
                return;
            }
            float w=Mathf.SmoothStep(0,1,LookAssist);
            bool direct=Clock<suppressLook;
            if(!finish && direct && keepBearing && !walking && !ManualView)
            {
                eyeTurn=0;
            }
            else if(!finish && (walking || direct || serve))
            {
                ViewYaw=p.controlYaw; eyeTurn=0;
            }
            else
            {
                float target=Mathf.LerpAngle(p.controlYaw,releaseYaw,w);
                ViewYaw=Mathf.SmoothDampAngle(ViewYaw,target,ref eyeTurn,
                    active && p.setLook>.7f ? .072f : .112f,finish ? 210 : active && overhead ? 226 : 265,Dt);
            }
            // Lift the eyes first if the incoming ball is high behind the
            // shoulder. Starting both axes with the same slow blend delays
            // seeing it, then combines two peak rates while turning to set.
            bool high=active && overhead && !serve && !block;
            float pitchMix=high ? Mathf.SmoothStep(0,1,LookAssist*2.75f) : w;
            float height=Mathf.Lerp(Pitch,releasePitch,pitchMix);
            if(lowLook>0)height=Mathf.Lerp(height,releaseLow,Mathf.SmoothStep(0,1,lowLook));
            if(!finish && direct && lowLook<=0)height=Pitch;
            if(!finish && direct && (ManualView || Clock<manualPitch ||
                lowLook<=0 && Mathf.Abs(gazePitch-Pitch)<.06f)){gazePitch=Pitch;eyeLift=0;}
            else gazePitch=Mathf.SmoothDamp(gazePitch,height,ref eyeLift,
                active && serve ? .078f : low || rising ? .079f : high ? .089f : .105f,
                active && serve ? 356 : rising ? 319 : low ? 298 : high ? 292 : active && overhead ? 260 : 268,Dt);
        }
    }
}
