using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    // Training scene controller. Simulation only advances here; menus never consume a drill tick.
    public sealed class FeedPreview : MonoBehaviour
    {
        public AthleteProfile athlete;
        public Shader courtShader;
        public Camera view;
        internal TrainingTrial Trial { get; private set; }
        internal FeedbackDialog Dialog { get; private set; }
        internal ReplayPlayer Replay { get; private set; }
        internal WovenNet NetView { get; private set; }
        private float replayHintUntil;
        private TrialReport refeed;
        internal readonly ArchiveMenu Archive = new ArchiveMenu();
        internal bool Testing { get; private set; }
        private TrainingAudio sounds;
        private TrainingHud hud;
        private Font font;
        private SkillMenu menu;
        private ModeSelect modes;
        internal bool Selecting {get;private set;}
        internal bool Browsing => browsing;
        internal bool InBeach => !Selecting && sand?.Visible==true;
        internal int MenuFrame => sand?.DemoStep ?? 0;
        internal int MenuHits => sand?.DemoHits ?? 0;
        internal void AdvanceMenu(float elapsed)
        {
            if(Selecting)sand.ShowDemo(elapsed);
        }

        internal void ShowModes(bool beach=false)
        {
            if(sand?.Visible==true) sand.Close();
            browsing=false;
            pending=default;
            sounds.Silence();
            Guide.Hide();
            modes??=new ModeSelect(font);
            modes.Open(beach);
            sand??=new BeachCourt(this,font,ball,sounds);
            sand.OpenDemo();
            Selecting=true;
            Capture(false);
        }

        internal void TickModes()
        {
            var choice=modes.Tick();
            if(choice==ModeSelect.Choice.None)
            {
                AdvanceMenu(Time.unscaledDeltaTime);
                return;
            }
            switch(choice)
            {
                case ModeSelect.Choice.Training:
                    OpenMenu(Progress.LastIndex);
                    menu.FromModes=true;
                    break;
                case ModeSelect.Choice.Beach:
                    OpenBeach();
                    break;
                case ModeSelect.Choice.Quit:
                    if(!Application.isEditor && !Testing)Application.Quit();
                    break;
            }
        }
        private PlayerShowcase showcase;
        private BeachCourt sand;
        internal FlightGuide Guide {get; private set;}
        private void LeaveModes()
        {
            if(!Selecting)return;
            sand.Close();
            Selecting=false;
            Present(0,true);
        }

        internal BeachCourt OpenBeach()
        {
            LeaveModes();
            pending=default;
            Guide.Hide();
            browsing=false;
            sounds.Silence();
            sand ??= new BeachCourt(this,font,ball,sounds);
            sand.Open();
            return sand;
        }
        internal SkillProgress Progress { get; private set; }
        private bool browsing, attempted;
        private Transform ball;
        private Material skin;
        private Texture2D panels;
        private bool automatic, slow, resumeFromModal, suppressMouse;
        private float pendingTime, previousStep, autoPause;
        private MotionInput pending;
        private Quaternion look;
        private TrialReport viewTrial;
        private bool wasTracking;
        private Vector2 releaseBias;
        private Vector2 followRate;
        private float eyeLean;
        private static readonly string[] Cameras = { "第一人称", "背后跟随", "侧面观察" };
        private readonly string session = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        internal float Speed => slow ? 0.25f : 1;
        private int cameraIndex => Trial.CameraIndex;

        private void Awake()
        {
            Testing = Array.IndexOf(Environment.GetCommandLineArgs(), "-volleyCheck") >= 0;
            if (Testing)
            {
                Application.runInBackground = true;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 144;
            var gym=Resources.Load<Shader>("Volley/Gym");
            CourtView.Create(transform, gym);
            NetView=new WovenNet(transform,gym);
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 18);
            Guide = new FlightGuide(Testing);
            hud = new TrainingHud(font);
            Progress = new SkillProgress(Testing ? PreviewSmokeTest.Scratch : ReleaseInfo.Root);
            menu = new SkillMenu(font);
            Dialog = Testing ? new FeedbackDialog(System.IO.Path.Combine(PreviewSmokeTest.Scratch,"Feedback")) : new FeedbackDialog();
            Trial = new TrainingTrial(athlete, new AthleteView(transform, courtShader));
            sounds = new TrainingAudio(gameObject);
            var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            obj.name = "Training ball";
            obj.GetComponent<Collider>().enabled = false;
            ball = obj.transform;
            ball.SetParent(transform, false);
            ball.localScale = Vector3.one * (2 * VolleyBall.Radius);
            ball.rotation = Trial.Ball.Rotation;
            panels = MakePanels();
            skin = new Material(Resources.Load<Shader>("Volley/Ink"));
            skin.SetTexture("_BaseMap", panels);
            obj.GetComponent<Renderer>().sharedMaterial = skin;
            Replay = new ReplayPlayer(Trial.Body,ball,view,font,NetView);
            view.nearClipPlane = 0.035f;
            Trial.Report.round = Progress.Round;
            Present(0, true);
            if (!Testing) ShowModes();
        }

        private void Capture(bool capture)
        {
            if (Testing) return;
            Cursor.lockState = capture ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !capture;
            suppressMouse = true;
        }

        private void OnApplicationFocus(bool focused)
        {
            pending = default;
            if (Trial == null || Testing) return;
            if (Selecting){modes.Cancel();Capture(false);return;}
            if (sand?.Visible==true) {sand.Refocus(focused);return;}
            Capture(focused && !Dialog.IsOpen && !browsing && !Archive.Visible && Replay?.Active != true && showcase?.Visible!=true);
        }

        private void Restart(Drill drill, bool easy, bool reset = true)
        {
            Replay.FinishCurrent(Trial,Cameras[cameraIndex],slow);
            pendingTime = previousStep = 0;
            pending = default;
            // An in-place restart also discards the preceding attack's plant.
            if (!reset) Trial.Player.CancelCharge();
            Trial.Begin(drill, easy, 1.55f, reset);
            Trial.Report.round = Progress.Round;
            if (refeed?.drill == Trial.Report.drill) Trial.UseRecordedFeed(refeed,reset);
            else refeed = null;
            attempted = false;
            replayHintUntil = 0;
            ball.rotation = Trial.Ball.Rotation;
            Present(0, true);
        }

        internal void OpenMenu(int index)
        {
            LeaveModes();
            menu.FromModes=false;
            browsing = true;
            Progress.Reload();
            menu.Open(index);
            pending = default;
            hud.Help = false;
            sounds.Silence();
            Capture(false);
        }

        internal void MenuChoice(int command)
        {
            if (command==SkillMenu.Home) {ShowModes();return;}
            if (command==SkillMenu.Sand) {OpenBeach();return;}
            if (command == SkillMenu.Inspect)
            {
                showcase ??= new PlayerShowcase(this,ball,font);
                showcase.Open();
                Capture(false);
                return;
            }
            if (command == -1) return;
            if (command == -3)
            {
                if (Progress.StartRound()) Restart(Trial.Drill,Trial.Easy);
                return;
            }
            if (command >= 0)
            {
                var item = SkillCatalog.All[command];
                if (!item.Playable) return;
                refeed = null;
                Restart(item.Task,Trial.Easy);
            }
            browsing = false;
            resumeFromModal = true;
        }

        internal void TickMenu() => MenuChoice(menu.Tick(Progress,Testing));

        internal PlayerShowcase Showcase => showcase;

        private void Adjacent(int direction)
        {
            var index = SkillCatalog.Next(SkillCatalog.Index(Trial.Drill),direction);
            Restart(SkillCatalog.All[index].Task,Trial.Easy);
        }

        private int CourtTarget()
        {
            var ray = view.ViewportPointToRay(new Vector3(.5f,.5f,0));
            if (!new Plane(Vector3.up,Vector3.zero).Raycast(ray,out float t)) return 0;
            Vector3 pt = ray.GetPoint(t);
            if (Mathf.Abs(pt.x)>4.5f || Mathf.Abs(pt.z)>9) return 0;
            if (pt.z > 0) return 7;
            return pt.z < -3 ? (pt.x > 1.5f ? 1 : 6) : (pt.x < -1.5f ? 4 : pt.x > 1.5f ? 2 : 3);
        }

        internal void SwitchCamera()
        {
            Trial.CameraIndex = (cameraIndex + 1) % Cameras.Length;
            // The current ball has already advanced past the pose sample.
            // Switching lenses must not run head/hand tracking a second time.
            Trial.Body.SetFirstPerson(Trial.CameraIndex == 0);
            Present(0, true);
        }

        internal bool StartReplay()
        {
            if (!Replay.Open(Trial,Cameras[cameraIndex],slow))
            {
                replayHintUntil = Time.unscaledTime + 1.8f;
                return false;
            }
            hud.Help = false;
            pending = default;
            sounds.Silence();
            Capture(false);
            return true;
        }

        internal void StopReplay()
        {
            Replay.Close();
            NetView.Present(Trial.Ball.Net);
            pending = default;
            resumeFromModal = true;
            Capture(!Archive.Visible);
        }

        internal void CloseArchive()
        {
            Archive.Close();
            if(sand?.Visible==true) return;
            resumeFromModal = true;
            pending = default;
            Capture(!browsing);
        }

        internal void RestoreIndoor() => Present(0,true);
        internal void PlaySaved(ArchiveMenu.Note note)
        {
            if(note.Beach)
            {
                sand ??= new BeachCourt(this,font,ball,sounds);
                sand.OpenSaved(note);
                return;
            }
            var take = Replay.Read(note.path,note.trialId);
            Replay.OpenArchive(take);
            if (note.view != null && note.view.frameIndex == take.Bookmark)
                Replay.RestoreView(note.view);
            resumeFromModal = true;
            Capture(false);
        }

        internal bool Retry(TrialReport source)
        {
            var item = Array.Find(SkillCatalog.All, x => x.Playable && x.Id == source.drill);
            if (item == null) return false;
            refeed = source;
            Restart(item.Task, source.mode != "Pro");
            browsing = false;
            CloseArchive();
            return true;
        }

        internal void OpenFeedback()
        {
            if (Dialog.IsOpen) return;
            bool reviewing = Replay.Active;
            var r = reviewing ? Replay.Report : Trial.Report;
            string Id(TrialReport sample) => $"{session}-R{sample.round:D2}-{sample.drill}-{sample.number:D4}";
            var id = Replay.ArchivedId ?? Id(r);
            string data = reviewing ? Replay.Feedback() : Trial.Snapshot(Cameras[cameraIndex], slow);
            string viewName = reviewing ? $"回放 {Replay.Time:F3} s  ·  {Replay.Mode}" : Cameras[cameraIndex];
            var summary = $"第 {r.round} 轮  ·  {r.drill}  ·  第 {r.number} 球  ·  {r.title}  /  {r.mode}  /  {r.result}  ·  {viewName}";
            if (r.passed) summary += $"  ·  触球高度 {r.contactPoint.y:F2} m";
            var title=reviewing ? $"回放第 {r.number} 球" : $"当前第 {r.number} 球";
            if (!reviewing && Trial.WaitingServe) title+="（未抛球）";
            // SaveTrack establishes the current recording even if feedback
            // opened before the first physics step of a restarted serve.
            var live=new FeedbackDialog.Target(id,title,summary,data,r.prompt,
                Replay.SaveTrack(id,Trial,athlete,Cameras[cameraIndex],slow));
            var prior=Replay.PreviousFor(r);
            FeedbackDialog.Target last=default;
            if (prior!=null)
            {
                string oldId=Id(prior);
                var info=$"第 {prior.round} 轮  ·  {prior.drill}  ·  第 {prior.number} 球  ·  {prior.title}  /  {prior.mode}  /  {prior.result}  ·  {prior.view}";
                if (prior.passed) info+=$"  ·  触球高度 {prior.contactPoint.y:F2} m";
                last=new FeedbackDialog.Target(oldId,$"上一球（第 {prior.number} 球）",
                    info,JsonUtility.ToJson(prior),prior.prompt,
                    Replay.SaveTrack(oldId,Trial,athlete,Cameras[cameraIndex],slow,true));
            }
            Dialog.Open(live,last);
            resumeFromModal = true;
            pending = default;
            sounds.Silence();
            Capture(false);
        }

        internal static void PollMotion(Keyboard k, Mouse m, ref MotionInput target)
        {
            if (k != null)
            {
                target.Move = new Vector2((k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
                                          (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0));
                target.Sprint = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                // A press queues one tap for the next simulation tick. The paired
                // flags keep the motor and recorded input format independent of key-up.
                if (k.spaceKey.wasPressedThisFrame) target.JumpDown = target.JumpUp = true;
            }
            if (m == null) return;
            target.Pass |= m.leftButton.wasPressedThisFrame;
            target.Held = m.leftButton.isPressed;
        }

        private void Update()
        {
            if (Testing) return;
            if (Dialog.IsOpen)
            {
                Dialog.Tick();
                return;
            }
            if (!Application.isFocused) return;
            if(Selecting){TickModes();return;}
            if(sand?.Visible==true)
            {
                if(Archive.Visible && !sand.InArchive){Archive.Tick(this);return;}
                if(sand.Update())ShowModes(true);
                return;
            }
            if (showcase?.Visible==true)
            {
                if (showcase.ExitRequested())
                {
                    showcase.Close(Trial.Ball.Net);
                    resumeFromModal=!browsing;
                    Capture(!browsing);
                }
                return;
            }
            Keyboard k = Keyboard.current;
            Mouse m = Mouse.current;
            if (Replay.Active)
            {
                if (resumeFromModal) { resumeFromModal = false; return; }
                if (k != null && (k.escapeKey.wasPressedThisFrame || k.vKey.wasPressedThisFrame))
                    StopReplay();
                else if (k?.lKey.wasPressedThisFrame == true)
                {
                    StopReplay();
                    Archive.Open(Dialog.folder);
                    Capture(false);
                }
                else if (k != null && k.bKey.wasPressedThisFrame) OpenFeedback();
                else Replay.Update(Time.unscaledDeltaTime);
                return;
            }
            if (Archive.Visible) { Archive.Tick(this); return; }
            if (k?.lKey.wasPressedThisFrame == true)
            {
                Archive.Open(Dialog.folder);
                pending = default;
                sounds.Silence();
                Capture(false);
                return;
            }
            if (browsing) { TickMenu(); return; }
            if (k?.homeKey.wasPressedThisFrame==true) {ShowModes();return;}
            if (k?.f2Key.wasPressedThisFrame==true){OpenBeach();return;}
            if (k?.iKey.wasPressedThisFrame==true) { MenuChoice(SkillMenu.Inspect); return; }
            if (resumeFromModal)
            {
                resumeFromModal = false;
                Capture(true);
                autoPause = Time.unscaledTime + 2f;
                return;
            }
            if (k != null && k.vKey.wasPressedThisFrame) { StartReplay(); return; }
            if (Gamepad.current?.rightTrigger.wasPressedThisFrame == true)
                Restart(Trial.Drill, Trial.Easy);
            if (k != null)
            {
                if (k.mKey.wasPressedThisFrame) { OpenMenu(SkillCatalog.Index(Trial.Drill)); return; }
                if (k.bKey.wasPressedThisFrame) { OpenFeedback(); return; }
                if (k.escapeKey.wasPressedThisFrame)
                {
                    if (!Application.isEditor) Application.Quit();
                    else Capture(false);
                    return;
                }
                if (k.tabKey.wasPressedThisFrame) SwitchCamera();
                if (k.fKey.wasPressedThisFrame) slow = !slow;
                if (k.gKey.wasPressedThisFrame) automatic = !automatic;
                if (Trial.Easy && k.yKey.wasPressedThisFrame) Guide.Toggle();
                if (k.hKey.wasPressedThisFrame) hud.Help = !hud.Help;
                if (k.nKey.wasPressedThisFrame) { Adjacent(1); return; }
                if (k.pKey.wasPressedThisFrame) { Adjacent(-1); return; }
                int digit = k.digit1Key.wasPressedThisFrame ? 1 : k.digit2Key.wasPressedThisFrame ? 2 :
                    k.digit3Key.wasPressedThisFrame ? 3 : k.digit4Key.wasPressedThisFrame ? 4 :
                    k.digit6Key.wasPressedThisFrame ? 6 : k.digit7Key.wasPressedThisFrame ? 7 : 0;
                if (digit > 0 && Trial.IsSet) pending.SetTarget = digit;
                else if (digit > 0 && digit <= 4) Restart((Drill)(digit-1),Trial.Easy);
                else if (k.qKey.wasPressedThisFrame) Restart(Trial.Drill, !Trial.Easy);
                else if (k.rKey.wasPressedThisFrame) Restart(Trial.Drill, Trial.Easy);
                else if (k.eKey.wasPressedThisFrame) Restart(Trial.Drill, Trial.Easy, false);
            }
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            PollMotion(k,locked && !suppressMouse ? m : null,ref pending);
            if (m != null && !suppressMouse)
            {
                if (locked)
                {
                    if (m.rightButton.wasPressedThisFrame)
                    {
                        if (Trial.IsSet && !Trial.SetterLocked) pending.SetTarget = CourtTarget();
                        else pending.RightClick = true;
                    }
                    float wheel = m.scroll.ReadValue().y;
                    if (wheel != 0)
                    {
                        int step = wheel < 0 ? 1 : -1;
                        if (Trial.WaitingServe)
                        {
                            int slot = ((int)Trial.Drill - (int)Drill.UnderServe + step + 5) % 5;
                            Restart((Drill)((int)Drill.UnderServe+slot),Trial.Easy);
                        }
                        else if (Trial.IsSet) pending.Wheel = step;
                    }
                    pending.Mouse += m.delta.ReadValue();
                }
                else if (m.leftButton.wasPressedThisFrame) Capture(true);
            }
            suppressMouse = false;
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.12f) * Speed;
            pendingTime += dt;
            while (pendingTime >= TrainingTrial.Dt)
            {
                Step(pending);
                pending.JumpDown = pending.JumpUp = pending.Pass = pending.RightClick = false;
                pending.SetTarget = pending.Wheel = 0;
                pending.Mouse = Vector2.zero;
                pendingTime -= TrainingTrial.Dt;
            }
            Present(dt);
            if (automatic && Trial.RepeatDue && Time.unscaledTime > autoPause)
                Restart(Trial.Drill, Trial.Easy);
        }

        // The offline camera review runs the same per-tick visual feedback
        // as a played ball. Do not inherit a kick or spin from the last cut.
        internal void PrepareFilming()
        {
            ball.rotation=Trial.Ball.Rotation;
            Present(0,true);
        }

        internal void ContactSound(bool audible) => sounds.PlayContact(Trial,audible);

        internal void Step(MotionInput input)
        {
            var report = Trial.Report;
            int touches = report.rebounds?.Length ?? 0;
            int loose = report.afterLandingRebounds?.Length ?? 0;
            Trial.Tick(input);
            if (!Testing && !attempted && (Trial.Report.contacted || Trial.Report.presses > 0))
            {
                Progress.Attempt(Trial.Drill);
                attempted = true;
            }
            var p = Trial.Player;
            float step = Mathf.Sin(p.Stride);
            if (Trial.DidPass) ContactSound(!Testing);
            if (!Testing)
            {
                if (!Trial.DidPass && Trial.DidDeflect) sounds.Deflect(report.rebounds, touches);
                // The first bounce can share a step with a shoe brush on
                // either side of it. Keep the contacts in physical order.
                if (Trial.DidBounce) sounds.Floor();
                if (Trial.DidDeflect) sounds.Deflect(report.afterLandingRebounds, loose);
                if (Trial.DidNet) sounds.Net(Trial.Ball.Net.recent.speed);
                if (p.LandedSpeed > 1) sounds.Land();
                else if (Trial.GaitOwnsFeet ? Trial.GaitFootfall :
                    p.Grounded && p.Speed > .5f && step * previousStep < 0) sounds.Footstep();
            }
            previousStep = step;
            Trial.DidPass = Trial.DidBounce = Trial.DidDeflect = Trial.DidNet = false;
            ball.rotation=Trial.Ball.Rotation;
            input.Guide=Guide.State;
            Replay.Capture(Trial,Cameras[cameraIndex],slow,input);
        }

        internal void Present(float dt, bool snap = false)
        {
            var p = Trial.Player;
            var b = Trial.Ball;
            NetView.Present(b.Net);
            ball.position = b.Position;
            var pos = p.Feet;
            if (cameraIndex == 0)
            {
                // Small, impulse-dependent camera response. The visual
                // displacement is a function of simulation time so slow
                // motion and very fast display rates preserve the arc.
                var r=Trial.Report;
                float age=Trial.Clock-r.contactTime+r.contactTailSeconds;
                float impact=r.passed ? Mathf.InverseLerp(5,30,(r.outgoing-r.incoming).magnitude) : 0;
                float kick=.013f*impact*Mathf.SmoothStep(0,1,age/.043f)*
                    Mathf.SmoothStep(1,0,(age-.043f)/.104f);
                // Trial.Eye follows the posed head during a stride. An extra
                // sine wave drifted out of phase on backpedals and cuts, and
                // changed amplitude when targeting switched on or off.
                pos += p.Forward * (0.13f + p.Crouch * 0.04f - kick) +
                    Vector3.up * (athlete.height - 0.21f - p.Crouch * 0.32f);
                pos = Trial.Eye(pos);
                if (viewTrial != Trial.Report)
                {
                    viewTrial = Trial.Report;
                    wasTracking = false;
                    releaseBias = Vector2.zero;
                    followRate = Vector2.zero;
                    eyeLean = 0;
                }
                // Face the ball during the approach. Never force a turn behind the player.
                Vector3 toBall = b.Position - pos;
                bool inFront = Vector3.Dot(p.Forward, toBall) > 0.08f;
                // In a tape drill the ball is fed from behind. Look up
                // towards the tape before it enters the field of view,
                // never spin around towards the feeder.
                float lead=Trial.NetTest && b.NetHits==0 ?
                    Mathf.InverseLerp(1.47f,.21f,Vector3.Dot(p.Forward,toBall)) : 0;
                bool feedsOverhead=lead>0 && Vector3.Dot(b.Velocity,p.Forward)>1 &&
                    Vector3.Dot(p.Forward,toBall+.192f*b.Velocity)>0;
                bool tracking = Trial.SaveView || Trial.LockView && (inFront || feedsOverhead || Trial.IsNet || Trial.IsServe);
                if (wasTracking && !tracking)
                {
                    // Keep the rendered direction at unlock without rotating the
                    // motor or changing the next contact at different frame rates.
                    var angles = look.eulerAngles;
                    releaseBias = new Vector2(Mathf.DeltaAngle(p.Pitch,angles.x),Mathf.DeltaAngle(p.Yaw,angles.y));
                }
                wasTracking = tracking;
                var target = Quaternion.Euler(Mathf.Clamp(p.Pitch+releaseBias.x,-82,79),p.Yaw+releaseBias.y,0);
                if (tracking)
                {
                    if (feedsOverhead) toBall+=lead*.163f*b.Velocity;
                    float horizontal = new Vector2(toBall.x, toBall.z).magnitude;
                    float angle = -Mathf.Atan2(toBall.y, horizontal) * Mathf.Rad2Deg;
                    float x = Mathf.Clamp(angle * .90f + p.Receive * 11f, -78, 61);
                    float y = Mathf.Clamp(Vector3.SignedAngle(p.Forward,
                        new Vector3(toBall.x, 0, toBall.z), Vector3.up), -65f, 65f);
                    if (Trial.IsSet) y = Trial.SetViewYaw(y);
                    if (Trial.SaveView) Trial.FrameSave(ref x,ref y);
                    else x=Trial.FrameTouch(x);
                    // A platform pass reverses the ball's vertical motion
                    // while the eyes are still following it down. Ease away
                    // from the receive pose and lead the rising ball briefly.
                    // Keep the existing unlock point, yaw and angular damping.
                    if (r.passed && r.action=="双臂垫球")
                    {
                        float lift=Mathf.SmoothStep(1,0,(age-.125f)/.165f);
                        var sight=toBall+VolleyBall.FeedTravel(b.Velocity,.080f*lift,true);
                        float range=new Vector2(sight.x,sight.z).magnitude;
                        float up=-Mathf.Atan2(sight.y,range)*Mathf.Rad2Deg*(.90f+.05f*lift);
                        x=Mathf.Lerp(x,Mathf.Clamp(up,-78,61),Mathf.SmoothStep(0,1,age/.025f));
                    }
                    // Looking up under the toss makes its projected azimuth
                    // ambiguous. Keep the service lane until the ball departs.
                    if (Trial.IsServe && !Trial.Report.contacted)
                        y = Mathf.DeltaAngle(p.Yaw, Trial.Report.initialYaw);
                    var tracked = Quaternion.Euler(x, p.Yaw + y, 0);
                    target = Trial.IsSet ? Quaternion.Slerp(target,tracked,Trial.SetViewBlend) : tracked;
                }
                if (tracking && !snap && dt>0)
                {
                    // Carry angular velocity across contact. Pitch and yaw
                    // settle independently so looking up never rolls the horizon.
                    var from = look.eulerAngles;
                    var to = target.eulerAngles;
                    float smooth = Trial.IsSet ? .104f : Trial.SaveView ? .052f : Trial.Report.passed ? .092f :
                        feedsOverhead ? .096f : .059f;
                    bool rising=Trial.IsAttack && !Trial.Report.contacted;
                    float pitch = Mathf.SmoothDampAngle(from.x,to.x,ref followRate.x,smooth,feedsOverhead ? 286 : rising ? 431 : 520,dt);
                    float yaw = Mathf.SmoothDampAngle(from.y,to.y,ref followRate.y,smooth,feedsOverhead ? 185 : rising ? 291 : 365,dt);
                    look = Quaternion.Euler(Mathf.Clamp(Mathf.DeltaAngle(0,pitch),-82,79),yaw,0);
                }
                else
                {
                    followRate = Vector2.zero;
                    look = snap ? target : Quaternion.Slerp(look,target,1-Mathf.Exp(-dt*13));
                }
                // Lowering the gaze pivots the eyes forward over the chest.
                // The normal stabilised position can end up behind the neck
                // when the runner leans into a stride. Ease back to that
                // position during a lock without changing the control axes.
                float down = Mathf.DeltaAngle(0,look.eulerAngles.x);
                // An automatic downward glance can persist at unlock. Wait
                // for manual pitch as well before shifting the viewpoint.
                float lean = tracking ? 0 : Mathf.Min(Mathf.InverseLerp(9,31,p.Pitch),
                    Mathf.InverseLerp(9,58,down));
                // On lock, return no faster than the gaze can clear the
                // shoulders during a sprint from a fully downward glance.
                eyeLean = snap ? lean : Mathf.MoveTowards(eyeLean,lean,(tracking ? 5 : 7)*dt);
                if (eyeLean>0)
                {
                    var ahead = Vector3.ProjectOnPlane(look*Vector3.forward,Vector3.up).normalized;
                    var eyes = Trial.Body.HeadPoint + ahead*.135f - Vector3.up*.06f;
                    pos = Vector3.Lerp(pos,eyes,Mathf.SmoothStep(0,1,eyeLean));
                }
                view.fieldOfView = 76;
                view.transform.SetPositionAndRotation(pos, look);
            }
            else if (cameraIndex == 1)
            {
                view.fieldOfView = 63;
                Vector3 eye = pos - p.Forward * 2.95f + p.Right * 1.65f +
                              Vector3.up * (2.46f - pos.y * 0.55f);
                eye.x = Mathf.Clamp(eye.x, -11f, 11f);
                eye.z = Mathf.Clamp(eye.z, -15.45f, 14f);
                view.transform.position = eye;
                view.transform.LookAt(pos + p.Forward * 1.25f + Vector3.up * 1.33f);
            }
            else if (Trial.NetTest)
            {
                view.fieldOfView = 51;
                view.transform.position = new Vector3(4.3f,2.05f,-2.55f);
                view.transform.LookAt(new Vector3(0,1.6f,-.52f));
            }
            else
            {
                view.transform.position = new Vector3(9.5f, 2.55f, Trial.IsServe ? -8.3f : -4.7f);
                view.transform.LookAt(new Vector3(0, 1.65f, Trial.IsServe ? -7.05f : -2.75f));
                view.fieldOfView = 46;
            }
            if (!Testing) Guide.Show(b,Trial,false);
            Replay.CaptureView(Trial);
        }

        private static Texture2D MakePanels()
        {
            const int w = 256, h = 128;
            var map = new Texture2D(w, h, TextureFormat.RGBA32, true);
            var pixels = new Color32[w * h];
            Color32[] palette = {new Color32(255,203,35,255), new Color32(25,70,171,255),
                                 new Color32(255,251,237,255)};
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = (y + 0.5f) / h, u = (x + 0.5f) / w;
                float panel = 6f * u + 0.84f * Mathf.Sin(v * Mathf.PI);
                pixels[y * w + x] = panel % 1f < 0.025f
                    ? new Color32(19,53,97,255) : palette[Mathf.FloorToInt(panel) % palette.Length];
            }
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        private void LateUpdate()
        {
            if (Guide==null) return;
            if (Dialog.IsOpen || Archive.Visible || browsing || Replay.Active || showcase?.Visible==true ||
                sand?.Visible==true && !sand.Playing) Guide.Hide();
        }

        private void OnGUI()
        {
            if (Trial == null) return;
            if (Selecting){modes.Draw(sand.DemoFade);return;}
            if (sand?.Visible==true)
            {
                if(Dialog.IsOpen) Dialog.Draw(font);
                else if(Event.current.type==EventType.Repaint)
                {
                    if(Archive.Visible && !sand.InArchive) Archive.Draw(font);
                    else sand.Draw();
                }
                return;
            }
            if (showcase?.Visible == true)
            {
                if (Event.current.type == EventType.Repaint) showcase.Draw();
                return;
            }
            if (Archive.Visible && !Replay.Active)
            {
                if (Event.current.type == EventType.Repaint) Archive.Draw(font);
                return;
            }
            if (browsing && !Replay.Active)
            {
                if (Event.current.type == EventType.Repaint) menu.Draw(Progress);
                return;
            }
            if (Dialog.IsOpen) Dialog.Draw(font);
            else if (Event.current.type == EventType.Repaint)
            {
                if (Replay.Active) Replay.Draw(Dialog.Notice);
                else
                {
                    var notice = !Replay.Available && Time.unscaledTime < replayHintUntil
                        ? "触球或落地后按 V 查看回放" : Dialog.Notice;
                    hud.Draw(Trial, Cameras[cameraIndex], automatic, slow, notice,Replay,Guide);
                }
            }
        }

        private void OnDestroy()
        {
            if (!Testing) Capture(false);
            modes?.Dispose();
            Guide?.Dispose();
            sand?.Dispose();
            Dialog?.Dispose();
            sounds?.Dispose();
            if (skin != null) Destroy(skin);
            if (panels != null) Destroy(panels);
            if (font != null) Destroy(font);
        }
    }
}
