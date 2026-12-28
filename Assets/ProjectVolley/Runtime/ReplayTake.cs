using UnityEngine;

namespace ProjectVolley
{
    // One fixed-size recording per ball. Until release, retain only the most recent
    // preparation (a serve may wait indefinitely). No allocations per captured step.
    internal sealed partial class ReplayTake
    {
        internal const int Rate = 120;
        private const int Capacity = Rate * 12;
        internal const int Preparation = Rate * 2;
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
            public float blink;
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
        internal float ContactCursor => Contact<=0 || Report==null ? Contact :
            Contact-Mathf.Clamp(Report.contactTailSeconds*Rate,0,.9999f);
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

        internal void Capture(TrainingTrial t, Transform[] nodes, Quaternion spin, string camera, bool slow, MotionInput input,
            bool offline = false)
        {
            if (Count >= Capacity || (!offline && Finished)) return;
            if (Launch < 0)
            {
                if (t.HasAppeared && !t.WaitingServe) Launch = Count;
                else if (!offline && Count >= Preparation)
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
                blink = t.Body.EyeClosure,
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
            if (touch || floor || (!offline && Finished) || (Count == 2 && Available))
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

        // Follow a single pre-impact interval. Its angular velocity belongs
        // to the incoming ball even when the saved end pose has heavy spin.
        private static bool UpTo(ref Frame x,ref float start,float weight,float end,Vector3 point,bool decay)
        {
            end=Mathf.Clamp(end,start,1);
            x.rotation=VolleyBall.Turn(x.rotation,x.spin,(Mathf.Min(weight,end)-start)/Rate,decay);
            x.ball=Vector3.Lerp(x.ball,point,(weight-start)/Mathf.Max(1e-7f,end-start));
            start=end;
            return weight<end;
        }

        // A second brush can occur inside this same 120 Hz tick. Use its
        // true point, without cutting across the two limbs on slow replay.
        private static bool ThroughBrushes(ref Frame x,in Frame y,ref float start,float weight,
            ReboundEvent[] events,bool touch)
        {
            if (events==null) return false;
            foreach (var hit in events)
            {
                if (hit.time<=x.clock || hit.time>y.clock) continue;
                float end=1-(y.clock-hit.time)*Rate;
                // The first passive impact was already handled by Contact.
                if (touch && Mathf.Abs(end-start)<.0002f)
                {
                    x.spin=hit.spinAfter;
                    x.velocity=hit.outgoing;
                    continue;
                }
                if (start>0) x.spin=hit.spinBefore*Mathf.Exp(.13f*(end-start)/Rate);
                if (UpTo(ref x,ref start,weight,end,hit.point,true)) return true;
                x.velocity=hit.outgoing;
                x.spin=hit.spinAfter;
            }
            return false;
        }

        private void SampleBall(ref Frame x,in Frame y,int first,float weight)
        {
            if (weight<=0) return;
            float start=0;
            bool touch=first+1==Contact && Report!=null && Report.contactTailSeconds>0;
            if (touch)
            {
                if (UpTo(ref x,ref start,weight,ContactCursor-first,Report.contactPoint,Report.feedDrag)) return;
                x.velocity=y.velocity;
                x.spin=y.spin;
            }
            if (ThroughBrushes(ref x,in y,ref start,weight,Report?.rebounds,touch)) return;
            if (first+1==Landing && Report!=null && Report.landingTime>x.net.time && Report.landingTime<=y.net.time)
            {
                float end=1-(y.net.time-Report.landingTime)*Rate;
                if (UpTo(ref x,ref start,weight,end,Report.landingCenter,true)) return;
                x.velocity=y.velocity;
                x.spin=y.spin;
            }
            else if (y.netHits>x.netHits && y.net.recent.start>x.net.time && y.net.recent.start<=y.net.time)
            {
                float end=1-(y.net.time-y.net.recent.start)*Rate;
                var point=Vector3.Lerp(x.ball,y.ball,Mathf.InverseLerp(start,1,end));
                if (UpTo(ref x,ref start,weight,end,point,true)) return;
                x.velocity=y.velocity;
                x.spin=y.spin;
            }
            if (ThroughBrushes(ref x,in y,ref start,weight,Report?.afterLandingRebounds,false)) return;
            float amount=Mathf.InverseLerp(start,1,weight);
            x.ball=Vector3.Lerp(x.ball,y.ball,amount);
            x.rotation=Quaternion.Slerp(x.rotation,y.rotation,amount);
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
            SampleBall(ref x,in y,first,weight);
            x.clock = Mathf.Lerp(x.clock,y.clock,weight);
            x.leftElbow = Vector3.Lerp(x.leftElbow,y.leftElbow,weight);
            x.leftHand = Vector3.Lerp(x.leftHand,y.leftHand,weight);
            x.rightElbow = Vector3.Lerp(x.rightElbow,y.rightElbow,weight);
            x.rightHand = Vector3.Lerp(x.rightHand,y.rightHand,weight);
            x.center = Vector3.Lerp(x.center,y.center,weight);
            x.blink = Mathf.Lerp(x.blink,y.blink,weight);
            x.net = NetState.Lerp(x.net,y.net,weight);
            // Discrete impulses should never report a velocity halfway through a collision.
            ball.SetPositionAndRotation(x.ball,x.rotation);
            return x;
        }
    }
}
