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
        private PlayerShowcase showcase;
        internal SkillProgress Progress { get; private set; }
        private bool browsing, attempted;
        private Transform ball;
        private Material skin;
        private Texture2D panels;
        private bool automatic, slow, resumeFromModal, suppressMouse;
        private float pendingTime, kick, previousStep, autoPause;
        private MotionInput pending;
        private Quaternion look;
        private TrialReport viewTrial;
        private bool wasTracking;
        private Vector2 releaseBias;
        private Vector2 followRate;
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
            ball.rotation = Quaternion.Euler(13, 44, -33);
            panels = MakePanels();
            skin = new Material(Resources.Load<Shader>("Volley/Ink"));
            skin.SetTexture("_BaseMap", panels);
            obj.GetComponent<Renderer>().sharedMaterial = skin;
            Replay = new ReplayPlayer(Trial.Body,ball,view,font,NetView);
            view.nearClipPlane = 0.035f;
            if (!Testing) OpenMenu(Progress.LastIndex);
            Trial.Report.round = Progress.Round;
            Present(0, true);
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
            Capture(focused && !Dialog.IsOpen && !browsing && !Archive.Visible && Replay?.Active != true && showcase?.Visible!=true);
        }

        private void Restart(Drill drill, bool easy, bool reset = true)
        {
            pendingTime = kick = previousStep = 0;
            pending = default;
            Trial.Begin(drill, easy, 1.55f, reset);
            Trial.Report.round = Progress.Round;
            if (refeed?.drill == Trial.Report.drill) Trial.UseRecordedFeed(refeed,reset);
            else refeed = null;
            attempted = false;
            replayHintUntil = 0;
            ball.rotation = Quaternion.Euler(13, 44, -33);
            Present(0, true);
        }

        internal void OpenMenu(int index)
        {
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
            Trial.UpdateView();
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
            resumeFromModal = true;
            pending = default;
            Capture(!browsing);
        }

        internal void PlaySaved(ArchiveMenu.Note note)
        {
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
            var id = Replay.ArchivedId ?? $"{session}-R{r.round:D2}-{r.drill}-{r.number:D4}";
            string data = reviewing ? Replay.Feedback() : Trial.Snapshot(Cameras[cameraIndex], slow);
            string viewName = reviewing ? $"回放 {Replay.Time:F3} s  ·  {Replay.Mode}" : Cameras[cameraIndex];
            var summary = $"第 {r.round} 轮  ·  {r.drill}  ·  第 {r.number} 球  ·  {r.title}  /  {r.mode}  /  {r.result}  ·  {viewName}";
            if (r.passed) summary += $"  ·  触球高度 {r.contactPoint.y:F2} m";
            Dialog.Open(id, summary, data, r.prompt,
                Replay.SaveTrack(id,Trial,athlete,Cameras[cameraIndex],slow));
            resumeFromModal = true;
            pending = default;
            sounds.Silence();
            Capture(false);
        }

        internal void PollJump(Keyboard keys, ref MotionInput target)
        {
            target.JumpDown |= keys.spaceKey.wasPressedThisFrame;
            target.JumpUp |= keys.spaceKey.wasReleasedThisFrame;
            if (!keys.spaceKey.isPressed && !target.JumpUp) Trial.ClearLostPress();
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
            if (k?.iKey.wasPressedThisFrame==true) { MenuChoice(SkillMenu.Inspect); return; }
            if (resumeFromModal)
            {
                resumeFromModal = false;
                Capture(true);
                if (k == null || !k.spaceKey.isPressed) Trial.ClearLostPress();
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
                pending.Move = new Vector2((k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
                                          (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0));
                pending.Sprint = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                PollJump(k,ref pending);
            }
            if (m != null && !suppressMouse)
            {
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    pending.Pass |= m.leftButton.wasPressedThisFrame;
                    pending.Held = m.leftButton.isPressed;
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

        internal void Step(MotionInput input)
        {
            Trial.Tick(input);
            if (!Testing && !attempted && (Trial.Report.contacted || Trial.Report.presses > 0))
            {
                Progress.Attempt(Trial.Drill);
                attempted = true;
            }
            var p = Trial.Player;
            float step = Mathf.Sin(p.Stride);
            if (!Testing)
            {
                if (Trial.DidPass) sounds.Pass();
                else if (Trial.DidDeflect || Trial.DidBounce) sounds.Floor();
                else if (Trial.DidNet) sounds.Net(Trial.Ball.Net.recent.speed);
                if (p.LandedSpeed > 1) sounds.Land();
                else if (p.Grounded && p.Speed > 0.5f && step * previousStep < 0) sounds.Footstep();
            }
            previousStep = step;
            if (Trial.DidPass) kick = 0.036f;
            Trial.DidPass = Trial.DidBounce = Trial.DidDeflect = Trial.DidNet = false;
            if (Trial.HasAppeared)
            {
                var omega = Trial.Ball.Spin;
                ball.Rotate(omega, omega.magnitude * Mathf.Rad2Deg * TrainingTrial.Dt, Space.World);
            }
            Replay.Capture(Trial,Cameras[cameraIndex],slow,input);
        }

        internal void Present(float dt, bool snap = false)
        {
            var p = Trial.Player;
            var b = Trial.Ball;
            NetView.Present(b.Net);
            ball.position = b.Position;
            var pos = p.Feet;
            kick = Mathf.MoveTowards(kick, 0, dt * 0.48f);
            if (cameraIndex == 0)
            {
                float bob = p.Grounded ? Mathf.Sin(2 * p.Stride) * Mathf.Min(0.021f, p.Speed * 0.004f) : 0;
                pos += p.Forward * (0.13f + p.Crouch * 0.04f - kick) +
                    Vector3.up * (athlete.height - 0.21f - p.Crouch * 0.32f + bob);
                pos = Trial.Eye(pos);
                if (viewTrial != Trial.Report)
                {
                    viewTrial = Trial.Report;
                    wasTracking = false;
                    releaseBias = Vector2.zero;
                    followRate = Vector2.zero;
                }
                // Face the ball during the approach. Never force a turn behind the player.
                Vector3 toBall = b.Position - pos;
                bool inFront = Vector3.Dot(p.Forward, toBall) > 0.08f;
                bool tracking = Trial.LockView && (inFront || Trial.IsNet || Trial.IsServe);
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
                    float horizontal = new Vector2(toBall.x, toBall.z).magnitude;
                    float angle = -Mathf.Atan2(toBall.y, horizontal) * Mathf.Rad2Deg;
                    float x = Mathf.Clamp(angle * .90f + p.Receive * 11f, -78, 61);
                    float y = Mathf.Clamp(Vector3.SignedAngle(p.Forward,
                        new Vector3(toBall.x, 0, toBall.z), Vector3.up), -65f, 65f);
                    if (Trial.IsSet) y = Trial.SetViewYaw(y);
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
                    float smooth = Trial.IsSet ? .104f : Trial.Report.passed ? .092f : .059f;
                    float pitch = Mathf.SmoothDampAngle(from.x,to.x,ref followRate.x,smooth,520,dt);
                    float yaw = Mathf.SmoothDampAngle(from.y,to.y,ref followRate.y,smooth,365,dt);
                    look = Quaternion.Euler(Mathf.Clamp(Mathf.DeltaAngle(0,pitch),-82,79),yaw,0);
                }
                else
                {
                    followRate = Vector2.zero;
                    look = snap ? target : Quaternion.Slerp(look,target,1-Mathf.Exp(-dt*13));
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

        private void OnGUI()
        {
            if (Trial == null) return;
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
                    hud.Draw(Trial, Cameras[cameraIndex], automatic, slow, notice,Replay);
                }
            }
        }

        private void OnDestroy()
        {
            if (!Testing) Capture(false);
            Dialog?.Dispose();
            sounds?.Dispose();
            if (skin != null) Destroy(skin);
            if (panels != null) Destroy(panels);
            if (font != null) Destroy(font);
        }
    }
}
