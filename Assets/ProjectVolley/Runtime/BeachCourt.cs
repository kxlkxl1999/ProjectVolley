using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    internal sealed partial class BeachCourt : IDisposable
    {
        private enum Page { Lobby, Live, Result, Review, Paused }
        private Page page, resume;
        private readonly BeachMatch game=new BeachMatch();
        private BeachRules score => game.Rules;
        private readonly BeachPose[] rigs=new BeachPose[4];
        private readonly BeachScenery sea;
        private readonly BeachTape tape;
        private readonly TrainingAudio audio;
        private readonly BeachSound sandSound;
        private const int TailTicks=240;
        private bool Coasting => page==Page.Result && score.RallyOver && game.Tick<tape.Current.decision+TailTicks;
        private readonly GameObject root;
        private readonly Transform ball;
        private readonly Camera view;
        private readonly Font font;
        private readonly bool testing;
        private readonly List<GameObject> indoor=new List<GameObject>();
        private readonly float far;
        private float roomNear;
        private int cam, lens, focus, reviewIndex, seed, first;
        private float accumulator, slow=1, freeYaw, freePitch, distance;
        private Vector3 freePos;
        private readonly FeedPreview lab;
        private readonly Quaternion[] eyes=new Quaternion[4];
        private int matchSeed;
        private float behindYaw,behindSpeed;
        private bool quick=true,easy=true,hide,ignore;
        private MotionInput pending;
        internal bool Playing => page==Page.Live;
        internal bool Visible => root.activeSelf;
        private bool Watching => page==Page.Review;
        private bool ReviewFirst => Watching && lens==4;
        private float cursor, from, to, rate;
        private bool clip,paused;
        private BeachTape.Frame sample;
        private BeachTape.Point point => archived ?? tape.history[reviewIndex];
        private static readonly string[] Names={"你","队友","对手 1","对手 2"};
        private static readonly string[] Cams={"第一人称","背后跟随","全场侧视"};
        private static readonly string[] ReviewCams={"全场环绕","自由飞行","跟随球员","跟随排球","球员视角"};

        internal BeachCourt(FeedPreview lab,Font text,Transform original,TrainingAudio audio)
        {
            this.lab=lab;
            testing=lab.Testing;
            font=text; view=lab.view; far=view.farClipPlane; this.audio=audio;
            foreach(Transform child in lab.transform)
                if(child.gameObject.activeSelf && !view.transform.IsChildOf(child)) indoor.Add(child.gameObject);
            root=new GameObject("Beach · doubles");
            root.transform.SetParent(lab.transform,false);
            sea=new BeachScenery(root.transform);
            sandSound=new BeachSound(root,view,testing,audio);
            for(int i=0;i<4;i++) rigs[i]=new BeachPose(root.transform,lab.courtShader,i);
            tape=new BeachTape(rigs);
            game.Rigs=rigs; game.PoseStep=Pose;
            ball=UnityEngine.Object.Instantiate(original,root.transform,false);
            ball.gameObject.SetActive(true);
            root.SetActive(false);
        }
        // Replay the same seeded in-engine rally at the title screen. Its
        // own match never enters the player's tape, HUD, audio or statistics.
        private readonly BeachMatch demo=new BeachMatch { Auto=true, CameraMode=2 };
        private float demoTime;
        private int demoTail;
        internal int DemoStep => demo.Tick;
        internal int DemoHits => demo.Hits;
        internal float DemoFade => demoTail>0 ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(91,135,demoTail)) :
            Mathf.SmoothStep(1,0,Mathf.Clamp01(demo.Clock/.36f));

        internal void OpenDemo()
        {
            ActivateCourt();
            demo.Rigs=rigs;
            demo.PoseStep=PoseDemo;
            StartDemo();
            ShowDemo(0);
        }

        private void PoseDemo() => PoseRigs(demo,false);
        private void StartDemo()
        {
            demo.Begin(true,true,3,348);
            demo.SeekCheckDraw(110);
            demoTime=0;
            demoTail=0;
            for(int i=0;i<4;i++)rigs[i].Reset(demo.Players[i].feet,demo.Players[i].yaw);
            PoseDemo();
        }

        internal void ShowDemo(float elapsed)
        {
            demoTime+=Mathf.Min(.075f,elapsed);
            while(demoTime>=BeachMatch.Dt)
            {
                demoTime-=BeachMatch.Dt;
                if(!demo.Rules.RallyOver)demo.Step(default);
                else
                {
                    demo.FollowThrough();
                    if(++demoTail>=135)StartDemo();
                }
            }
            var b=demo.Ball;
            ShowBall(b.Position,b.Rotation,b.Net,b.Splash);
            // Sideline camera, with the action in the open space above the
            // controls. Drift along the court without chasing each hit.
            float t=demo.Clock;
            float fov=Mathf.Max(49,Mathf.Atan(10.8f/(13.8f*view.aspect))*Mathf.Rad2Deg*2);
            Look(new Vector3(13.23f+.68f*Mathf.Cos(t*.25f),4.2f+.42f*Mathf.Sin(t*.23f),
                -5.36f+1.5f*Mathf.Sin(t*.22f)),new Vector3(0,-.19f,-.6f),fov);
        }

        internal void Open()
        {
            ActivateCourt();
            Lobby();
        }
        private void ActivateCourt()
        {
            foreach(var child in indoor) child.SetActive(false);
            root.SetActive(true);
            // A thumb can pass just in front of the eyes during a set.
            // Keep the same near plane in play and when revisiting a note.
            roomNear=view.nearClipPlane;
            view.nearClipPlane=Mathf.Min(.016f,roomNear);
            view.farClipPlane=Mathf.Max(far,450);
        }
        internal void Close()
        {
            lab.Guide.Hide();
            root.SetActive(false);
            foreach(var child in indoor) child.SetActive(true);
            view.farClipPlane=far;
            view.nearClipPlane=roomNear;
            audio.Silence();
            tape.Reset(); Capture(false);
        }
        public void Dispose() {tape.Dispose(); sea.Dispose(); sandSound.Dispose();}
        internal void Refocus(bool on)
        {
            if(!on && Playing && !testing){resume=page;page=Page.Paused;}
            Capture(on && Playing);
        }
        private void Capture(bool on)
        {
            ignore=true;
            pending=default;
            if(testing) return;
            Cursor.lockState=on ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible=!on;
        }
        private void Lobby()
        {
            page=Page.Lobby;
            game.Begin(quick,easy,first);
            game.Auto=false;
            hide=false; slow=1;
            tape.Reset(); cam=1;
            ReadyRigs();
            Capture(false);
            ShowBall(game.Ball.Position,game.Ball.Rotation,game.Ball.Net,game.Ball.Splash);
            LiveView();
        }
        private void Start(bool auto=false,int? sequence=null,bool swapped=false)
        {
            game.Auto=auto;
            matchSeed=sequence ?? unchecked(Environment.TickCount+(++seed)*31);
            game.Begin(quick,easy,first,matchSeed,swapped);
            tape.Reset();
            cam=auto ? 2 : 0; slow=1;
            Next();
        }
        private void Next()
        {
            FinishTail();
            sandSound.Reset();
            if(score.RallyOver)game.Reset();
            page=Page.Live;
            accumulator=0;
            ReadyRigs();
            UpdateEyes(true);
            tape.Start(game,matchSeed,eyes);
            Capture(true);
            PresentLive();
        }
        private void ReadyRigs()
        {
            for(int i=0;i<4;i++) rigs[i].Reset(game.Players[i].feet,game.Players[i].yaw);
            Pose();
        }
        private void Pose() => PoseRigs(game,cam==0);
        internal static void PoseRigs(BeachMatch game,bool firstPerson)
        {
            for(int i=0;i<4;i++)
            {
                var p=game.Players[i];
                var partner=game.Players[i^1];
                game.Rigs[i].Body.blockLane=Mathf.Abs(p.feet.z-partner.feet.z)<.83f && Mathf.Abs(partner.feet.z)<1.42f ?
                    p.feet.x-partner.feet.x : 0;
                bool ready=game.VisualReady(p);
                var act=ready ? game.HandsHigh ? BeachAction.HighPass : game.Need : p.action;
                float age=ready ? -Mathf.Max(act==BeachAction.Spike ? .075f : .036f,game.Until) : game.Clock-p.meet;
                game.Rigs[i].allowCrownSet=game.Easy && !game.Auto && i==0;
                game.Rigs[i].quickDelivery=!ready && p.quickSet;
                game.Rigs[i].Tick(p.feet,p.velocity,p.yaw,game.Ball.Position,act,age,
                    ready ? game.Goal : p.target,firstPerson && i==0,p.squat,p.jumpAt-game.Clock,
                    i==0 && !game.Auto ? Quaternion.Euler(game.ViewPitch,game.ViewYaw,0)*Vector3.forward : Vector3.zero,
                    i==game.Receiver && (game.Need==BeachAction.Spike || game.Need==BeachAction.Tip) ? game.Until : -1f,game.Ball.Velocity.magnitude,p.landAt-game.Clock,ready ? 0 : p.shotYaw,ready ? 0 : p.platformDrive,ready ? 0 : p.platformTurn,game.ServicePace(p));
            }
            for(int i=0;i<4;i+=2)
                AthleteView.ShareBeachSpace(game.Rigs[i].Body,game.Rigs[i+1].Body,
                    game.VisualReady(game.Players[i]) ? game.Need : game.Players[i].action,
                    game.VisualReady(game.Players[i+1]) ? game.Need : game.Players[i+1].action);
        }
        private void Step(MotionInput input)
        {
            int nets=game.Ball.NetHits;
            var speed=game.Ball.Velocity;
            bool landed=game.Ball.Landed;
            game.CameraMode=cam;
            game.Step(input);
            UpdateEyes(false);
            sandSound.Tick(game,speed,landed,cam,game.Ball.NetHits>nets,EyePoint(0,game.Players[0].yaw),eyes[0]);
            input.Guide=lab.Guide.State;
            tape.Capture(game,eyes,input);
            if(score.RallyOver)
            {
                accumulator=0;
                page=Page.Result; Capture(false);
            }
        }
        private void CoastStep(bool audible)
        {
            int nets=game.Ball.NetHits;
            var speed=game.Ball.Velocity;
            bool landed=game.Ball.Landed;
            game.FollowThrough();
            UpdateEyes(false);
            if(audible) sandSound.Tick(game,speed,landed,cam,game.Ball.NetHits>nets,EyePoint(0,game.Players[0].yaw),eyes[0]);
            tape.Capture(game,eyes,default);
        }
        private void FinishTail()
        {
            while(Coasting)CoastStep(false);
        }

        private void ShowBall(Vector3 pos,Quaternion q,NetState net,Vector4 splash)
        {
            ball.SetPositionAndRotation(pos,q);
            sea.Present(net,pos,splash);
        }
        private void PresentLive()
        {
            ShowBall(game.Ball.Position,game.Ball.Rotation,game.Ball.Net,game.Ball.Splash);
            LiveView();
            if(Playing && easy && !game.Auto && (!testing || pilot) && !hide && score.Live &&
               (game.GoalTeam==0 || game.Blocker==0))
                lab.Guide.Show(game.Ball,null,game.StandardPosition);
            else lab.Guide.Hide();
        }
        private void Look(Vector3 pos,Vector3 at,float fov)
        {
            view.fieldOfView=fov;
            view.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(at-pos,Vector3.up));
        }
        private Vector3 EyePoint(int id,float yaw) =>
            rigs[id].Head+BeachMatch.Face(yaw)*.085f+Vector3.up*.065f;

        // Smooth on the physics clock for all four players. A seek to contact
        // has the same heading as a continuous run, even from another lens.
        private void UpdateEyes(bool snap)
        {
            float face=game.Forward(0)>0 ? 0 : 180;
            if(snap) {behindYaw=face;behindSpeed=0;}
            if(!game.Auto)game.UpdatePlayerEye(EyePoint(0,game.Players[0].yaw));
            float orbit=!game.Auto && !score.RallyOver ? game.ViewYaw : game.SetLook(0)>0 ? game.Players[0].yaw : face;
            behindYaw=Mathf.SmoothDampAngle(behindYaw,orbit,ref behindSpeed,.145f,248,BeachMatch.Dt);
            for(int i=0;i<4;i++)
            {
                var p=game.Players[i];
                if(i==0 && !game.Auto)
                {
                    eyes[i]=Quaternion.Euler(game.ViewPitch,game.ViewYaw,0);
                    continue;
                }
                float pitch=0, heading=p.yaw;
                float weight=1;
                if(game.Tossed || score.RallyOver || i!=0)
                {
                    var rel=game.Ball.Position-EyePoint(i,p.yaw);
                    float flat=BeachMatch.Flat(rel).magnitude;
                    float yaw=Mathf.Atan2(rel.x,rel.z)*Mathf.Rad2Deg;
                    float follow=(1-game.SetLook(i))*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.24f,flat));
                    if(score.RallyOver && game.Tossed)
                    {
                        float prev=eyes[i].eulerAngles.y;
                        heading=Mathf.MoveTowardsAngle(prev,yaw,11f*follow);
                    }
                    else
                    {
                        float arc=Mathf.DeltaAngle(p.yaw,yaw);
                        heading+=Mathf.Clamp(arc,-94,94)*follow*Mathf.InverseLerp(161,106,Mathf.Abs(arc));
                    }
                    pitch=Mathf.Clamp(Mathf.Atan2(-rel.y,Mathf.Max(.046f,flat))*Mathf.Rad2Deg*.91f,-80,70);
                    weight=Mathf.InverseLerp(.04f,.25f,rel.magnitude);
                }
                // Preserve a level horizon under the ball. Lead into the
                // set with the torso, keeping elevation tracking independent.
                if(snap)
                {
                    eyes[i]=Quaternion.Euler(pitch,heading,0);
                    continue;
                }
                var old=eyes[i].eulerAngles;
                float blend=1-Mathf.Exp(-BeachMatch.Dt*19*weight);
                float turn=Mathf.Lerp(blend,1,game.SetLook(i));
                var change=new Vector2(Mathf.DeltaAngle(old.x,pitch)*blend,Mathf.DeltaAngle(old.y,heading)*turn);
                change=Vector2.ClampMagnitude(change,380*BeachMatch.Dt);
                eyes[i]=Quaternion.Euler(old.x+change.x,old.y+change.y,0);
            }
        }
        private void LiveView()
        {
            for(int i=0;i<4;i++) rigs[i].SetFirstPerson(cam==0 && i==0);
            var p=game.Players[0];
            var b=game.Ball.Position;
            if(page==Page.Lobby)
            {
                Look(new Vector3(6.45f,3.63f,-11.67f),new Vector3(-.2f,1,-1.45f),58);
                return;
            }
            if(cam==0)
            {
                view.fieldOfView=79;
                view.transform.SetPositionAndRotation(EyePoint(0,p.yaw),eyes[0]);
            }
            else if(cam==1)
            {
                var foot=BeachMatch.Flat(p.feet);
                float weight=game.SetLook(0);
                // Orbit on a constant radius. A straight position blend would
                // fly through the player on a wide turn.
                var forward=BeachMatch.Face(game.Auto || score.RallyOver ? behindYaw : game.ViewYaw);
                var pos=foot+3.35f*Vector3.up-4.45f*forward;
                var aim=foot+4*forward+(1.37f+.24f*b.y)*Vector3.up;
                if(game.Auto) aim.x+=.42f*(1-weight)*(b.x-p.feet.x);
                else aim.y=1.8f-3.4f*Mathf.Sin(game.ViewPitch*Mathf.Deg2Rad);
                if(score.RallyOver && game.Tossed)
                {
                    float follow=Mathf.SmoothStep(0,1,(game.Tick-tape.Current.decision)*BeachMatch.Dt/.48f);
                    // Keep a dead ball in shot even if it rolls past the
                    // player on the camera side of the baseline.
                    var drift=BeachMatch.Flat(b-foot);
                    pos+=follow*.67f*drift;
                    aim=Vector3.Lerp(aim,b+.35f*Vector3.up,.92f*follow);
                }
                Look(pos,aim,65);
            }
            else Look(game.SideCamera,Vector3.up*1.1f,Mathf.Max(54,Mathf.Atan(10.9f/(14*view.aspect))*Mathf.Rad2Deg*2));
        }

        private void Watch(int index,bool highlight)
        {
            FinishTail();
            pinned=null;
            page=Page.Review;
            if(archived==null) reviewIndex=Mathf.Clamp(index,0,tape.history.Count-1);
            clip=highlight;
            float at=point.frames[point.highlight].MarkTime;
            from=clip ? Mathf.Max(0,at-1.65f) : 0;
            to=clip ? Mathf.Min(point.End,at+1.22f) : point.End;
            cursor=from;
            rate=clip ? .35f : 1;
            paused=false;
            focus=Mathf.Max(0,point.frames[point.highlight].last);
            lens=clip ? 2 : 0;
            tape.Show(point,cursor);
            InitLens();
            Capture(false);
            RenderReview();
        }
        private void InitLens()
        {
            float s=Watching ? (rigs[focus].Body.Root.forward.z>=0 ? 1 : -1) : game.Forward(focus/2);
            freeYaw=lens==0 ? -76 : (s>0 ? 32 : -148);
            freePitch=lens==0 ? 26 : 15;
            distance=lens==0 ? 16 : lens==3 ? 4.8f : 3.9f;
            if(lens==1)
            {
                freePos=view.transform.position;
                freeYaw=view.transform.eulerAngles.y;
                freePitch=Mathf.DeltaAngle(0,view.transform.eulerAngles.x);
            }
        }
        private void RenderReview()
        {
            sample=tape.Show(point,cursor);
            ShowBall(sample.ball,sample.spin,sample.net,sample.splash);
            for(int i=0;i<4;i++) rigs[i].SetFirstPerson(ReviewFirst && i==focus);
            if(pinned!=null && pinned.Same(cursor,lens,focus,freeYaw,freePitch,freePos,distance))
            {
                SetCamera(pinned);
                return;
            }
            pinned=null;
            var q=Quaternion.Euler(freePitch,freeYaw,0);
            var player=rigs[focus].Body.Root;
            if(lens==1) view.transform.SetPositionAndRotation(freePos,q);
            else if(lens==4)
            {
                int i=point.At(cursor);
                var next=point.frames[Math.Min(i+1,point.frames.Count-1)];
                float f=Mathf.InverseLerp(sample.Time,next.Time,cursor);
                var a=sample.actors[focus]; var b=next.actors[focus];
                view.fieldOfView=79;
                view.transform.SetPositionAndRotation(EyePoint(focus,Mathf.LerpAngle(a.yaw,b.yaw,f)),
                    Quaternion.Slerp(a.gaze,b.gaze,f));
            }
            else
            {
                var at=lens==0 ? Vector3.up*1.26f : lens==2 ? player.position+Vector3.up*1.17f : sample.ball;
                var pos=at-q*Vector3.forward*distance;
                pos.y=Mathf.Max(.13f,pos.y);
                Look(pos,at,lens==0 ? Mathf.Max(54,Mathf.Atan(11/(16*view.aspect))*Mathf.Rad2Deg*2):61);
            }
        }
        private void ReviewExit()
        {
            if(archived!=null){ReturnToArchive();return;}
            pinned=null;
            var last=tape.Current;
            tape.Show(last,last.End);
            page=Page.Result;
            Capture(false);
            PresentLive();
        }
        private void Seek(float time)
        {
            if(time<from || time>to) { clip=false;from=0;to=point.End; }
            cursor=Mathf.Clamp(time,from,to);
            paused=true;
        }
        private void SeekMark(int direction) => Seek(point.NextMark(cursor,direction));
        private void ReviewInput(Keyboard k,Mouse m,float dt)
        {
            if(k.escapeKey.wasPressedThisFrame || k.vKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame || Hit(Back))
            { ReviewExit(); return; }
            if(k.hKey.wasPressedThisFrame || Hit(ToggleClip)){Watch(reviewIndex,!clip); return;}
            if(archived==null && (k.leftBracketKey.wasPressedThisFrame || Hit(Prior))){Watch(Mathf.Max(0,reviewIndex-1),clip);return;}
            if(archived==null && (k.rightBracketKey.wasPressedThisFrame || Hit(Later))){Watch(Mathf.Min(tape.history.Count-1,reviewIndex+1),clip);return;}
            if(k.tabKey.wasPressedThisFrame || Hit(SwitchLens)){lens=(lens+1)%ReviewCams.Length;InitLens();}
            if(k.gKey.wasPressedThisFrame) {lens=1;InitLens();}
            if(k.spaceKey.wasPressedThisFrame || Hit(Play))
            {
                if(cursor>=to) {cursor=from; paused=false;} else paused=!paused;
            }
            if(k.fKey.wasPressedThisFrame || Hit(Rate)) rate=rate>.9f ? .5f : rate>.37f ? .25f : 1;
            if(k.leftArrowKey.wasPressedThisFrame || k.rightArrowKey.wasPressedThisFrame)
            {
                Seek(point.StepTime(cursor,k.leftArrowKey.wasPressedThisFrame ? -1 : 1));
            }
            if(k.cKey.wasPressedThisFrame || Hit(Mark)) SeekMark(k.shiftKey.isPressed ? -1 : 1);
            int person=k.digit1Key.wasPressedThisFrame ? 0 : k.digit2Key.wasPressedThisFrame ? 1 :
                k.digit3Key.wasPressedThisFrame ? 2 : k.digit4Key.wasPressedThisFrame ? 3 : -1;
            if(person>=0){focus=person;if(lens!=4) lens=2;InitLens();}
            if(m!=null)
            {
                if(m.leftButton.isPressed && SeekBox.Contains(pointer))
                    Seek(Mathf.InverseLerp(SeekBox.x,SeekBox.xMax,pointer.x)*point.End);
                if(m.rightButton.isPressed && lens!=4)
                {
                    var v=m.delta.ReadValue();
                    freeYaw+=v.x*.17f;freePitch=Mathf.Clamp(freePitch-v.y*.17f,-85,87);
                }
                float wheel=m.scroll.ReadValue().y;
                if(wheel!=0)
                {
                    if(lens==1) freePos+=view.transform.forward*Mathf.Sign(wheel)*.35f;
                    else distance=Mathf.Clamp(distance*Mathf.Exp(-.14f*Mathf.Sign(wheel)),.55f,32);
                }
            }
            if(lens==1)
            {
                Vector2 move=Axes(k);
                var dir=view.transform.forward*move.y+view.transform.right*move.x+
                    Vector3.up*((k.eKey.isPressed ? 1 : 0)-(k.qKey.isPressed ? 1 : 0));
                freePos+=dir.normalized*(k.shiftKey.isPressed ? 12 : 4)*dt;
                freePos.y=Mathf.Clamp(freePos.y,.14f,24);
                freePos.x=Mathf.Clamp(freePos.x,-24,24);freePos.z=Mathf.Clamp(freePos.z,-24,24);
            }
            if(!paused && (cursor+=dt*rate)>=to) {cursor=to;paused=true;}
            RenderReview();
        }

        private static Vector2 Axes(Keyboard k) => new Vector2((k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0),
            (k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0));
        internal bool Update()
        {
            Keyboard k=Keyboard.current;
            Mouse m=Mouse.current;
            if(k==null) return false;
            float dt=pilot ? 1f/60 : Mathf.Min(.1f,Time.unscaledDeltaTime);
            pointer=m==null ? Vector2.negativeInfinity : (new Vector2(m.position.ReadValue().x,Screen.height-m.position.ReadValue().y)-Origin)/Scale;
            clicked=!ignore && m!=null && m.leftButton.wasPressedThisFrame;
            bool quiet=ignore; ignore=false;
            bool back=k.escapeKey.wasPressedThisFrame || k.mKey.wasPressedThisFrame;
            bool enter=k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame;
            if((Watching || page==Page.Result) && k.bKey.wasPressedThisFrame)
            {
                Feedback();
                return false;
            }
            if((Watching || page==Page.Result || page==Page.Lobby) && k.lKey.wasPressedThisFrame)
            {
                if(archived!=null) ReturnToArchive();
                else
                {
                    if(Watching) paused=true;
                    if(Coasting) {FinishTail();PresentLive();}
                    lab.Archive.Open(lab.Dialog.folder,true);
                    Capture(false);
                }
                return false;
            }
            if(Watching) {ReviewInput(k,m,dt);return false;}
            if(easy && (Playing || page==Page.Lobby || page==Page.Paused) &&
               (k.yKey.wasPressedThisFrame || !Playing && Hit(GuideButton))) lab.Guide.Toggle();
            if(page==Page.Lobby)
            {
                if(back || Hit(Home))return true;
                if(k.digit1Key.wasPressedThisFrame || Hit(Quick))quick=true;
                if(k.digit2Key.wasPressedThisFrame || Hit(Full))quick=false;
                if(k.qKey.wasPressedThisFrame || Hit(Mode))easy=!easy;
                if(k.rKey.wasPressedThisFrame || Hit(ServeSide))
                {
                    first=first==0 ? 2 : 0;
                    game.Begin(quick,easy,first);
                    ReadyRigs();PresentLive();
                }
                if(enter || Hit(Begin))Start();
                return false;
            }
            if(page==Page.Paused)
            {
                if(k.mKey.wasPressedThisFrame || Hit(Home))return true;
                if(k.rKey.wasPressedThisFrame || Hit(Setup))Lobby();
                else if(back || enter || Hit(Begin)) {page=resume;Capture(Playing);}
                return false;
            }
            if(back) {resume=page;page=Page.Paused;Capture(false);return false;}
            if(page==Page.Result)
            {
                if(k.vKey.wasPressedThisFrame || !Coasting && Hit(Review))Watch(tape.history.Count-1,false);
                else if(k.hKey.wasPressedThisFrame || !Coasting && Hit(Moment))Watch(tape.history.Count-1,true);
                else if(enter || !Coasting && Hit(Continue))
                {
                    if(score.MatchOver)Lobby();else Next();
                }
                else
                {
                    if(k.tabKey.wasPressedThisFrame){cam=(cam+1)%3;LiveView();}
                    if(Coasting)
                    {
                        accumulator+=dt;
                        while(accumulator>=BeachMatch.Dt && Coasting)
                        {
                            accumulator-=BeachMatch.Dt;
                            CoastStep(true);
                        }
                        PresentLive();
                    }
                }
                return false;
            }
            if(k.tabKey.wasPressedThisFrame) {cam=(cam+1)%3;LiveView();}
            if(k.fKey.wasPressedThisFrame)slow=slow==1 ? .35f : 1;
            if(k.uKey.wasPressedThisFrame)hide=!hide;
            if(k.tKey.wasPressedThisFrame && cam==0)game.SetManualView(!game.ManualView);
            pending.Move=Axes(k);pending.Sprint=k.shiftKey.isPressed;
            pending.JumpDown|=k.spaceKey.wasPressedThisFrame;
            pending.JumpUp|=k.spaceKey.wasReleasedThisFrame;
            if(m!=null)
            {
                // Locking the cursor can report a recentering delta. A
                // fresh button edge on this live frame is still intentional.
                var delta=m.delta.ReadValue();
                if(!quiet || delta.sqrMagnitude<96*96)pending.Mouse+=delta;
                pending.Pass|=m.leftButton.wasPressedThisFrame;
                pending.RightClick|=m.rightButton.wasPressedThisFrame;
                pending.Held=m.leftButton.isPressed;
            }
            accumulator+=dt*slow;
            while(accumulator>=BeachMatch.Dt && Playing)
            {
                accumulator-=BeachMatch.Dt;
                Step(pending);
                pending.Mouse=Vector2.zero;
                pending.JumpDown=pending.JumpUp=pending.Pass=pending.RightClick=false;
            }
            PresentLive();
            return false;
        }
    }
}
