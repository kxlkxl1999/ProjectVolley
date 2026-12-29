using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        // The player's mouse heading, the camera and the torso are distinct.
        // The setter can square up to the partner without rotating a held W.
        internal float ViewYaw, ViewPitch, LookAssist, MoveYaw;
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
            Players[0].controlYaw=yawTarget=ViewYaw;
            Pitch=pitchTarget=ViewPitch;
            yawRate=pitchRate=eyeTurn=eyeLift=LookAssist=0;
            lastLook=-10;
        }
        private float yawTarget,pitchTarget,yawRate,pitchRate,eyeTurn,eyeLift;
        private float suppressLook,lastLook,releaseYaw,releasePitch;
        private bool walking;
        private int lastLookHits;
        internal bool Steer {get;private set;}

        private void ResetControl()
        {
            ViewYaw=MoveYaw=yawTarget=Players[0].controlYaw;
            pitchTarget=Pitch=ViewPitch=yawRate=pitchRate=eyeTurn=eyeLift=LookAssist=0;
            walking=Steer=false; lastLook=suppressLook=-10;
            lastLookHits=-1;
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
            return Need==BeachAction.Set ? Until<=.21f : Need==BeachAction.Pass ? Until<=.166f :
                Need==BeachAction.Spike && p.Air && Until<=.236f;
        }

        private void ReadLook(Runner p,MotionInput input)
        {
            bool move=input.Move.sqrMagnitude>.01f;
            bool serve=Serving && Rules.Server==0 && Tossed;
            bool block=Rules.Live && p.Air && Mathf.Abs(p.feet.z)<1.18f && Rules.LastTeam==1 && input.Held;
            bool taking=LocalPlay(p);
            // Pro consumes the shot trim only after an intentional wind-up.
            Steer=!Easy && (serve && (input.Pass || serveClick) && UntilServe<.39f ||
                taking && Until<.36f && (input.Pass || input.RightClick || p.turn==Hits) || block);
            bool manual=!Steer && input.Mouse.sqrMagnitude>.001f;
            if(manual || move && !walking)
            {
                // Hand off at the visible bearing. Never unwind the camera
                // back through an earlier yaw once the player takes over.
                if(Mathf.Abs(Mathf.DeltaAngle(ViewYaw,p.controlYaw))>.01f)
                {
                    yawTarget=p.controlYaw=ViewYaw;
                    yawRate=eyeTurn=0;
                }
                if(manual)
                {
                    if(Mathf.Abs(ViewPitch-Pitch)>.01f)
                    {
                        Pitch=pitchTarget=ViewPitch;
                        pitchRate=eyeLift=0;
                    }
                    suppressLook=Clock+.115f;
                }
            }
            walking=move;
            if(Steer)
            {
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
                p.platformDrive=Mathf.MoveTowards(p.platformDrive,PassDrive,Dt*16);
            p.controlYaw=Mathf.SmoothDampAngle(p.controlYaw,yawTarget,ref yawRate,.029f,750,Dt);
            Pitch=Mathf.SmoothDamp(Pitch,pitchTarget,ref pitchRate,.029f,650,Dt);
            // First person and behind share the mouse heading. The side camera
            // uses screen-relative movement and leaves the athlete facing court.
            MoveYaw=CameraMode==2 ? Mathf.Atan2(-SideCamera.x,-SideCamera.z)*Mathf.Rad2Deg : p.controlYaw;
        }

        private Vector3 Movement(Runner p,MotionInput input)
        {
            AssistedMove=Vector3.zero;
            Intent=(Face(MoveYaw)*input.Move.y+Right(MoveYaw)*input.Move.x).normalized*(input.Sprint ? 5.65f : 3.72f);
            // Never override a held direction or move an idle observer. The
            // short Easy adjustment requires a deliberate attempt to play.
            if(Easy && !walking && !p.Air && LocalPlay(p) && Until>.035f && Until<.28f &&
                (input.Pass || input.RightClick || p.turn==Hits))
            {
                Vector3 delta=Flat(Spot-p.feet);
                if(delta.magnitude<=.40f && delta.magnitude>.045f && Flat(p.velocity).magnitude<1.65f)
                    AssistedMove=Vector3.ClampMagnitude(delta*6.7f,1.38f);
            }
            return Intent+AssistedMove;
        }

        internal void UpdatePlayerEye(Vector3 eye)
        {
            var p=Players[0];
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
            bool tail=!ManualView && Clock-lastLook<(Rules.LastPlayer==0 ? .24f : .14f) && Clock>=suppressLook &&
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
            bool low=active && !serve && !block && (Need==BeachAction.Pass || Need==BeachAction.Dive) &&
                Ball.Velocity.y<0 && Until>0;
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
            if(low)vertical=Mathf.Min(vertical,35);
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
                if(p.setLook>.8f && LastAction=="二传")releaseYaw=p.yaw;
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
            if(LookAssist==0 && Mathf.Abs(Mathf.DeltaAngle(ViewYaw,p.controlYaw))<.08f &&
                Mathf.Abs(ViewPitch-Pitch)<.08f)
            {
                eyeTurn=eyeLift=0;
                ViewYaw=p.controlYaw; ViewPitch=Pitch;
                return;
            }
            float w=Mathf.SmoothStep(0,1,LookAssist);
            bool direct=Clock<suppressLook;
            if(!finish && (walking || direct || serve))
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
            if(!finish && direct){ViewPitch=Pitch;eyeLift=0;}
            else ViewPitch=Mathf.SmoothDamp(ViewPitch,Mathf.Lerp(Pitch,releasePitch,pitchMix),ref eyeLift,
                active && serve ? .078f : low || rising ? .079f : high ? .089f : .105f,
                active && serve ? 356 : rising ? 319 : low ? 298 : high ? 292 : active && overhead ? 260 : 268,Dt);
        }
    }
}
