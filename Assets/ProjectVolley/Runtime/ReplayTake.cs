using UnityEngine;

namespace ProjectVolley
{
    // One fixed-size recording per ball. Until release, retain only the most recent
    // preparation (a serve may wait indefinitely). No allocations per captured step.
    internal sealed partial class ReplayTake
    {
        internal const int Rate = 120;
        private const int Capacity = Rate * 12;
        private const int Preparation = Rate * 2;
        private const int Recovery = Rate * 3 / 2;

        [System.Serializable]
        internal struct Frame
        {
            public Vector3 ball, velocity, center;
            public Vector3 leftElbow, leftHand, rightElbow, rightHand;
            public Quaternion rotation;
            // The rendered direction can differ from motor yaw and pitch.
            // A tick skipped by the renderer has no camera sample.
            public bool viewSample;
            public Vector3 viewPosition;
            public Quaternion viewRotation;
            public float viewFov;
            public float yaw, pitch, clock, crouch, receive, stride, hold, rise;
            public float clickTime, actionPressTime, scheduledActionTime;
            public Vector3 feet, movement, spin;
            public MotionInput input, motor;
            public Vector2 adjustment;
            public NetState net;
            public bool grounded, charging, locked, slow;
            public int camera, netHits, setTarget;
            public string action;
        }

        [System.Serializable]
        private struct Pose
        {
            public Vector3 position, scale;
            public Quaternion rotation;

            public void Capture(Transform node)
            {
                node.GetLocalPositionAndRotation(out position,out rotation);
                scale = node.localScale;
            }

            public void Apply(Transform node, in Pose next, float weight)
            {
                node.SetLocalPositionAndRotation(Vector3.Lerp(position,next.position,weight),
                    Quaternion.Slerp(rotation,next.rotation,weight));
                node.localScale = Vector3.Lerp(scale,next.scale,weight);
            }
        }

        private readonly Pose[] pose;
        private readonly Frame[] frames = new Frame[Capacity];
        private int start;
        internal TrialReport Source { get; private set; }
        internal TrialReport Report { get; private set; }
        internal int Count { get; private set; }
        internal int Launch { get; private set; }
        internal int Contact { get; private set; }
        internal int Landing { get; private set; }
        internal int FirstNet { get; private set; }
        internal bool Available => Count > 1 && (Contact >= 0 || Landing >= 0);
        internal bool Finished => Count == Capacity || (Landing >= 0 && Count > Landing + Recovery);

        internal ReplayTake(int nodes) { pose = new Pose[Capacity * nodes]; }

        internal void Begin(TrialReport source)
        {
            start = Count = 0;
            Launch = Contact = Landing = FirstNet = -1;
            Source = source;
            Report = null;
        }

        internal void UpdateSummary(TrainingTrial t, string camera, bool slow)
        {
            if (t.Report == Source && Available)
                Report = t.SnapshotData(camera, slow);
        }

        internal void Capture(TrainingTrial t, Transform[] nodes, Quaternion spin, string camera, bool slow, MotionInput input)
        {
            if (Finished) return;
            if (Launch < 0)
            {
                if (t.HasAppeared && !t.WaitingServe) Launch = Count;
                else if (Count >= Preparation)
                {
                    start = (start+1) % Capacity;
                    Count--;
                }
            }

            bool touch = Contact < 0 && Source.contacted;
            bool floor = Landing < 0 && Source.landed;
            if (touch) Contact = Count;
            if (floor) Landing = Count;
            if (FirstNet < 0 && t.Ball.NetHits > 0) FirstNet = Count;
            int index = (start + Count++) % Capacity;
            frames[index] = new Frame {
                ball = t.Ball.Position, rotation = spin, velocity = t.Ball.Velocity,
                center = t.Body.ViewCenter, yaw = t.Player.Yaw, pitch = t.Player.Pitch,
                clock = t.Clock, feet = t.Player.Feet, movement = t.Player.Velocity, spin = t.Ball.Spin,
                grounded = t.Player.Grounded, charging = t.Player.Charging, hold = t.Player.Hold,
                crouch = t.Player.Crouch, receive = t.Player.Receive, stride = t.Player.Stride,
                rise = t.Player.LastRise, locked = t.LockView, action = t.Report.action,
                camera = t.CameraIndex, slow = slow, netHits = t.Ball.NetHits, net = t.Ball.Net,
                input = input, motor = t.Applied, adjustment = t.Report.mouseAdjustment,
                clickTime = t.Report.clickTime, actionPressTime = t.Report.actionPressTime,
                scheduledActionTime = t.Report.scheduledActionTime,
                setTarget = t.IsSet ? t.NetTarget : 0
            };
            int cursor = index * nodes.Length;
            ref Frame captured = ref frames[index];
            t.Body.ArmPoints(out captured.leftElbow,out captured.leftHand,out captured.rightElbow,out captured.rightHand);
            foreach (var node in nodes) pose[cursor++].Capture(node);
            if (touch || floor || Finished || (Count == 2 && Available))
                UpdateSummary(t,camera,slow);
        }

        internal void CaptureView(TrainingTrial trial, Camera camera)
        {
            if (Count == 0 || Source != trial.Report) return;
            ref Frame f = ref frames[(start+Count-1)%Capacity];
            if (f.viewSample || f.clock != trial.Clock || f.camera != trial.CameraIndex) return;
            camera.transform.GetPositionAndRotation(out f.viewPosition,out f.viewRotation);
            f.viewFov = camera.fieldOfView;
            f.viewSample = true;
        }

        internal Frame Display(float tick, Transform[] nodes, Transform ball)
        {
            int first = Mathf.Clamp(Mathf.FloorToInt(tick), 0, Count-1);
            int a = (start + first) % Capacity;
            int b = first+1 >= Count ? a : (a+1) % Capacity;
            float weight = tick-first;
            for (int n=0; n<nodes.Length; n++)
                pose[a*nodes.Length+n].Apply(nodes[n], in pose[b*nodes.Length+n], weight);
            Frame x = frames[a], y = frames[b];
            x.ball = Vector3.Lerp(x.ball,y.ball,weight);
            x.rotation = Quaternion.Slerp(x.rotation,y.rotation,weight);
            x.center = Vector3.Lerp(x.center,y.center,weight);
            x.net = NetState.Lerp(x.net,y.net,weight);
            // Discrete impulses should never report a velocity halfway through a collision.
            ball.SetPositionAndRotation(x.ball,x.rotation);
            return x;
        }
    }
}
