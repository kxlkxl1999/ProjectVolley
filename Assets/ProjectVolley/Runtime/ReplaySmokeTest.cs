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

        // Exercise the file reader and the renderer together. An omitted distal
        // joint would otherwise inherit the ghost's initial (relaxed) pose.
        private static bool CheckArticulatedTrack(TrainingTrial trial, ReplayTake saved, Transform ghost)
        {
            var rig = ghost.GetComponentsInChildren<Transform>(true);
            foreach (var side in new[] { "Left", "Right" })
            {
                var hand = System.Array.Find(rig, t => t.name == side + " hand");
                if (!hand || !System.Array.Exists(rig, t => t.name == side + " shoulder")) return false;
                foreach (var digit in new[] { "thumb", "index", "middle", "ring", "little" })
                {
                    var parent = hand;
                    for (int joint = 1; joint <= 3; joint++)
                    {
                        parent = parent.Find($"{side} {digit} {joint}");
                        if (!parent) return false;
                    }
                }
            }
            var live = trial.Body.Root.GetComponentsInChildren<Transform>(true);
            if (live.Length != rig.Length) return false;
            var ball = new GameObject("Archived pose test");
            var previous = new Quaternion[rig.Length];
            int camera = trial.CameraIndex;
            try
            {
                trial.Begin(Drill.Front,true,0);
                for (int i=0;i<saved.Count;i++)
                {
                    var tick = saved.At(i);
                    trial.CameraIndex = tick.camera;
                    trial.Tick(tick.input);
                    saved.Display(i,rig,ball.transform);
                    if ((tick.ball-trial.Ball.Position).sqrMagnitude > 1e-8f ||
                        Quaternion.Angle(tick.rotation,trial.Ball.Rotation)>.10f ||
                        (tick.feet-trial.Player.Feet).sqrMagnitude > 1e-8f ||
                        Mathf.Abs(tick.clickTime-trial.Report.clickTime)>1e-5f ||
                        Mathf.Abs(tick.actionPressTime-trial.Report.actionPressTime)>1e-5f ||
                        Mathf.Abs(tick.scheduledActionTime-trial.Report.scheduledActionTime)>1e-5f ||
                        !MatchPose(trial.Body.Root,ghost))
                    {
                        Debug.LogError("Replay resimulation mismatch at tick " + i);
                        return false;
                    }
                    // Slow motion interpolates each link locally before applying the
                    // parent's motion, including within each three-link finger.
                    if (i > 0) saved.Display(i-.5f,rig,ball.transform);
                    for (int n=0;n<rig.Length;n++)
                    {
                        var current = live[n].localRotation;
                        if (i>0 && Mathf.Abs(Quaternion.Dot(rig[n].localRotation,
                            Quaternion.Slerp(previous[n],current,.5f))) < .99999f) return false;
                        previous[n] = current;
                    }
                }
                Debug.Log($"Trajectory replay steps checked: {saved.Count}, nodes: {rig.Length}, finger joints: 30");
                return true;
            }
            finally
            {
                trial.CameraIndex = camera;
                Object.Destroy(ball);
            }
        }

        private static bool CheckLookRelease(FeedPreview lab)
        {
            var trial = lab.Trial;
            int camera = trial.CameraIndex;
            trial.CameraIndex = 0;
            trial.Begin(Drill.Push,true,0);
            lab.Present(0,true);
            bool released = false;
            Quaternion last = Quaternion.identity;
            for (int i=0; i<500; i++)
            {
                bool locked = trial.LockView;
                lab.Step(new MotionInput { Pass = trial.Report.presses==0 && trial.Remaining<.22f });
                lab.Present(TrainingTrial.Dt);
                if (!locked || trial.LockView || !trial.Report.passed) continue;
                last = lab.view.transform.rotation;
                for (int n=0; n<48; n++)
                {
                    lab.Step(default);
                    lab.Present(TrainingTrial.Dt);
                }
                float drift = Quaternion.Angle(last,lab.view.transform.rotation);
                lab.Step(new MotionInput { Mouse = new Vector2(110,0) });
                lab.Present(.2f);
                float turn = Quaternion.Angle(last,lab.view.transform.rotation);
                Debug.Log($"Camera unlock: drift={drift:F3}, turn={turn:F2}");
                released = drift<.1f && turn>8;
                break;
            }
            trial.CameraIndex = camera;
            return released;
        }

        private static bool CheckServeView(FeedPreview lab)
        {
            var trial=lab.Trial;
            int camera=trial.CameraIndex;
            trial.CameraIndex=0;
            trial.Begin(Drill.JumpFloat,false,0);
            trial.Player.Yaw=13;
            lab.Present(0,true);
            float yawError=0, lift=0;
            for (int i=0;i<168;i++)
            {
                trial.Tick(new MotionInput { Move=Vector2.up, Pass=i==36,
                    Sprint=i>=50, JumpDown=i==107, JumpUp=i==111 });
                lab.Present(TrainingTrial.Dt);
                if (trial.Clock<0 || !trial.LockView) continue;
                var view=lab.view.transform;
                yawError=Mathf.Max(yawError,Mathf.Abs(Mathf.DeltaAngle(view.eulerAngles.y,13)));
                lift=Mathf.Max(lift,view.forward.y);
            }
            trial.CameraIndex=camera;
            return yawError<.05f && lift>.7f;
        }

        // Feed the archived raw controls into today's drill, not the old poses
        // or contact decisions. Changes to tosses and key bindings can change hits.
        private static bool AuditInput(FeedPreview lab, ReplayTake saved)
        {
            var trial = lab.Trial;
            var source = saved.Report;
            int index = System.Array.FindIndex(SkillCatalog.All,s => s.Id == source.drill && s.Playable);
            if (index < 0) return false;
            int camera = trial.CameraIndex;
            trial.CameraIndex = 0;
            trial.Begin(SkillCatalog.All[index].Task,source.mode=="Easy",
                Mathf.Max(0,TrainingTrial.Dt-saved.At(0).clock));
            lab.Present(0,true);
            var root = trial.Body.Root;
            var lu = root.Find("Left upper arm");
            var ru = root.Find("Right upper arm");
            var lf = root.Find("Left forearm");
            var rf = root.Find("Right forearm");
            float upper=0, fore=0;
            float after=0, turn=0, maxSpeed=0, gap=0, elbow=0;
            float headingError=0, tossHeight=0;
            Vector3 hand=Vector3.zero;
            var shorts = root.Find("Shorts");
            var shirt = root.Find("Raglan jersey");
            bool valid=true;
            for (int i=0; i<saved.Count; i++)
            {
                var tick = saved.At(i);
                var previous = lab.view.transform.rotation;
                trial.Tick(tick.input);
                if (i==0 && trial.WaitingServe && saved.Launch==ReplayTake.Preparation)
                    trial.ResumeTossApproach(tick);
                lab.Present(TrainingTrial.Dt);
                if (trial.IsServe && !trial.WaitingServe && !trial.Report.contacted && trial.LockView)
                {
                    tossHeight=Mathf.Max(tossHeight,trial.Ball.Position.y);
                    if (trial.Clock>=0)
                        headingError=Mathf.Max(headingError,Mathf.Abs(Mathf.DeltaAngle(
                            trial.Report.initialYaw,lab.view.transform.eulerAngles.y)));
                }
                if (trial.Report.passed && trial.LockView)
                {
                    after += TrainingTrial.Dt;
                    turn = Mathf.Max(turn,Quaternion.Angle(previous,lab.view.transform.rotation));
                }
                trial.Body.ArmPoints(out var arm,out var wrist,out _,out _);
                if (!trial.Report.contacted && i>0 && trial.Remaining<.56f)
                    maxSpeed=Mathf.Max(maxSpeed,(hand-wrist).magnitude/TrainingTrial.Dt);
                hand=wrist;
                if (trial.Report.passed && Mathf.Abs(trial.Report.contactTime-trial.Clock)<.001f)
                    elbow=Vector3.Dot(arm-lu.position,trial.Player.Forward);
                if (trial.Drill == Drill.Brake) gap=Mathf.Max(gap,Vector3.Distance(shorts.position,shirt.position));
                upper = Mathf.Max(upper,Mathf.Max(lu.localScale.y,ru.localScale.y));
                fore = Mathf.Max(fore,Mathf.Max(lf.localScale.y,rf.localScale.y));
                if (!(trial.Ball.Position.sqrMagnitude < 1e6f && trial.Player.Feet.sqrMagnitude < 1e6f)) { valid=false; break; }
            }
            trial.CameraIndex=camera;
            var r = trial.Report;
            if (trial.IsServe && tossHeight>0)
                Debug.Log($"Serve view #{source.number}: toss={tossHeight:F3}m, max yaw error={headingError:F3} degrees");
            Debug.Log($"Input audit {source.drill} #{source.number}: {saved.Count} ticks, hit {source.contacted}->{r.contacted}, upper={upper:F3} fore={fore:F3}, {r.action} {r.result}, at={r.contactTime:F3} z={r.contactPoint.z:F3} vz={r.incoming.z:F3}, jumps={r.jumps} follow={after:F3} turn={turn:F2} hand={maxSpeed:F2} elbow={elbow:F2} gap={gap:F4}");
            return valid && gap<.001f && turn<6f && (trial.Drill != Drill.Short || upper < .35f && fore < .34f);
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
            Check(Mathf.Abs(replay.Contact-replay.Time+replay.Report.contactTailSeconds-TrainingTrial.Dt)
                <.0001f, "back to the sample preceding impact");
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
            replay.ToEvent();
            Vector3 Palm(string side) => replay.DisplayBody.Find(side+" hand").TransformPoint(Vector3.forward*.065f);
            Vector3 Hands() => (Palm("Left") + Palm("Right"))*.5f;
            bool Framed(Vector3 target) => Vector3.Dot(view.transform.forward,
                (target-view.transform.position).normalized) > .99999f;

            var fullEye = view.transform.position;
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.G));
            yield return null;
            replay.Update(.02f);
            Check(replay.Mode=="手部特写" && Framed(Hands()) && replay.Time==replay.Contact,
                "G frames both palms without changing the clock");
            Check(SaveFrame(view,"replay-hands"),"hands render");
            float distance = Vector3.Distance(view.transform.position,Hands());
            var initialAngle = view.transform.rotation;
            InputSystem.QueueStateEvent(keys,new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState {
                position = new Vector2(Screen.width*.5f, Screen.height*.5f),
                delta = new Vector2(20,-10), scroll = new Vector2(0,120)
            }.WithButton(MouseButton.Right));
            yield return null;
            mouse.MakeCurrent();
            replay.Update(.02f);
            Check(Framed(Hands()) && Vector3.Distance(view.transform.position,Hands()) < distance &&
                Quaternion.Angle(initialAngle,view.transform.rotation) > 1f, "hands orbit and zoom");
            var adjustedEye = view.transform.position;
            replay.SeekFrame(Mathf.RoundToInt(replay.Contact/TrainingTrial.Dt)-16);
            Check(Framed(Hands()),"hand tracking before contact");
            replay.ToEvent();
            Check((view.transform.position-adjustedEye).sqrMagnitude<1e-8f,"hand framing on seek");
            InputSystem.QueueStateEvent(mouse,new MouseState());
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.G));
            yield return null;
            replay.Update(.02f);
            Check(replay.Mode=="环绕球员" && (view.transform.position-fullEye).sqrMagnitude<1e-8f,
                "G restores previous camera");
            InputSystem.RemoveDevice(mouse);
            replay.ToggleHands();
            Check((view.transform.position-adjustedEye).sqrMagnitude<1e-8f,"remember hand framing");
            var folder = Path.Combine(Scratch,"Feedback");
            var before = Directory.GetFiles(folder,"*.json");
            string original = before.Length == 1 ? File.ReadAllText(before[0]) : "";
            var r = replay.Report;
            Check(ReleaseInfo.Current.playerGuid == Application.buildGUID &&
                System.Guid.TryParseExact(r.buildId,"N",out _) && r.codeSha256?.Length == 64 &&
                r.sourceCommit?.Length == 40 && r.profileSha256?.Length == 64 &&
                r.physicsHz == 120 && original.Contains(r.buildId), "release identity");
            var copy = ReleaseInfo.RootFor(Scratch, Application.version, r.buildId);
            var other = ReleaseInfo.RootFor(Scratch, Application.version, "different-build");
            Directory.CreateDirectory(Path.Combine(copy,"Feedback"));
            File.Copy(before[0],Path.Combine(copy,"Feedback","note.json"));
            var oldRelease = new SkillProgress(copy);
            oldRelease.Attempt(Drill.Front);
            var newRelease = new SkillProgress(other);
            var empty = new ArchiveMenu();
            empty.Open(Path.Combine(other,"Feedback"));
            Check(oldRelease.Count("REC-001")==1 && newRelease.Round==1 &&
                !newRelease.Tested("REC-001") && newRelease.Previous("REC-001")==0 &&
                empty.Selected==null && newRelease.StartRound() && new SkillProgress(copy).Round==1,
                "release isolation");
            Debug.Log($"Isolated build {r.buildId} at {r.sourceCommit} (dirty={r.modified})");
            Vector3 chosenEye = view.transform.position;
            var chosenAngle = view.transform.rotation;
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
                    json.Contains("\"replay\":{") && json.Contains("手部特写")) newNote = true;
            }
            Check(newNote && before.Length==1 && File.ReadAllText(before[0])==original &&
                lab.Progress.Previous("REC-001")==2 && lab.Progress.Count("DEF-009")==0,
                "feedback attribution, preserving existing file");
            lab.Dialog.Dispose();
            lab.StopReplay();
            lab.Archive.Open(folder);
            yield return new WaitForEndOfFrame();
            var note = lab.Archive.Selected;
            Check(note != null && note.Playable && note.text.Contains("复查"),"newest local archive");
            if (note?.Playable == true)
            {
                var saved = replay.Read(note.path,note.trialId);
                bool press = false;
                bool cameraRecorded=false;
                for (int i=0; i<saved.Count; i++)
                {
                    var f=saved.At(i);
                    press |= f.input.Pass;
                    cameraRecorded |= f.viewSample && f.camera==0 && f.viewFov==76 &&
                        f.viewPosition.y>0 && Mathf.Abs(Quaternion.Dot(f.viewRotation,f.viewRotation)-1)<.001f;
                }
                Check(cameraRecorded,"saved live camera sample");
                // A fractional hit is followed by the unused part of this
                // tick. The saved frame must still carry its true end state.
                var tail = saved.Report.contactTailSeconds;
                var flight = new VolleyBall();
                flight.Launch(touch,saved.Report.outgoing,saved.At(saved.Contact).spin,true);
                flight.Step(tail);
                Check(press && saved.Contact == saved.Bookmark && saved.Landing > saved.Contact &&
                    saved.Report.contactPoint == touch && tail>0 && tail<=TrainingTrial.Dt &&
                    (saved.At(saved.Contact).ball-flight.Position).sqrMagnitude < 1e-8f,
                    "saved input, touch and end-of-tick timestamps");
                InputSystem.QueueStateEvent(keys,new KeyboardState());
                yield return null;
                InputSystem.QueueStateEvent(keys,new KeyboardState(Key.Enter));
                yield return null;
                lab.Archive.Tick(lab);
                Check(replay.Active, "open from archive list");
                if (!replay.Active) yield break;
                Check(!replay.Playing && replay.Time == replay.Contact &&
                    replay.DisplayBall == touch && replay.ArchivedId == note.trialId &&
                    replay.Mode=="手部特写" && Framed(Hands()) &&
                    Mathf.Abs(Quaternion.Dot(chosenAngle,view.transform.rotation)) > .99999f &&
                    (view.transform.position-chosenEye).sqrMagnitude < .00001f, "archived contact playback");
                lab.StopReplay();
                byte[] bytes = File.ReadAllBytes(note.path);
                string partial = Path.Combine(Scratch,"damaged.gz");
                File.WriteAllBytes(partial,new System.ArraySegment<byte>(bytes,0,bytes.Length/2).ToArray());
                bool rejected = false;
                try { replay.Read(partial,note.trialId); } catch (System.Exception) { rejected = true; }
                Check(rejected,"truncated archive");
            }
            lab.CloseArchive();
            Check(old == lab.Trial.Snapshot("check",false) && lab.Trial.Body.Root.gameObject.activeSelf &&
                view.transform.position == position && Quaternion.Angle(view.transform.rotation,rotation)<.01f &&
                view.fieldOfView == fov,"restore live trial and camera");

            // Long pre-toss waits cannot push the serve out of the rolling buffer.
            lab.Trial.Begin(Drill.OverServe,true,0);
            var unspun=lab.Trial.Ball.Rotation;
            for (int i=0; i<1700; i++) lab.Step(default);
            lab.Step(new MotionInput { Pass=true });
            for (int i=0; i<560; i++)
                lab.Step(new MotionInput { Pass=lab.Trial.Remaining<=.16f && lab.Trial.Report.presses==0 });
            Check(lab.StartReplay(),"serve");
            if (!replay.Active) yield break;
            Check(replay.Report.drill=="SRV-002" && replay.Contact>replay.Launch &&
                Mathf.Abs(replay.Launch-2)<.01f,"rolling preparation buffer");
            replay.ToEvent();
            Check(replay.Report.contactTailSeconds>0 && replay.Time==replay.Contact &&
                Quaternion.Angle(replay.DisplayRotation,unspun)<.10f &&
                (replay.DisplayBall-replay.Report.contactPoint).sqrMagnitude<.000001f,"serve seek");
            string noteAtTouch = replay.Feedback();
            Check(replay.Time==replay.Contact && noteAtTouch.Contains("\"contactTailSeconds\"") &&
                (replay.DisplayBall-replay.Report.contactPoint).sqrMagnitude<.000001f,"serve feedback mark");
            replay.ToggleHands();
            Check(Framed(Palm("Right")),"serve follows the striking hand");
            Check(SaveFrame(view,"replay-serve-hands"),"single hand render");
            replay.SeekFrame(Mathf.RoundToInt(replay.Launch/TrainingTrial.Dt));
            Check(Framed(Palm("Right")),"stable hand during toss");
            lab.StopReplay();
            // A new serve can be waiting when the player decides to
            // comment on the last one. Move the entire draft, report and
            // recording together without adopting the new serve's ID.
            var serve=lab.Trial.Report;
            lab.Trial.Begin(Drill.OverServe,true,0);
            for (int frame=0;frame<45;frame++) lab.Step(default);
            InputSystem.QueueStateEvent(keys,new KeyboardState());
            yield return null;
            lab.OpenFeedback();
            var currentId=lab.Dialog.TargetId;
            foreach (char c in "上一发的随挥") InputSystem.QueueTextEvent(keys,c);
            yield return null;
            Check(lab.Dialog.SwitchTarget() && lab.Dialog.TargetId!=currentId &&
                lab.Dialog.SwitchTarget() && lab.Dialog.TargetId==currentId &&
                lab.Dialog.SwitchTarget(),"choose a previous serve and return without restarting");
            string chosenServe=lab.Dialog.TargetId;
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftCtrl,Key.Enter));
            yield return null;
            lab.Dialog.Tick();
            lab.Dialog.Dispose();
            var stored=new ArchiveMenu();
            stored.Open(folder);
            var previousServe=stored.Selected;
            bool attribution=previousServe!=null && previousServe.Playable && previousServe.trialId==chosenServe &&
                previousServe.text=="上一发的随挥" && previousServe.telemetry.number==serve.number &&
                previousServe.telemetry.contactPoint==serve.contactPoint;
            if (attribution)
            {
                var priorTake=replay.Read(previousServe.path,chosenServe);
                attribution=priorTake.Contact>priorTake.Launch && priorTake.Count>45 &&
                    priorTake.Report.number==serve.number && priorTake.Report.contactPoint==serve.contactPoint;
            }
            Check(attribution && lab.Trial.WaitingServe && lab.Trial.Report.number!=serve.number &&
                File.ReadAllText(before[0])==original,"previous serve note and replay match");
            InputSystem.QueueStateEvent(keys,new KeyboardState());
            yield return null;
            lab.Trial.Begin(Drill.Short,true,.5f);
            for(int i=0;i<600;i++) lab.Step(default);
            Check(lab.StartReplay(),"miss");
            if (!replay.Active) yield break;
            replay.ToEvent();
            Check(replay.Contact<0 && replay.Time==replay.Landing && replay.Landing>0 &&
                replay.Report.drill=="DEF-001","landing on a miss");
            lab.StopReplay();
            if (note != null)
            {
                Check(lab.Retry(note.telemetry) && lab.Trial.Refeeding &&
                    lab.Trial.Ball.Velocity == note.telemetry.feedVelocity &&
                    lab.Trial.Player.Feet == note.telemetry.trialStart, "retry source");
                var saved = replay.Read(note.path,note.trialId);
                Check(CheckArticulatedTrack(lab.Trial,saved,replay.DisplayBody),
                    "archive resimulation, shoulder and digit interpolation");
            }
            Check(CheckLookRelease(lab),"camera return or mouse look after reception");
            Check(CheckServeView(lab),"jump toss heading or vertical tracking");
            // Optional read-only migration check, run on a local fixture folder.
            string archive = System.Environment.GetEnvironmentVariable("VOLLEY_TEST_NOTES");
            if (Directory.Exists(archive))
            {
                lab.Archive.Open(archive);
                int retries = 0, reviewed = 0;
                foreach (var item in lab.Archive.Records)
                {
                    if(item.Beach)continue;
                    var source = item.telemetry;
                    if (item.Playable)
                    {
                        Check(AuditInput(lab,replay.Read(item.path,item.trialId)), "input audit "+source.number);
                        reviewed++;
                    }
                    if (!lab.Retry(source) || lab.Trial.IsServe) continue;
                    Check(Vector3.Distance(lab.Trial.Ball.Position,source.feedOrigin)<.0001f &&
                          Vector3.Distance(lab.Trial.Ball.Velocity,source.feedVelocity)<.0001f &&
                          lab.Trial.Player.Feet == source.trialStart &&
                          lab.Trial.Report.randomSeed == source.randomSeed, "recorded feed setup");
                    retries++;
                }
                Debug.Log($"Input audit total: {reviewed}. Recorded feed checks: {retries}");
            }
            replayVerified = ok;
            Debug.Log("Replay check - inputs, frame, pose, feedback, resume, long toss and miss: "+ok);
        }
    }
}
