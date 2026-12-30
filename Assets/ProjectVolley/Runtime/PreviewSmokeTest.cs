using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    // Optional standalone check. All files go to a temporary location outside user feedback.
    public static partial class PreviewSmokeTest
    {
        internal static readonly string Scratch = Path.Combine(Application.temporaryCachePath,
            "feedback-check-" + Guid.NewGuid().ToString("N"));
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartCheck()
        {
            if (Application.isEditor ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-volleyCheck") < 0) return;
            var lab = UnityEngine.Object.FindAnyObjectByType<FeedPreview>();
            if (lab == null) { Application.Quit(1); return; }
            var args=Environment.GetCommandLineArgs();
            int guide=Array.IndexOf(args,"-guideCheck");
            int modes=Array.IndexOf(args,"-modeCheck");
            if(modes>=0 && modes+1<args.Length)
                lab.StartCoroutine(CheckModes(lab,args[modes+1]));
            else if (guide>=0 && guide+1<args.Length)
                lab.StartCoroutine(CheckGuide(lab,args[guide+1]));
            else if (Array.IndexOf(args,"-beachCheck")>=0)
                lab.StartCoroutine(BeachCourt.Check(lab));
            else lab.StartCoroutine(Check(lab));
        }

        private static IEnumerator CheckModes(FeedPreview lab,string folder)
        {
            Directory.CreateDirectory(folder);
            var keyboard=InputSystem.AddDevice<Keyboard>();
            var mouse=InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            keyboard.MakeCurrent();
            bool ok=true;
            IEnumerator Snapshot(string label)
            {
                // A hidden D3D window has no readable system backbuffer.
                // Sample the actual 3D backdrop and test IMGUI through input.
                yield return null;
                var target=RenderTexture.GetTemporary(1280,720,24);
                var saved=lab.view.targetTexture;
                try
                {
                    lab.view.targetTexture=target;
                    ok&=SaveFrame(lab.view,label+"-scene",folder);
                }
                finally
                {
                    lab.view.targetTexture=saved;
                    RenderTexture.ReleaseTemporary(target);
                }
            }
            IEnumerator Pointer(float x,bool pressed,float height=.22f)
            {
                var state=new MouseState{position=new Vector2(x*Screen.width,Screen.height*height)};
                if(pressed)state=state.WithButton(MouseButton.Left);
                InputSystem.QueueStateEvent(mouse,state);
                yield return null;
                lab.TickModes();
            }
            IEnumerator Press(Key key)
            {
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(key));
                yield return null;
                if(lab.Selecting)lab.TickModes();else lab.TickMenu();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
            }
            lab.ShowModes();
            yield return null;
            for(int i=0;i<18;i++){yield return null;lab.TickModes();}
            ok&=lab.MenuFrame>0 && lab.Selecting && !lab.InBeach;
            int frame=lab.MenuFrame;
            yield return Snapshot("menu");
            int hits=0;
            bool looped=false;
            for(int i=0;i<600;i++)
            {
                int before=lab.MenuFrame;
                lab.AdvanceMenu(.05f);
                hits=Math.Max(hits,lab.MenuHits);
                if(i==76 || i==143)yield return Snapshot("rally-"+i);
                if(lab.MenuFrame<before){looped=true;break;}
                if(i%36==0)yield return null;
            }
            ok&=looped && hits>=4 && !lab.Browsing && !lab.InBeach;
            Debug.Log($"Menu rally hits={hits} looped={looped}");
            frame=lab.MenuFrame;
            yield return Pointer(.25f,true,.80f);
            yield return Pointer(.25f,false,.80f);
            yield return Pointer(.5f,true);
            yield return Pointer(.5f,false);
            lab.AdvanceMenu(.025f);
            ok&=lab.Selecting && lab.MenuFrame>frame;
            yield return Pointer(.25f,true);
            yield return Pointer(.75f,false);
            ok&=lab.Selecting;
            yield return Pointer(.25f,true);
            yield return Pointer(.25f,false);
            ok&=lab.Browsing && !lab.Selecting;
            yield return Snapshot("training");
            yield return Press(Key.Escape);
            ok&=lab.Selecting;
            yield return Press(Key.RightArrow);
            for(int i=0;i<30;i++){yield return null;lab.TickModes();}
            yield return Snapshot("right");
            yield return Press(Key.Enter);
            ok&=lab.InBeach && !lab.Selecting;
            yield return Snapshot("beach");
            lab.ShowModes(true);
            yield return Pointer(.75f,true);
            yield return Pointer(.75f,false);
            ok&=lab.InBeach;
            lab.ShowModes();
            yield return Press(Key.F1);
            ok&=lab.Browsing;
            yield return Press(Key.Home);
            ok&=lab.Selecting;
            yield return Press(Key.F2);
            ok&=lab.InBeach;
            Debug.Log("Mode selection "+(ok ? "PASS" : "FAIL"));
            Application.Quit(ok ? 0 : 1);
        }

        // Opt-in render check. Uses a private preference and leaves the
        // normal motion review free of overlays. Compare identical views.
        private static IEnumerator CheckGuide(FeedPreview lab,string folder)
        {
            Directory.CreateDirectory(folder);
            var target=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32);
            target.antiAliasing=4;
            target.Create();
            lab.view.targetTexture=target;
            var t=lab.Trial;
            var guide=lab.Guide;
            bool ok=true;
            void Capture(string name,int expected)
            {
                lab.Present(0,true);
                guide.Show(t.Ball,t,false);
                int state=guide.State;
                Debug.Log($"Guide {name} visible={state} expected={expected} feet={t.Player.Feet} clock={t.Clock:F3}");
                ok &= state==expected && SaveFrame(lab.view,name,folder);
                if(state==0)return;
                guide.Toggle();
                guide.Show(t.Ball,t,false);
                ok &= !guide.Visible && SaveFrame(lab.view,name+"-off",folder);
                guide.Toggle();
            }
            yield return null;
            t.Begin(Drill.Left,true,0);
            for(int i=0;i<30;i++) lab.Step(default);
            Capture("left",1);
            lab.SwitchCamera();
            Capture("left-wide",1);
            for(int i=0;i<80;i++)lab.Step(new MotionInput{Move=i<56 ? Vector2.left : Vector2.zero});
            Capture("arrived-wide",2);
            lab.SwitchCamera();
            lab.SwitchCamera();
            Capture("arrived",2);
            for(int i=0;i<85;i++)lab.Step(new MotionInput{Pass=i==18});
            ok &= t.Report.passed;
            Capture("played",0);
            t.Begin(Drill.Front,true,0);
            for(int i=0;i<47;i++)lab.Step(default);
            Capture("front",2);
            t.Begin(Drill.Front,false,0);
            for(int i=0;i<47;i++)lab.Step(default);
            Capture("pro",0);
            // Replay the same 350 ms response with Y on and off, including
            // a short tap and the idle polls that follow it.
            TrialReport shown=null;
            foreach (bool enabled in new[] {true,false})
            {
                t.Begin(Drill.Spike,true,0);
                if (!enabled) guide.Toggle();
                for (int n=Mathf.RoundToInt(t.Remaining/TrainingTrial.Dt);n>=-40 && !t.Report.contacted;n--)
                {
                    if (n==116) Capture(enabled ? "attack-ready" : "attack-hidden",enabled ? 2 : 0);
                    if (n==102) Capture(enabled ? "attack-press" : "attack-press-hidden",enabled ? 2 : 0);
                    var input=TrainingTrial.AttackExample(n,false,true);
                    input.JumpDown=n==60;
                    input.JumpUp=n==58;
                    if (n<58) t.ClearLostPress();
                    lab.Step(input);
                    if (n==60)
                    {
                        guide.Show(t.Ball,t,false);
                        ok &= guide.State<=2;
                    }
                }
                var r=t.Report;
                ok &= r.passed && r.action=="扣球" && r.jumps==1 && r.presses==1;
                if (enabled) shown=r;
                else
                {
                    ok &= shown.jumpTime==r.jumpTime && shown.takeoffFeet==r.takeoffFeet &&
                        shown.contactTime==r.contactTime && shown.contactPoint==r.contactPoint &&
                        shown.outgoing==r.outgoing;
                    guide.Toggle();
                }
            }
            lab.view.targetTexture=null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            Debug.Log("Guide check "+(ok ? "PASS" : "FAIL"));
            Application.Quit(ok ? 0 : 2);
        }

        private static IEnumerator CheckKeyboardJump(FeedPreview lab, Keyboard keys)
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            var trial = lab.Trial;
            foreach (bool easy in new[] {true,false})
            foreach (var drill in new[] {Drill.Front,Drill.Spike,Drill.Block,Drill.JumpSet,Drill.JumpPower})
            {
                TrialReport tap = null;
                foreach (bool hold in new[] {false,true})
                {
                    trial.Begin(drill,easy,0);
                    if (trial.WaitingServe) lab.Step(new MotionInput {Pass=true});
                    // Press at the same instant in both modes. Only Easy waits
                    // for the final attacking step when given this early tap.
                    int lead = trial.IsAttack ? 75 : TrainingTrial.NetRelease;
                    for (int n=Mathf.RoundToInt(trial.Remaining/TrainingTrial.Dt); n>lead; n--)
                        lab.Step(trial.IsAttack ? TrainingTrial.AttackExample(n,false,easy) : default);
                    float start = trial.Clock;
                    bool ok = true;
                    bool run = trial.IsAttack;
                    var down = run ? new KeyboardState(Key.LeftShift,Key.W,Key.Space) : new KeyboardState(Key.Space);
                    var up = run ? new KeyboardState(Key.LeftShift,Key.W) : new KeyboardState();
                    // Poll on the press, a subsequent frame, after landing,
                    // and on release. Simulate intervening fixed ticks in batches.
                    foreach (int tick in new[] {0,1,160,161})
                    {
                        InputSystem.QueueStateEvent(keys,tick==0 || hold && tick<161 ? down : up);
                        var state = new MouseState();
                        if (drill==Drill.Block && tick<160) state=state.WithButton(MouseButton.Left);
                        InputSystem.QueueStateEvent(mouse,state);
                        yield return null;
                        MotionInput input = default;
                        FeedPreview.PollMotion(keys,mouse,ref input);
                        ok &= input.JumpDown==(tick==0) && input.JumpUp==(tick==0);
                        ok &= input.Pass==(drill==Drill.Block && tick==0);
                        lab.Step(input);
                        if (tick==1)
                        {
                            input.JumpDown=input.JumpUp=input.Pass=false;
                            for (int i=2; i<160; i++) lab.Step(input);
                        }
                    }
                    var r = trial.Report;
                    int delay = Mathf.RoundToInt((r.jumpTime-start)/TrainingTrial.Dt);
                    ok &= r.jumps==1 && r.jumpLanded && r.jumpHeight>0 && !trial.Player.Charging && !trial.Player.Pushing;
                    if (run) ok &= delay==(easy ? 38 : 11) && r.jumpHeight>.80f;
                    if (trial.IsSet) ok &= r.jumpHeight<=.40f;
                    if (hold) ok &= tap.jumpTime==r.jumpTime && tap.jumpHeight==r.jumpHeight &&
                        tap.takeoffFeet==r.takeoffFeet && tap.jumpLandingFeet==r.jumpLandingFeet;
                    else tap=r;
                    Debug.Log($"Keyboard jump {drill}/{r.mode} held={hold} ticks={delay} rise={r.jumpHeight:F2} ok={ok}");
                    replayVerified &= ok;
                }
            }
            InputSystem.RemoveDevice(mouse);
        }

        private static IEnumerator Check(FeedPreview lab)
        {
            // A hidden Windows player can skip presenting its swap chain. Give the camera
            // an explicit render target so verification also works without a visible window.
            var target = new RenderTexture(1152, 648, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 4;
            target.Create();
            lab.view.targetTexture = target;
            var keys = InputSystem.AddDevice<Keyboard>();
            keys.MakeCurrent();
            lab.OpenMenu(0);
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.DownArrow));
            yield return null;
            lab.TickMenu();
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Enter));
            yield return null;
            lab.TickMenu();
            bool menuWorks = lab.Trial.Drill == Drill.StepLeft;
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return null;
            lab.OpenMenu(0);
            lab.MenuChoice(0);
            lab.Trial.Begin(Drill.Front, true, 0);
            lab.Trial.Report.round = lab.Progress.Round;
            for (int i = 0; i < 152; i++)
                lab.Step(new MotionInput { Pass = i == 124 });
            lab.Present(0, true);
            yield return new WaitForEndOfFrame();
            bool first = SaveFrame(lab.view, "court");
            lab.SwitchCamera();
            yield return new WaitForEndOfFrame();
            bool second = SaveFrame(lab.view, "athlete");
            for (int i = 0; i < 13; i++) lab.Step(default);
            lab.SwitchCamera();
            yield return new WaitForEndOfFrame();
            bool third = SaveFrame(lab.view, "side");
            for (int i = 0; i < 500; i++) lab.Step(default);
            var r = lab.Trial.Report;
            bool hit = r.passed && r.landed && r.measuredAtSetter;
            Debug.Log("Smoke pass: " + lab.Trial.Snapshot("side",false));
            lab.OpenFeedback();
            const string note = "正面接球，手感偏轻。";
            foreach (char c in note) InputSystem.QueueTextEvent(keys, c);
            yield return null;
            yield return new WaitForEndOfFrame();
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.LeftCtrl, Key.Enter));
            yield return null;
            lab.Dialog.Tick();
            bool saved = !lab.Dialog.IsOpen && Directory.Exists(Scratch);
            if (saved)
            {
                var files = Directory.GetFiles(Path.Combine(Scratch,"Feedback"), "*.json");
                var content = files.Length == 1 ? File.ReadAllText(files[0]) : "";
                saved = content.Contains(note) && content.Contains("REC-001") && content.Contains("\"passed\":true");
            }
            lab.Progress.Reload();
            lab.Progress.Attempt(Drill.Front);
            saved &= lab.Progress.Count("REC-001") == 1 && lab.Progress.Tested("REC-001");
            lab.OpenMenu(0);
            lab.MenuChoice(-3);
            var history = new SkillProgress(Scratch);
            saved &= history.Round == 2 && history.Previous("REC-001") == 1 &&
                history.Count("REC-001") == 0 && !history.Tested("REC-001");
            lab.MenuChoice(SkillCatalog.Index(Drill.Dive));
            saved &= lab.Trial.Report.round == 2 && lab.Trial.Report.drill == "DEF-009";
            Debug.Log("Smoke text feedback saved: " + saved);
            lab.Dialog.Dispose();
            yield return ReplayCheck(lab, keys);
            yield return CheckKeyboardJump(lab,keys);
            InputSystem.RemoveDevice(keys);
            lab.Trial.Begin(Drill.Front, true, 4);
            for (int i = 0; i < 130; i++)
                lab.Step(new MotionInput { Move = Vector2.up, Sprint = true,
                    JumpDown = i == 52, JumpUp = i == 92 });
            lab.Present(0, true);
            bool airborne = SaveFrame(lab.view, "jump") && !lab.Trial.Player.Grounded;
            for (int i = 0; i < 85; i++) lab.Step(default);
            var jump = lab.Trial.Report;
            bool ran = airborne && jump.jumps == 1 && jump.jumpLanded && jump.jumpHeight > .52f &&
                       jump.jumpLandingFeet.z > jump.takeoffFeet.z;
            Debug.Log("Smoke approach jump: " + ran + " rise=" + jump.jumpHeight);
            Debug.Log("Smoke key selection: " + menuWorks);
            foreach (Drill drill in new[] {Drill.Dive, Drill.RollRight, Drill.Spike, Drill.SetHigh, Drill.Block})
            {
                lab.Trial.Begin(drill,true,0);
                int due = Mathf.RoundToInt(lab.Trial.Report.predictedTime / TrainingTrial.Dt);
                bool dive = lab.Trial.IsDive;
                bool block = drill == Drill.Block;
                int end = drill == Drill.RollRight ? due + 44 : due + 9;
                for (int i=0; i<end; i++)
                {
                    int n = due-i;
                    lab.Step(drill == Drill.Spike ? TrainingTrial.AttackExample(n,false,true)
                        : dive ? SkillExample(lab.Trial,i-1) : new MotionInput {
                        JumpDown = !lab.Trial.IsSet && n==84,
                        JumpUp = !lab.Trial.IsSet && n==TrainingTrial.NetRelease,
                        Pass = n==20,
                        Held = block && n<=20
                    });
                }
                lab.Present(0,true);
                SaveFrame(lab.view,drill.ToString());
                if (lab.Trial.Report.contacted && lab.StartReplay())
                {
                    var replay = lab.Replay;
                    replay.SeekFrame(end-1);
                    bool matches = MatchPose(lab.Trial.Body.Root,replay.DisplayBody);
                    replay.ToEvent();
                    replayVerified &= matches && replay.Report.drill == lab.Trial.Report.drill;
                    Debug.Log($"Replay check {drill}: pose={matches}, contact={replay.Contact:0.000}");
                    if (drill == Drill.Dive || drill == Drill.Spike || drill == Drill.Block)
                        replayVerified &= SaveFrame(lab.view,"replay-"+drill);
                    lab.StopReplay();
                }
                else
                {
                    Debug.LogError("Replay check missing for " + drill);
                    replayVerified = false;
                }
                lab.SwitchCamera();
                SaveFrame(lab.view,drill+"-pov");
                lab.SwitchCamera();
                lab.SwitchCamera();
            }
            yield return CaptureRigPreview(lab);
            lab.view.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            yield return new WaitForSeconds(0.65f);
            Debug.Log("Replay check complete: " + replayVerified);
            Application.Quit(first && second && third && hit && saved && ran && menuWorks && replayVerified ? 0 : 2);
        }

        private static bool SaveFrame(Camera camera, string name, string folder = null)
        {
            var target = camera.targetTexture;
            var previous = RenderTexture.active;
            camera.Render();
            RenderTexture.active = target;
            var frame = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            RenderTexture.active = previous;
            bool visible = false;
            var reference = frame.GetPixel(0, 0);
            for (int x = 0; x < frame.width && !visible; x += 50)
                visible = frame.GetPixel(x, frame.height / 2) != reference;
            // Parallel Easy / Pro checks need separate temporary images.
            string path = folder == null ? Path.Combine(Scratch, "volley-" + name + ".png") :
                Path.Combine(folder,name+".png");
            if (folder==null) Directory.CreateDirectory(Scratch);
            File.WriteAllBytes(path, frame.EncodeToPNG());
            UnityEngine.Object.Destroy(frame);
            Debug.Log("Saved frame " + path);
            return visible;
        }
    }
}
