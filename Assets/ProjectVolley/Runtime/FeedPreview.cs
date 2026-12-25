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
        internal bool Testing { get; private set; }
        private TrainingAudio sounds;
        private TrainingHud hud;
        private Font font;
        private Transform ball;
        private Material skin;
        private Texture2D panels;
        private bool automatic, slow, resumeFromModal, suppressMouse;
        private float pendingTime, kick, previousStep, autoPause;
        private MotionInput pending;
        private Quaternion look;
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
            CourtView.Create(transform, courtShader);
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 18);
            hud = new TrainingHud(font);
            Dialog = Testing ? new FeedbackDialog(PreviewSmokeTest.Scratch) : new FeedbackDialog();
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
            skin = new Material(courtShader);
            skin.SetTexture("_BaseMap", panels);
            skin.SetFloat("_Smoothness", 0.26f);
            obj.GetComponent<Renderer>().sharedMaterial = skin;
            view.nearClipPlane = 0.035f;
            if (!Testing) Capture(true);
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
            Capture(focused && !Dialog.IsOpen);
        }

        private void Restart(Drill drill, bool easy, bool reset = true)
        {
            pendingTime = kick = previousStep = 0;
            pending = default;
            Trial.Begin(drill, easy, 1.55f, reset);
            ball.rotation = Quaternion.Euler(13, 44, -33);
            Present(0, true);
        }

        internal void SwitchCamera()
        {
            Trial.CameraIndex = (cameraIndex + 1) % Cameras.Length;
            Trial.UpdateView();
            Present(0, true);
        }

        internal void OpenFeedback()
        {
            if (Dialog.IsOpen) return;
            var r = Trial.Report;
            var id = $"{session}-{r.drill}-{r.number:D4}";
            var summary = $"第 {r.number} 球  ·  {r.title}  /  {r.mode}  /  {r.result}  ·  {Cameras[cameraIndex]}";
            if (r.passed) summary += $"  ·  触球高度 {r.contactPoint.y:F2} m";
            Dialog.Open(id, summary, Trial.Snapshot(Cameras[cameraIndex], slow));
            resumeFromModal = true;
            pending = default;
            sounds.Silence();
            Capture(false);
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
            Keyboard k = Keyboard.current;
            Mouse m = Mouse.current;
            if (resumeFromModal)
            {
                resumeFromModal = false;
                Capture(true);
                if (Trial.Player.Charging && (k == null || !k.spaceKey.isPressed))
                    Trial.Player.CancelCharge();
                autoPause = Time.unscaledTime + 2f;
                return;
            }
            if (Gamepad.current?.rightTrigger.wasPressedThisFrame == true)
                Restart(Trial.Drill, Trial.Easy);
            if (k != null)
            {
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
                if (k.digit1Key.wasPressedThisFrame) Restart(Drill.Front, Trial.Easy);
                else if (k.digit2Key.wasPressedThisFrame) Restart(Drill.Short, Trial.Easy);
                else if (k.digit3Key.wasPressedThisFrame) Restart(Drill.Left, Trial.Easy);
                else if (k.digit4Key.wasPressedThisFrame) Restart(Drill.Right, Trial.Easy);
                else if (k.qKey.wasPressedThisFrame) Restart(Trial.Drill, !Trial.Easy);
                else if (k.rKey.wasPressedThisFrame) Restart(Trial.Drill, Trial.Easy);
                else if (k.eKey.wasPressedThisFrame) Restart(Trial.Drill, Trial.Easy, false);
                pending.Move = new Vector2((k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
                                          (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0));
                pending.Sprint = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                pending.JumpDown |= k.spaceKey.wasPressedThisFrame;
                pending.JumpUp |= k.spaceKey.wasReleasedThisFrame;
                if (Trial.Player.Charging && !k.spaceKey.isPressed && !pending.JumpUp)
                    Trial.Player.CancelCharge();
            }
            if (m != null && !suppressMouse)
            {
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    pending.Pass |= m.leftButton.wasPressedThisFrame;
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
                pending.JumpDown = pending.JumpUp = pending.Pass = false;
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
            var p = Trial.Player;
            float step = Mathf.Sin(p.Stride);
            if (!Testing)
            {
                if (Trial.DidPass) sounds.Pass();
                else if (Trial.DidDeflect || Trial.DidBounce) sounds.Floor();
                else if (Trial.DidNet) sounds.Net();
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
        }

        internal void Present(float dt, bool snap = false)
        {
            var p = Trial.Player;
            var b = Trial.Ball;
            ball.position = b.Position;
            var pos = p.Feet;
            kick = Mathf.MoveTowards(kick, 0, dt * 0.48f);
            if (cameraIndex == 0)
            {
                float bob = p.Grounded ? Mathf.Sin(2 * p.Stride) * Mathf.Min(0.021f, p.Speed * 0.004f) : 0;
                pos += p.Forward * (0.13f + p.Crouch * 0.04f - kick) +
                    Vector3.up * (athlete.height - 0.21f - p.Crouch * 0.32f + bob);
                var target = Quaternion.Euler(p.Pitch, p.Yaw, 0);
                // Face the ball during the approach. Never force a turn behind the player.
                Vector3 toBall = b.Position - pos;
                bool inFront = Vector3.Dot(p.Forward, toBall) > 0.08f;
                if (Trial.Tracking && inFront)
                {
                    float horizontal = new Vector2(toBall.x, toBall.z).magnitude;
                    float angle = -Mathf.Atan2(toBall.y, horizontal) * Mathf.Rad2Deg;
                    float x = Mathf.Clamp(angle * 0.86f + p.Receive * 13f, -52, 58);
                    float y = Mathf.Clamp(Vector3.SignedAngle(p.Forward,
                        new Vector3(toBall.x, 0, toBall.z), Vector3.up), -65f, 65f);
                    target = Quaternion.Euler(x, p.Yaw + y, 0);
                }
                // A small lift leaves the pass visible above the tape. Free look is
                // restored on contact, so the player can still turn immediately.
                else if (Trial.Report.passed && !Trial.Report.landed)
                {
                    float age = Mathf.Max(0, Trial.Clock - Trial.Report.contactTime);
                    float lift = Mathf.SmoothStep(0, 1, age / .22f) *
                                 Mathf.SmoothStep(1, 0, (age - .68f) / .65f);
                    target = Quaternion.Euler(p.Pitch - 19 * lift, p.Yaw, 0);
                }
                float weight = 1 - Mathf.Exp(-dt * (Trial.Tracking ? 24 : 13));
                look = snap ? target : Quaternion.Slerp(look, target, weight);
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
            else
            {
                view.transform.position = new Vector3(9.5f, 2.55f, -4.7f);
                view.transform.LookAt(new Vector3(0, 1.65f, -2.75f));
                view.fieldOfView = 46;
            }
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
            if (Dialog.IsOpen) Dialog.Draw(font);
            else if (Event.current.type == EventType.Repaint)
                hud.Draw(Trial, Cameras[cameraIndex], automatic, slow, Dialog.Notice);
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
