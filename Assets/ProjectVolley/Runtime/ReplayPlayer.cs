using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace ProjectVolley
{
    // Read-only view of a trial. Playback never calls TrainingTrial.Tick or moves
    // its colliders. The copied mesh renderers share the original meshes and materials.
    internal sealed class ReplayPlayer
    {
        private readonly Transform originalBall, replayBall;
        private readonly Transform[] original, ghost;
        private readonly SkinnedMeshRenderer ghostHead;
        private readonly ReplayCamera rig;
        private readonly Camera camera;
        private readonly ReplayHud hud;
        private readonly WovenNet net;
        private ReplayTake recording, previous, watching;
        private Vector3 returnPosition;
        private Quaternion returnRotation;
        private float returnFov, returnNear, cursor, repeat;
        private bool clean;
        private int rate = 1;
        private static readonly float[] Rates = { 1f, .5f, .25f, .125f };
        private ReplayTake.Frame frame;
        private ReplayTake Latest => recording.Available ? recording : previous.Available ? previous : null;

        internal bool Active => watching != null;
        internal TrialReport PreviousFor(TrialReport current)
        {
            var r=previous.Report;
            if (Active || !previous.Available || r==null || r.drill!=current.drill ||
                r.round!=current.round || r.buildId!=current.buildId || r.number==current.number) return null;
            return r;
        }

        internal void FinishCurrent(TrainingTrial trial,string view,bool slow)
        {
            if (!Active && !recording.Finished) recording.UpdateSummary(trial,view,slow);
        }
        internal bool Available => Latest != null;
        internal bool IsCurrent(TrialReport r) => Latest?.Source == r;
        internal TrialReport Report => watching.Report;
        public bool Playing { get; private set; }
        public float Speed => Rates[rate];
        public float Duration => (watching.Count-1) * TrainingTrial.Dt;
        public float Time => cursor * TrainingTrial.Dt;
        private static float Stamp(int tick) => tick < 0 ? -1 : tick * TrainingTrial.Dt;
        public float Launch => Stamp(watching.Launch);
        public float Contact => watching.Contact<0 ? -1 : watching.ContactCursor*TrainingTrial.Dt;
        private int SampleIndex => cursor==watching.ContactCursor ? watching.Contact : Mathf.RoundToInt(cursor);
        public float Landing => Stamp(watching.Landing);
        public float FirstNet => Stamp(watching.FirstNet);
        public float Height => frame.ball.y;
        public float BallSpeed => frame.velocity.magnitude;
        public string Mode => rig.Mode;
        public string Title => (ArchivedId == null ? "" : "存档 · ") + $"第 {Report.round} 轮  /  第 {Report.number} 球   ·   {Report.title}";
        public string Result => Report.result;
        internal Vector3 DisplayBall => replayBall.position;
        internal Quaternion DisplayRotation => replayBall.rotation;
        internal Transform DisplayBody => ghost[0];

        private void ShowFrame()
        {
            frame=watching.Display(cursor,ghost,replayBall);
            AthleteView.SetBlink(ghostHead,frame.blink);
            net.Present(frame.net);
        }

        // Cache the same depth-first order on both rigs once. Hands have three
        // nested joints per finger, including nodes hidden by the current view.
        private static Transform[] Parts(Transform root) => root.GetComponentsInChildren<Transform>(true);

        public ReplayPlayer(AthleteView athlete, Transform ball, Camera view, Font font, WovenNet cloth)
        {
            net = cloth;
            originalBall = ball;
            original = Parts(athlete.Root);
            recording = new ReplayTake(original.Length);
            previous = new ReplayTake(original.Length);
            var root = UnityEngine.Object.Instantiate(athlete.Root, athlete.Root.parent, false);
            ghost = Parts(root);
            ghostHead=root.Find("Head").GetComponent<SkinnedMeshRenderer>();
            ghostHead.shadowCastingMode=ShadowCastingMode.On;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                if (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) r.shadowCastingMode = ShadowCastingMode.On;
            replayBall = UnityEngine.Object.Instantiate(ball,ball.parent,false);
            root.name = "Replay athlete";
            replayBall.name = "Replay ball";
            root.gameObject.SetActive(false);
            replayBall.gameObject.SetActive(false);
            camera = view;
            rig = new ReplayCamera(view, root);
            hud = new ReplayHud(font);
        }

        internal void Capture(TrainingTrial trial, string view, bool slow, MotionInput input)
        {
            if (recording.Source != trial.Report)
            {
                // A reset or a string of cancelled countdowns must not consume the
                // most recent playable take. Swap only after genuine contact/landing.
                if (recording.Available) (previous,recording) = (recording,previous);
                recording.Begin(trial.Report);
            }
            recording.Capture(trial,original,originalBall.rotation,view,slow,input);
        }

        internal void CaptureView(TrainingTrial trial)
        {
            if (!Active) recording.CaptureView(trial,camera);
        }

        internal bool Open(TrainingTrial current, string view, bool slow)
        {
            if (Active || !Available) return false;
            watching = Latest;
            if (!watching.Finished) watching.UpdateSummary(current,view,slow);
            return BeginPlayback();
        }

        internal string ArchivedId => watching?.ArchivedId;
        internal ReplayTake Read(string path, string id)
        {
            using var file = System.IO.File.OpenRead(path);
            return ReplayTake.Read(file,id,original);
        }

        internal bool OpenArchive(ReplayTake take)
        {
            if (Active || take?.ArchivedId == null) return false;
            watching = take;
            BeginPlayback();
            if (take.Bookmark >= 0) SeekFrame(take.Bookmark);
            return true;
        }

        internal Action<System.IO.Stream> SaveTrack(string id, TrainingTrial trial, AthleteProfile profile,
            string view, bool slow, bool prior=false)
        {
            if (!Active && (recording.Source != trial.Report || recording.Count == 0))
                Capture(trial,view,slow,default);
            if (prior && PreviousFor(trial.Report)==null) throw new InvalidOperationException("No previous trial");
            var take = prior ? previous : watching ?? recording;
            var snapshot = prior ? take.Report : Active ? Report : trial.SnapshotData(view,slow);
            int mark = Active ? SampleIndex : -1;
            // The feedback modal pauses physics until saved or cancelled.
            return file => take.Write(file,id,snapshot,original,profile,mark);
        }

        private bool BeginPlayback()
        {
            returnPosition = camera.transform.position;
            returnRotation = camera.transform.rotation;
            returnFov = camera.fieldOfView;
            returnNear = camera.nearClipPlane;
            original[0].gameObject.SetActive(false);
            originalBall.gameObject.SetActive(false);
            ghost[0].gameObject.SetActive(true);
            replayBall.gameObject.SetActive(true);
            repeat = 0;
            clean = false;
            cursor = Mathf.Max(0,watching.Launch - 24);
            ShowFrame();
            rig.Reset(frame.center,frame.ball,frame.yaw,watching);
            if (watching.FirstNet>=0 && Report.drill.StartsWith("NET-")) FrameNet();
            Playing = true;
            return true;
        }

        internal void Close()
        {
            if (!Active) return;
            Playing = false;
            watching = null;
            ghost[0].gameObject.SetActive(false);
            replayBall.gameObject.SetActive(false);
            original[0].gameObject.SetActive(true);
            originalBall.gameObject.SetActive(true);
            camera.transform.SetPositionAndRotation(returnPosition,returnRotation);
            camera.fieldOfView = returnFov;
            camera.nearClipPlane = returnNear;
        }

        internal void SeekFrame(int index)
        {
            Playing = false;
            cursor = Mathf.Clamp(index,0,watching.Count-1);
            if (index>=0 && index==watching.Contact) cursor=watching.ContactCursor;
            ShowFrame();
            rig.Update(frame.center,frame.ball,0,false);
        }

        private void FrameNet()
        {
            var impact = watching.At(watching.FirstNet).ball;
            Vector3 center = new Vector3(impact.x,impact.y,0);
            float side = impact.x>3 ? -1 : 1;
            float approach = watching.At(Mathf.Max(0,watching.FirstNet-1)).ball.z;
            var eye = center + new Vector3(side*1.64f,.35f,approach>0 ? .76f : -.76f);
            rig.Restore("自由飞行",eye,Quaternion.LookRotation(center-eye,Vector3.up));
        }

        internal void ToNet()
        {
            if (watching.FirstNet < 0) return;
            SeekFrame(watching.FirstNet);
            FrameNet();
        }

        internal void ToEvent() => SeekFrame(watching.Contact >= 0 ? watching.Contact : watching.Landing);
        internal void CycleCamera() => rig.Cycle();
        internal void ToggleHands() => rig.ToggleHands();

        internal void Update(float dt)
        {
            var k = Keyboard.current;
            if (k != null && k.hKey.wasPressedThisFrame) clean = !clean;
            float fraction = 0;
            bool scrub = !clean && hud.TryScrub(out fraction);
            if (scrub) SeekFrame(Mathf.RoundToInt(fraction*(watching.Count-1)));
            else if (k != null)
            {
                if (k.fKey.wasPressedThisFrame) rate = (rate+1) % Rates.Length;
                if (k.homeKey.wasPressedThisFrame) { cursor = 0; Playing = true; }
                if (k.spaceKey.wasPressedThisFrame)
                {
                    if (!Playing && cursor >= watching.Count-1) cursor = 0;
                    Playing = !Playing;
                }
                if (k.cKey.wasPressedThisFrame) ToEvent();
                if (k.jKey.wasPressedThisFrame) ToNet();
                bool left = k.leftArrowKey.isPressed, right = k.rightArrowKey.isPressed;
                bool pressed = k.leftArrowKey.wasPressedThisFrame || k.rightArrowKey.wasPressedThisFrame;
                if (pressed || (left != right && (repeat -= dt) <= 0))
                {
                    repeat = pressed ? .30f : .045f;
                    SeekFrame(SampleIndex + (right || k.rightArrowKey.wasPressedThisFrame ? 1 : -1));
                }
            }
            if (Playing)
            {
                cursor = Mathf.Min(cursor + Mathf.Min(dt,.10f)*Speed*ReplayTake.Rate, watching.Count-1);
                if (cursor >= watching.Count-1) Playing = false;
                ShowFrame();
            }
            // SeekFrame already applied the pose. A paused camera can orbit the
            // same hand without rewriting every transform on every render.
            rig.Update(frame.center,frame.ball,dt,!scrub);
        }

        public void Draw(string notice)
        {
            if (!clean || !string.IsNullOrEmpty(notice)) hud.Draw(this,notice);
        }

        [Serializable] internal sealed class Observation
        {
            public string camera;
            public float seconds, fromFeed, contactSeconds, speed;
            public float firstNetSeconds, netTravel;
            public int frameIndex;
            public Vector3 ball, ballVelocity, playerCenter, eye;
            public Vector3 leftElbow, leftHand, rightElbow, rightHand;
            public Quaternion rotation;
        }

        internal void RestoreView(Observation view)
        {
            rig.Restore(view.camera, view.eye, view.rotation);
            int index = Array.IndexOf(Rates, view.speed);
            if (index >= 0) rate = index;
        }

        // Keep the original telemetry and attach the exact sample being discussed.
        public string Feedback()
        {
            SeekFrame(SampleIndex);
            var sample = new Observation {
                camera = Mode, seconds = Time, fromFeed = frame.clock,
                contactSeconds = Contact, speed = Speed, frameIndex = SampleIndex,
                firstNetSeconds = FirstNet, netTravel = net.MaxTravel,
                ball = frame.ball, ballVelocity = frame.velocity, playerCenter = frame.center,
                leftElbow = frame.leftElbow, leftHand = frame.leftHand,
                rightElbow = frame.rightElbow, rightHand = frame.rightHand,
                eye = camera.transform.position, rotation = camera.transform.rotation
            };
            var raw = JsonUtility.ToJson(Report);
            return raw.Substring(0,raw.Length-1) + ",\"replay\":" + JsonUtility.ToJson(sample) + "}";
        }
    }
}
