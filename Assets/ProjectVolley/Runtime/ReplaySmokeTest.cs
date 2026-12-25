using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    public static partial class PreviewSmokeTest
    {
        private static bool replayVerified;

        private static bool MatchPose(Transform source, Transform replay)
        {
            if (source.childCount != replay.childCount ||
                (source.localPosition - replay.localPosition).sqrMagnitude > 1e-8f ||
                (source.localScale - replay.localScale).sqrMagnitude > 1e-8f ||
                Mathf.Abs(Quaternion.Dot(source.localRotation,replay.localRotation)) < .99999f)
                return false;
            for (int i=0; i<source.childCount; i++)
                if (!MatchPose(source.GetChild(i),replay.GetChild(i))) return false;
            return true;
        }

        private static IEnumerator ReplayCheck(FeedPreview lab, Keyboard keys)
        {
            var replay = lab.Replay;
            var view = lab.view;
            bool ok = true;
            void Check(bool test, string label)
            {
                if (!test) { ok = false; Debug.LogError("Replay check failed: " + label); }
            }

            // The first live note is from round 1. The current trial belongs to round 2.
            // Advance it just enough to exercise the two-buffer swap.
            InputSystem.QueueStateEvent(keys,new KeyboardState());
            yield return null;
            lab.Step(default);
            lab.Present(0,true);
            var old = lab.Trial.Snapshot("check",false);
            var position = view.transform.position;
            var rotation = view.transform.rotation;
            var fov = view.fieldOfView;
            Check(lab.StartReplay(), "last ball missing after feed change");
            if (!replay.Active) yield break;
            Check(replay.Report.drill == "REC-001" && replay.Report.round == 1 && replay.Playing &&
                replay.Landing > replay.Contact && replay.Contact > replay.Launch, "replay identity or events");
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.C));
            yield return null;
            replay.Update(.02f);
            Check(!replay.Playing && replay.Time == replay.Contact &&
                Vector3.Distance(replay.DisplayBall,replay.Report.contactPoint)<.001f, "contact seek");
            var touch = replay.DisplayBall;
            Check(SaveFrame(view,"replay-contact"),"render");
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftArrow));
            yield return null;
            replay.Update(.02f);
            Check(Mathf.Abs(replay.Contact-replay.Time-TrainingTrial.Dt)<.0001f, "single step back");
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.RightArrow,Key.Tab,Key.F));
            yield return null;
            replay.Update(.02f);
            Check((replay.DisplayBall-touch).sqrMagnitude<1e-8f && replay.Mode=="自由飞行" &&
                replay.Speed == .25f, "single step forward, speed or camera");
            var eye = view.transform.position;
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.W,Key.E));
            yield return null;
            replay.Update(.055f);
            Check((view.transform.position-eye).magnitude>.02f &&
                (replay.DisplayBall-touch).sqrMagnitude<1e-8f, "paused camera travel");
            InputSystem.QueueStateEvent(keys,new KeyboardState());
            yield return null;
            replay.CycleCamera();
            Check(replay.Mode=="环绕球体","orbit ball");
            Check(SaveFrame(view,"replay-orbit"),"orbit render");
            replay.CycleCamera();
            Check(replay.Mode=="环绕球员","orbit athlete");

            var mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            float scale = Mathf.Min(Screen.width/1280f,Screen.height/720f);
            InputSystem.QueueStateEvent(mouse, new MouseState {
                position = new Vector2(Screen.width*.5f,74*scale)
            }.WithButton(MouseButton.Left));
            yield return null;
            replay.Update(.02f);
            Check(!replay.Playing && Mathf.Abs(replay.Time-replay.Duration*.5f) <= .009f,"seek bar");
            InputSystem.QueueStateEvent(mouse,new MouseState());
            yield return null;
            replay.Update(.02f);
            InputSystem.RemoveDevice(mouse);
            replay.ToEvent();
            var folder = Path.Combine(Scratch,"Feedback");
            var before = Directory.GetFiles(folder,"*.json");
            string original = before.Length == 1 ? File.ReadAllText(before[0]) : "";
            lab.OpenFeedback();
            foreach (char c in "上轮触球处复查") InputSystem.QueueTextEvent(keys,c);
            yield return null;
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftCtrl,Key.Enter));
            yield return null;
            lab.Dialog.Tick();
            lab.Progress.Reload();
            bool newNote = false;
            foreach (var path in Directory.GetFiles(folder,"*.json"))
            {
                string json = File.ReadAllText(path);
                if (json.Contains("上轮触球处复查") && json.Contains("REC-001") &&
                    json.Contains("\"replay\":{") && json.Contains("环绕球员")) newNote = true;
            }
            Check(newNote && before.Length==1 && File.ReadAllText(before[0])==original &&
                lab.Progress.Previous("REC-001")==2 && lab.Progress.Count("DEF-009")==0,
                "feedback attribution, preserving existing file");
            lab.Dialog.Dispose();
            lab.StopReplay();
            Check(old == lab.Trial.Snapshot("check",false) && lab.Trial.Body.Root.gameObject.activeSelf &&
                view.transform.position == position && Quaternion.Angle(view.transform.rotation,rotation)<.01f &&
                view.fieldOfView == fov,"restore live trial and camera");

            // Long pre-toss waits cannot push the serve out of the rolling buffer.
            lab.Trial.Begin(Drill.OverServe,true,0);
            for (int i=0; i<1700; i++) lab.Step(default);
            lab.Step(new MotionInput { Pass=true });
            for (int i=0; i<470; i++) lab.Step(new MotionInput { Pass=i==72 });
            Check(lab.StartReplay(),"serve");
            if (!replay.Active) yield break;
            Check(replay.Report.drill=="SRV-002" && replay.Contact>replay.Launch &&
                Mathf.Abs(replay.Launch-2)<.01f,"rolling preparation buffer");
            replay.ToEvent();
            Check((replay.DisplayBall-replay.Report.contactPoint).sqrMagnitude<.0001f,"serve seek");
            lab.StopReplay();
            lab.Trial.Begin(Drill.Short,true,.5f);
            for(int i=0;i<600;i++) lab.Step(default);
            Check(lab.StartReplay(),"miss");
            if (!replay.Active) yield break;
            replay.ToEvent();
            Check(replay.Contact<0 && replay.Time==replay.Landing && replay.Landing>0 &&
                replay.Report.drill=="DEF-001","landing on a miss");
            lab.StopReplay();
            replayVerified = ok;
            Debug.Log("Replay check - inputs, frame, pose, feedback, resume, long toss and miss: "+ok);
        }
    }
}
