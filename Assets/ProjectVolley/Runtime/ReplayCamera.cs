using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    /// <summary>Review-only camera. Its pose is independent of the timeline's playback rate.</summary>
    internal sealed class ReplayCamera
    {
        private enum Rig { Athlete, Free, Ball }

        private sealed class View
        {
            public float Yaw, Pitch, Distance;
            public Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0);

            public void Set(float yaw, float pitch, float distance)
            {
                Yaw = yaw;
                Pitch = pitch;
                Distance = distance;
            }
        }

        private readonly Camera camera;
        private readonly View athleteView = new View(), freeView = new View(), ballView = new View();
        private Rig rig;
        private Vector3 athlete, ball, playerForward, freePosition;
        private bool freeSaved, athleteRotated;
        private int edgeTurn;
        private View Current => rig == Rig.Athlete ? athleteView : rig == Rig.Ball ? ballView : freeView;
        public string Mode => rig == Rig.Athlete ? "环绕球员" : rig == Rig.Ball ? "环绕球体" : "自由飞行";

        public ReplayCamera(Camera camera) => this.camera = camera;

        public void Reset(Vector3 athleteFocus, Vector3 ball, float playerYaw)
        {
            rig = Rig.Athlete;
            freeSaved = athleteRotated = false;
            edgeTurn = 0;
            playerForward = Quaternion.Euler(0, playerYaw, 0) * Vector3.forward;
            // Three-quarter view from the striking side. Stay on the player's side
            // of the net for close-ups and bias toward the court at the sideline.
            float side = athleteFocus.x > 6f || (athleteFocus.x > -6f && playerForward.x < -0.2f) ? -1 : 1;
            athleteView.Set(playerYaw + side * 66f + 180f, 12f, 3.65f);
            ballView.Set(-90f * side, 18f, 2.0f);
            Update(athleteFocus, ball, 0, false);
        }

        internal void Restore(string mode, Vector3 eye, Quaternion rotation)
        {
            if (!(eye.sqrMagnitude < 1000) || !(Mathf.Abs(Quaternion.Dot(rotation,rotation)-1) < .01f)) return;
            rig = mode == "环绕球员" ? Rig.Athlete : mode == "环绕球体" ? Rig.Ball : Rig.Free;
            freeSaved = rig == Rig.Free;
            freePosition = InsideHall(eye);
            athleteRotated = rig == Rig.Athlete;
            Vector3 focus = rig == Rig.Ball ? ball : athlete + playerForward * .26f;
            Current.Set(rotation.eulerAngles.y,Mathf.DeltaAngle(0,rotation.eulerAngles.x),
                Mathf.Max(.1f,Vector3.Distance(eye,focus)));
            Present();
        }

        internal void Cycle()
        {
            edgeTurn = 0;
            if (rig == Rig.Athlete) Fly(!freeSaved);
            else rig = rig == Rig.Free ? Rig.Ball : Rig.Athlete;
            Present();
        }

        public void Update(Vector3 athleteFocus, Vector3 ball, float deltaTime, bool readInput)
        {
            athlete = athleteFocus;
            this.ball = ball;
            if (readInput)
                Navigate(Mathf.Clamp(deltaTime > 0 ? deltaTime : Time.unscaledDeltaTime, 0, 0.08f));
            else edgeTurn = 0;
            Present();
        }

        private void Fly(bool fromCurrentPose)
        {
            if (fromCurrentPose)
            {
                var eye = camera.transform;
                freePosition = eye.position;
                freeView.Set(eye.eulerAngles.y, Mathf.DeltaAngle(0, eye.eulerAngles.x), 0);
                freeSaved = true;
            }
            rig = Rig.Free;
        }

        private void Navigate(float dt)
        {
            var k = Keyboard.current;
            var mouse = Mouse.current;
            Vector3 movement = Vector3.zero;
            bool boost = false;
            if (k != null)
            {
                if (k.tabKey.wasPressedThisFrame) Cycle();
                movement = new Vector3(
                    (k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
                    (k.eKey.isPressed ? 1 : 0) - (k.qKey.isPressed ? 1 : 0),
                    (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0));
                boost = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                if (movement.sqrMagnitude > 0 && rig != Rig.Free) Fly(true);
            }

            View view = Current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 drag = mouse.delta.ReadValue();
                // Continue a deliberate horizontal drag at the window edge without
                // locking, warping or hiding the cursor used by the replay controls.
                float x = mouse.position.ReadValue().x;
                int edge = x <= 14 ? -1 : x >= Screen.width - 14 ? 1 : 0;
                if (edge != edgeTurn || drag.x * edge < 0) edgeTurn = 0;
                if (drag.x * edge > 0) edgeTurn = edge;
                float turn = drag.x * 0.23f;
                if (edgeTurn != 0) turn = edgeTurn * Mathf.Max(Mathf.Abs(turn), 115f * dt);
                if (rig == Rig.Athlete && !athleteRotated && (turn != 0 || drag.y != 0))
                {
                    // Start the first drag at the actual, possibly net-adjusted azimuth.
                    view.Yaw = camera.transform.eulerAngles.y;
                    athleteRotated = true;
                }
                view.Yaw = Mathf.Repeat(view.Yaw + turn, 360);
                view.Pitch = Mathf.Clamp(view.Pitch - drag.y * 0.20f, -80, 80);
            }
            else edgeTurn = 0;

            float wheel = mouse == null ? 0 : mouse.scroll.ReadValue().y;
            // Input System versions report either detents or 120 units per detent.
            if (Mathf.Abs(wheel) > 8) wheel /= 120;
            wheel = Mathf.Clamp(wheel, -5, 5);
            if (rig != Rig.Free)
            {
                float nearest = rig == Rig.Ball ? 0.34f : 0.65f;
                view.Distance = Mathf.Clamp(view.Distance * Mathf.Exp(-0.16f * wheel), nearest, 14);
                return;
            }

            var forward = view.Rotation * Vector3.forward;
            var travel = forward * movement.z + view.Rotation * Vector3.right * movement.x +
                         Vector3.up * movement.y;
            freePosition += Vector3.ClampMagnitude(travel, 1) * ((boost ? 10f : 3.2f) * dt);
            freePosition = InsideHall(freePosition + forward * (wheel * (boost ? 1.1f : 0.38f)));
        }

        // CourtView has no colliders. Leave room in front of its wall pads and doors.
        private static Vector3 InsideHall(Vector3 p) => new Vector3(
            Mathf.Clamp(p.x, -10.92f, 10.92f), Mathf.Clamp(p.y, 0.14f, 9.30f),
            Mathf.Clamp(p.z, -15.2f, 15.2f));

        private void Present()
        {
            camera.fieldOfView = 52;
            camera.nearClipPlane = 0.035f;
            if (rig == Rig.Free)
            {
                camera.transform.SetPositionAndRotation(freePosition, freeView.Rotation);
                return;
            }

            View view = Current;
            // No time-dependent smoothing: scrubbing back to a frame must restore
            // the same framing, with no camera spin caused by the athlete's roll.
            Vector3 focus = rig == Rig.Ball ? ball : athlete + playerForward * 0.26f;
            // Limit elevation before rotating so a low dive cannot collapse the orbit
            // radius and send the camera into the player's torso or the floor.
            float floorPitch = Mathf.Asin(Mathf.Clamp((0.14f - focus.y) / view.Distance, -1, 1)) * Mathf.Rad2Deg;
            float pitch = Mathf.Max(view.Pitch, floorPitch);
            Vector3 offset = -(Quaternion.Euler(pitch, view.Yaw, 0) * Vector3.forward) * view.Distance;
            if (rig == Rig.Athlete && !athleteRotated && focus.z + offset.z > -0.22f)
            {
                float width = new Vector2(offset.x, offset.z).magnitude;
                offset.z = Mathf.Clamp(-0.22f - focus.z, -width, width);
                offset.x = Mathf.Sign(offset.x) * Mathf.Sqrt(Mathf.Max(0, width * width - offset.z * offset.z));
            }
            Vector3 eye = InsideHall(focus + offset);
            Vector3 direction = focus - eye;
            if (direction.sqrMagnitude < 0.01f)
            {
                eye = InsideHall(focus + (Vector3.up * 3 - focus).normalized * view.Distance);
                direction = focus - eye;
            }
            var facing = direction.sqrMagnitude > 0.001f ? Quaternion.LookRotation(direction, Vector3.up) : view.Rotation;
            camera.transform.SetPositionAndRotation(eye, facing);
        }
    }
}
