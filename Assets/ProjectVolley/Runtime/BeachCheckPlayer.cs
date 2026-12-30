using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        private static MotionInput Script(BeachMatch g)
        {
            MotionInput input=default;
            if(g.Serving)
            {
                input.Pass=g.Rules.Server==0 && (g.Tick==62 || g.Tossed && Mathf.Abs(g.UntilServe-.21f)<.0042f);
                return input;
            }
            var p=g.Players[0];
            var d=(g.Spot-p.feet)*g.Forward(0);
            var drift=p.velocity*g.Forward(0)*.115f;
            Vector3 want=g.Receiver==0 ? d-drift : new Vector3(-1.9f,0,-4.2f)-p.feet*g.Forward(0)-drift;
            if(g.Receiver==0 || g.Rules.LastTeam!=0 || g.Rules.Touches!=1)
            {
                input.Move=new Vector2(Mathf.Abs(want.x)>.25f ? Mathf.Sign(want.x):0,Mathf.Abs(want.z)>.25f ? Mathf.Sign(want.z):0);
                input.Sprint=BeachMatch.Flat(want).magnitude>1.5f;
            }
            if(g.Receiver==0)
            {
                bool hit=g.Need==BeachAction.Spike;
                input.JumpDown=hit && Mathf.Abs(g.Until-.73f)<.0042f;
                input.JumpUp=hit && Mathf.Abs(g.Until-.48f)<.0042f;
                input.Pass=Mathf.Abs(g.Until-(hit ? .21f : .15f))<.0042f;
            }
            return input;
        }

        private static IEnumerator Manual(BeachCourt c,Action<string> save)
        {
            var g=c.game;
            int contacts=0, attempts=0, serves=0, spikes=0, sets=0, receives=0;
            c.Start(false,9911);
            while(!g.Rules.MatchOver && g.PointNumber<32)
            {
                for(int i=0;i<120*80 && !g.Rules.RallyOver;i++)
                {
                    var input=Script(g);
                    if(input.Pass && (!g.Serving || g.Tossed))attempts++;
                    c.Step(input);
                    if(g.LastActor==0)
                    {
                        contacts++;
                        if(g.Event=="发球")serves++;
                        if(g.Event=="扣球")spikes++;
                        if(g.Event=="二传")
                        {
                            sets++;
                            if(g.Players[0].action==BeachAction.Set &&
                                Vector3.Angle(BeachMatch.Flat(c.eyes[0]*Vector3.forward),BeachMatch.Flat(g.Ball.Velocity))>10)
                                throw new InvalidOperationException("Player set view");
                        }
                        if(g.Event=="一传")receives++;
                        if(contacts<=8){c.PresentLive();yield return null;save("manual"+contacts);}
                    }
                    if(i%360==0)yield return null;
                }
                if(!g.Rules.RallyOver)throw new InvalidOperationException("Manual rally failed");
                c.ExportPoint("manual"+g.PointNumber);
                if(!g.Rules.MatchOver)c.Next();
            }
            Debug.Log($"Beach manual points={g.PointNumber} contacts={contacts} attempts={attempts} serves={serves} passes={receives} sets={sets} spikes={spikes} finished={g.Rules.MatchOver}");
            if(!g.Rules.MatchOver || serves==0 || contacts<=serves)throw new InvalidOperationException("Manual beach checks failed");
        }
        private static IEnumerator Keys(FeedPreview lab,BeachCourt c)
        {
            var keyboard=InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            var mouse=InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            IEnumerator Press(Key key)
            {
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(key));
                yield return null;
                c.Update();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
                c.Update();
            }
            void Require(bool ok,string test)
            {
                if(!ok)throw new InvalidOperationException("Beach input failed: "+test);
            }
            c.Close();
            lab.OpenMenu(0);
            InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.F2));
            yield return null;
            lab.TickMenu();
            Require(c.Visible && c.page==Page.Lobby,"menu to court");
            Require(lab.Guide.Enabled,"Easy guide default");
            yield return Press(Key.Y);
            Require(!lab.Guide.Enabled,"disable guide");
            yield return Press(Key.Y);
            Require(lab.Guide.Enabled,"enable guide");
            yield return Press(Key.Digit2);
            yield return Press(Key.Q);
            yield return Press(Key.R);
            yield return Press(Key.Enter);
            Require(c.Playing && !c.score.Quick && !c.game.Easy && c.score.Server==2,"start a Pro match");
            yield return Press(Key.Y);
            Require(!lab.Guide.Visible && lab.Guide.Enabled,"Pro leaves Easy preference alone");
            while(c.Playing && c.game.Tick<1440)c.Step(default);
            Require(c.page==Page.Result,"point");
            int us=c.score.Points(0),them=c.score.Points(1);
            yield return Press(Key.V);
            Require(c.Watching && !c.clip,"full replay");
            yield return Press(Key.H);
            Require(c.clip,"highlight");
            yield return Press(Key.G);
            Require(c.lens==1,"free");
            yield return Press(Key.Digit3);
            Require(c.focus==2 && c.lens==2,"opposing camera");
            yield return Press(Key.C);
            Require(c.paused,"scrub");
            yield return Press(Key.V);
            Require(c.page==Page.Result && us==c.score.Points(0) && them==c.score.Points(1),"score retained");
            yield return Press(Key.Enter);
            Require(c.Playing && c.game.PointNumber==2,"next");
            yield return Press(Key.Escape);
            Require(c.page==Page.Paused,"pause");
            yield return Press(Key.R);
            yield return Press(Key.R);
            yield return Press(Key.Enter);
            Require(c.Playing && c.score.Server==0,"player opens");
            IEnumerator Click()
            {
                InputSystem.QueueStateEvent(mouse,new MouseState().WithButton(MouseButton.Left));
                yield return null;
                c.Update();
                InputSystem.QueueStateEvent(mouse,new MouseState());
                yield return null;
                c.Update();
                c.Step(c.pending);
                c.pending=default;
            }
            c.Capture(true);
            yield return Click();
            Require(c.game.Tossed,"first click after cursor capture");
            while(c.Playing && c.game.UntilServe>.24f)c.Step(default);
            yield return Click();
            while(c.Playing && !c.score.Live && c.game.Tick<500)c.Step(default);
            Require(c.score.Live && c.score.LastServe,"second click");
            Debug.Log("Beach controls PASS: F2, Pro, server, score, V, H, G, focus, C, Enter, Esc, mouse serve.");
        }

        // Isolated player test. Inject sample buffers after the microphone
        // boundary so CI never requests or records a real audio device.
        private static IEnumerator Notes(FeedPreview lab,BeachCourt c,string folder)
        {
            var d=lab.Dialog;
            var list=lab.Archive;
            var keyboard=InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            void Pump()
            {
                if(d.IsOpen)d.Tick();
                else if(list.Visible && !c.InArchive)list.Tick(lab);
                else c.Update();
            }
            IEnumerator Press(Key key)
            {
                InputSystem.QueueStateEvent(keyboard,d.IsOpen && key==Key.Enter ?
                    new KeyboardState(Key.LeftCtrl,Key.Enter) : new KeyboardState(key));
                yield return null;
                Pump();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());
                yield return null;
                Pump();
            }
            void Check(bool ok,string key)
            {
                if(!ok)throw new InvalidOperationException("Beach notes: "+key);
            }
            int sequence=0;
            void Voice()
            {
                // Four distinguishable synthetic notes. File counts alone
                // cannot tell a duplicated take from four independent ones.
                var tone=new float[1600];
                int n=++sequence;
                tone[61*n]=n/8f;
                d.AddVoice(new FeedbackStore.Voice(tone,1,16000));
            }
            c.Start(true,348);
            while(c.Playing && c.game.Tick<9000)c.Step(default);
            c.FinishTail();
            c.cam=0;c.PresentLive();
            var one=c.tape.Current;
            var eye=c.view.transform.rotation;
            yield return Press(Key.B);
            Check(d.IsOpen && d.TargetId==one.id,"B at result");
            Voice();Voice();
            yield return Press(Key.Enter);
            Check(!d.IsOpen && Directory.GetFiles(d.folder,"*.wav").Length==2,"two recordings");
            yield return Press(Key.L);
            yield return Press(Key.Enter);
            Check(c.InArchive && c.paused && c.lens==4 && c.cursor==one.End &&
                Quaternion.Angle(eye,c.view.transform.rotation)<.1f,"result camera");
            yield return Press(Key.V);
            yield return Press(Key.L);
            yield return Press(Key.Enter);
            while(c.Playing && c.game.Tick<9000)c.Step(default);
            c.PresentLive();
            var two=c.tape.Current;
            Check(two.id!=one.id && one.file>=0,"earlier rally in temporary stream");
            yield return Press(Key.H);
            yield return Press(Key.LeftBracket);
            yield return Press(Key.G);
            c.cursor=Mathf.Min(c.to-.01f,c.from+.5161f);
            c.freePos=new Vector3(-4.2f,2.4f,-4.1f); c.freePitch=8;c.freeYaw=37;
            c.RenderReview();
            var v=c.Observation(one);
            Check(v.clip && v.fraction>0 && v.fraction<1 && !v.paused,"subframe");
            var hands=new Vector3[4];
            for(int i=0;i<4;i++)hands[i]=c.rigs[i].RightHand;
            yield return Press(Key.B);
            Check(c.paused && d.TargetId==one.id && c.cursor==v.time,"freeze on B");
            Voice();yield return Press(Key.Enter);
            yield return Press(Key.Digit2);
            yield return Press(Key.L);
            var note=list.Selected;
            Check(note.trialId==one.id && note.voiceCount==3 && note.voiceNumber==3,"voice index");
            yield return Press(Key.Enter);
            Check(one.openingDraw==0 && two.openingDraw>one.openingDraw &&
                c.point.openingDraw==one.openingDraw && c.point.seed==one.seed,"saved random cursor");
            Check(c.InArchive && c.paused && c.cursor==v.time && c.lens==1 && c.clip &&
                Vector3.Distance(c.view.transform.position,v.position)<.0001f &&
                Quaternion.Angle(c.view.transform.rotation,v.rotation)<.1f && c.view.fieldOfView==v.fov &&
                Vector3.Distance(c.ball.position,v.ball)<.0001f,"restore prior camera and ball");
            for(int i=0;i<4;i++) Check(Vector3.Distance(c.rigs[i].RightHand,hands[i])<.0002f,"player "+i);
            Check(one.poses.Count==0,"point still in memory");
            Check(c.point.inputs.Count==one.inputs.Count && c.point.frames.Count==one.frames.Count,"whole point");
            c.Seek(0);
            yield return Press(Key.C);
            var firstMark=one.frames[one.marks[0]];
            var observedHit=c.Observation(c.point);
            Check(c.paused && Mathf.Abs(c.cursor-firstMark.MarkTime)<.00001f &&
                Vector3.Distance(c.ball.position,firstMark.impact.point)<.0001f,"subtick in archive");
            yield return Press(Key.B);
            Voice();yield return Press(Key.Enter);
            yield return Press(Key.V);
            yield return Press(Key.L);
            Check(c.Watching && !c.InArchive && c.focus==1 && c.cursor==v.time && c.point==one,"return to match review");
            yield return Press(Key.V);
            Check(c.tape.Current==two && c.page==Page.Result,"latest result intact");
            c.Close();
            list.Open(d.folder);
            Check(list.Selected.voiceCount==4 && Directory.GetFiles(d.folder,"*.jsonl.gz").Length==4,"append from saved");
            int seen=0;
            foreach(var saved in list.Records)
            {
                if(saved.trialId!=one.id || string.IsNullOrEmpty(saved.audioFile))continue;
                int n=saved.voiceNumber;
                var bytes=File.ReadAllBytes(Path.Combine(d.folder,saved.audioFile));
                Check(n>=1 && n<=4 && (seen&(1<<n))==0 && bytes.Length==3244 &&
                    BitConverter.ToInt16(bytes,44+2*61*n)==Mathf.RoundToInt(n/8f*32767) &&
                    Path.ChangeExtension(saved.audioFile,"jsonl.gz")==saved.trajectoryFile,"voice payload order");
                seen|=1<<n;
            }
            Check(seen==30,"distinct voices");
            yield return Press(Key.Enter);
            Check(c.InArchive && c.Visible && c.point.id==one.id,"reload after teardown");
            Check(Mathf.Abs(c.cursor-observedHit.time)<.00001f &&
                Vector3.Distance(c.ball.position,observedHit.ball)<.0001f,"restored impact");
            yield return Press(Key.V);
            Check(!c.Visible && list.Visible,"return to indoor");
            lab.CloseArchive();
            c.Open();
            c.first=0;
            c.Start(false,827);
            while(c.Playing && c.game.Tick<1000)c.Step(default);
            for(int j=0;j<51;j++)c.CoastStep(true);
            c.cam=1;c.PresentLive();
            float beforeEnd=c.game.Clock;
            yield return Press(Key.B);
            InputSystem.QueueTextEvent(keyboard,'x');
            yield return null;
            yield return Press(Key.Enter);
            yield return Press(Key.L);
            yield return Press(Key.Enter);
            Check(c.InArchive && c.point.marks.Count==0 && c.point.id!=one.id &&
                list.Selected.text=="x" && c.cursor==beforeEnd && c.point.End>beforeEnd+1.5f,"zero-touch timeout and text");
            yield return Press(Key.V);
            yield return Press(Key.L);
            Debug.Log("Beach feedback PASS: result, 4 WAV, historic highlight, subframe, 4 actors, free lens, saved replay, teardown, timeout text. "+d.folder);
            File.WriteAllText(Path.Combine(folder,"notes-path.txt"),d.folder);
            InputSystem.RemoveDevice(keyboard);
        }

        internal static IEnumerator Check(FeedPreview lab)
        {
            var args=Environment.GetCommandLineArgs();
            var folder=args[Array.IndexOf(args,"-beachCheck")+1];
            Directory.CreateDirectory(folder);
            var screen=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32){antiAliasing=2};
            screen.Create();
            lab.view.targetTexture=screen;
            yield return null;
            var photo=new Texture2D(1280,720,TextureFormat.RGB24,false);
            void CaptureShot(string key)
            {
                lab.view.Render();
                RenderTexture.active=screen;
                photo.ReadPixels(new Rect(0,0,1280,720),0,0);
                photo.Apply();
                File.WriteAllBytes(Path.Combine(folder,key+".png"),photo.EncodeToPNG());
                RenderTexture.active=null;
            }
            void SaveSmall(string key)
            {
                lab.view.Render();
                var small=RenderTexture.GetTemporary(768,432,0,RenderTextureFormat.ARGB32);
                Graphics.Blit(screen,small);
                RenderTexture.active=small;
                var buf=new Texture2D(768,432,TextureFormat.RGB24,false);
                buf.ReadPixels(new Rect(0,0,768,432),0,0);
                buf.Apply();
                File.WriteAllBytes(Path.Combine(folder,key+".jpg"),buf.EncodeToJPG(90));
                UnityEngine.Object.Destroy(buf);
                RenderTexture.active=null;
                RenderTexture.ReleaseTemporary(small);
            }
            bool film=Array.IndexOf(args,"-beachFilm")>=0;
            bool scout=Array.IndexOf(args,"-beachScout")>=0;
            // One low-resolution contact sheet source per live action plus
            // off-ball approach and recovery samples across the full game.
            IEnumerator SampleRally(BeachCourt court,int index)
            {
                court.Watch(index,false);
                var ticks=new System.Collections.Generic.SortedSet<int>();
                for(int tick=0;tick<court.point.decision;tick+=36)ticks.Add(tick);
                foreach(int mark in court.point.marks)
                    for(int offset=-20;offset<=20;offset+=10)ticks.Add(court.point.frames[mark].tick+offset);
                foreach(int t in ticks)
                {
                    if(t<0)continue;
                    court.cursor=t*BeachMatch.Dt;
                    court.RenderReview();
                    yield return null;
                    SaveSmall($"r{index+1:00}-{t:0000}");
                }
                // Pair the wide view with both sides at the *actual* instant
                // of contact. File keys use the ending physics tick.
                Directory.CreateDirectory(Path.Combine(folder,"contact"));
                foreach(int mark in court.point.marks)
                {
                    var frame=court.point.frames[mark];
                    if(!frame.HasImpact)throw new InvalidOperationException("Missing contact sample");
                    court.cursor=frame.MarkTime;court.RenderReview();
                    var body=court.rigs[frame.actor].Body.Root;
                    var aim=court.sample.ball-body.forward*.105f;
                    foreach(int side in new[]{-1,1})
                    {
                        var pos=aim+body.right*(1.32f*side)+body.forward*.44f+Vector3.up*.22f;
                        court.Look(pos,aim,47);
                        yield return null;
                        CaptureShot($"contact/r{index+1:00}-{frame.tick:0000}-{frame.actor}-{(side>0?"R":"L")}");
                    }
                }
                // Record the legs even when a dive misses the ball. Fix each
                // camera in court space so a sliding foot stays measurable.
                Directory.CreateDirectory(Path.Combine(folder,"support"));
                var frames=court.point.frames;
                int[] after={0,0,0,0};
                int turnAt=0,turnActor=0,closeAt=0,closeActor=0;
                float fastest=0,closest=1.3f;
                for(int j=1;j<frames.Count;j++)
                {
                    var f=frames[j];
                    for(int id=0;id<4;id++)
                    {
                        var a=f.actors[id];
                        if(a.action=="Dive" && a.age>=0 && f.tick>=after[id])
                        {
                            after[id]=f.tick+168;
                            yield return Support(j,id,"dive");
                        }
                        if(id%2==0)
                        {
                            float gap=Vector3.Distance(a.feet,f.actors[id+1].feet);
                            if(gap<closest){closest=gap;closeActor=id;closeAt=j;}
                        }
                        if(a.action!="Ready" || a.feet.y>0 || f.tick>court.point.decision)continue;
                        var before=frames[Mathf.Max(0,j-12)].actors[id];
                        float yaw=Mathf.Abs(Mathf.DeltaAngle(before.yaw,a.yaw));
                        if(yaw>fastest){fastest=yaw;turnAt=j;turnActor=id;}
                    }
                }
                if(closest<1.3f)yield return Support(closeAt,closeActor,"pair");
                if(fastest>15)yield return Support(turnAt,turnActor,"turn");

                IEnumerator Support(int mark,int id,string scene)
                {
                    var f=frames[mark];
                    int at=f.tick;
                    var a=f.actors[id];
                    var origin=a.feet;
                    var forward=BeachMatch.Face(a.yaw);
                    if(scene=="pair")
                    {
                        var other=f.actors[id+1].feet;
                        forward=BeachMatch.Flat(other-origin).normalized;
                        origin=(origin+other)/2;
                    }
                    var centre=BeachMatch.Flat(origin)+Vector3.up*.65f;
                    if(scene=="dive")centre+=forward*.29f;
                    var right=Vector3.Cross(Vector3.up,forward);
                    for(int side=0;side<2;side++)
                    {
                        var offset=side==0 ? right*2.8f+forward*.36f : -forward*2.5f-right*.86f;
                        if((centre+offset).z*origin.z<0)offset=-offset;
                        for(int offsetTick=-24;offsetTick<=24;offsetTick+=4)
                        {
                            int t=at+offsetTick;
                            if(t<0 || t>frames[frames.Count-1].tick)continue;
                            court.cursor=t*BeachMatch.Dt;court.RenderReview();
                            court.Look(centre+offset+Vector3.up*(side==0 ? .035f : .42f),centre,53);
                            yield return null;
                            SaveSmall($"support/r{index+1:00}-{scene}-{id}-{at:0000}-{side}-{t:0000}");
                        }
                    }
                }
            }
            int serial=0;
            IEnumerator RenderRun(BeachCourt court,int nr)
            {
                // Test-player export uses the real recording and camera controls.
                // Give the renderer a frame to skin the pose before reading pixels.
                court.Watch(nr,false);
                var hit=court.point.frames.Find(v=>v.action=="二传" && v.last==0);
                if(hit.tick==0)yield break;
                court.focus=hit.last;
                foreach(int type in new[]{0,2,4})
                {
                    court.lens=type;
                    court.InitLens();
                    if(type==2)
                    {
                        court.freeYaw=19;court.freePitch=10;
                        court.distance=3.4f;
                    }
                    int start=type==0 ? -183 : -131;
                    int end=type==0 ? 189 : 109;
                    for(int i=start;i<=end;i+=type==0?4:2)
                    {
                        court.cursor=(hit.tick+i)*BeachMatch.Dt;
                        court.RenderReview();
                        yield return null;
                        CaptureShot("frame"+(serial++).ToString("D4"));
                    }
                    Debug.Log($"Beach film point={court.point.number} tick={hit.tick} lens={type} count={serial}");
                }
            }
            var c=lab.OpenBeach();
            if(Array.IndexOf(args,"-beachPilot")>=0)
            {
                yield return c.Pilot(folder,CaptureShot);
                Application.Quit(0);
                yield break;
            }
            var g=c.game;
            yield return null;
            CaptureShot("lobby");
            c.auditDirectory=Path.Combine(folder,"audit");
            Directory.CreateDirectory(c.auditDirectory);
            if(Array.IndexOf(args,"-beachChase")>=0)
            {
                // A failed scenario still needs its replay, and must not
                // strand the diagnostic player before the remaining cases.
                var errors=new System.Collections.Generic.List<string>();
                yield return c.CheckChase(folder,SaveSmall,errors.Add);
                if(errors.Count==0)Debug.Log("Beach boundary PASS");
                else Debug.LogError("Beach boundary failures "+string.Join(", ",errors));
                c.Close();
                Application.Quit(errors.Count==0 ? 0 : 1);
                yield break;
            }
            if(Array.IndexOf(args,"-beachStandard")>=0)
            {
                c.quick=false;
                int seed=348;
                string value=Environment.GetEnvironmentVariable("VOLLEY_STANDARD_SEED");
                if(!string.IsNullOrEmpty(value))seed=int.Parse(value);
                c.Start(true,seed);
                var rules=g.Rules;
                int total=0;
                while(!rules.MatchOver && g.PointNumber<=240)
                {
                    int before=rules.Points(0)+rules.Points(1);
                    for(int tick=0;tick<120*100 && !rules.RallyOver;tick++)c.Step(default);
                    if(!rules.RallyOver || rules.Points(0)+rules.Points(1)!=before+1)
                        throw new InvalidOperationException("Standard point did not award one point");
                    int decided=g.Tick,count=g.Hits;
                    c.ExportPoint("match"+g.PointNumber.ToString("D3"));
                    if(g.Tick!=decided+TailTicks || count!=g.Hits ||
                        rules.Points(0)+rules.Points(1)!=before+1)
                        throw new InvalidOperationException("Standard tail");
                    total+=count;
                    if(rules.SetOver)Debug.Log($"Beach standard set={rules.SetNumber} {rules.Points(0)}-{rules.Points(1)}");
                    if(!rules.MatchOver)c.Next();
                    yield return null;
                }
                if(!rules.MatchOver || rules.Sets(rules.MatchWinner)!=2)
                    throw new InvalidOperationException("Standard match unfinished");
                Debug.Log($"Beach standard PASS seed={seed} points={g.PointNumber} contacts={total} sets={rules.Sets(0)}-{rules.Sets(1)}");
                c.Close();
                Application.Quit(0);
                yield break;
            }
            yield return c.CheckSteering();
            if(Array.IndexOf(args,"-beachInputs")>=0)
            {
                c.Close();
                Application.Quit(0);
                yield break;
            }
            if(scout)yield return c.CheckReception(folder);
            c.Lobby();
            c.Start(true,348);
            int hits=0,attacks=0,longest=0,serves=0;
            int steps=0,landings=0,drops=0,rebounds=0;
            if(scout)c.sandSound.ExportSamples(Path.Combine(folder,"sounds"));
            var cues=new System.Text.StringBuilder("point,tick,actor,cue,gain,pan,pitch\n");
            var sounds=new System.Text.StringBuilder(cues.ToString());
            c.sandSound.Log=(tick,id,cue,gain,pan,pitch)=>
            {
                sounds.AppendLine(FormattableString.Invariant($"{g.PointNumber},{tick},{id},{cue},{gain:F5},{pan:F5},{pitch:F5}"));
                if(cue>=8)return;
                if(cue<4)steps++;
                if(cue==6)landings++;
                if(cue==7)drops++;
                cues.AppendLine(FormattableString.Invariant($"{g.PointNumber},{tick},{id},{cue},{gain:F5},{pan:F5},{pitch:F5}"));
            };
            var r=g.Rules;
            var debug=new System.Text.StringBuilder();
            int previous=0;
            for(int point=0;point<48;point++)
            {
                for(int i=0;i<120*75 && !r.RallyOver;i++)
                {
                    c.Step(default);
                    if(g.Event!=null && g.LastActor>=0)
                    {
                        if(g.Hits==1)serves++;
                        var p=g.Players[g.LastActor];
                        if(p.action==BeachAction.Spike) attacks++;
                        debug.AppendLine($"{point+1},{g.Tick},{g.Hits},{g.Event},{g.LastActor},{g.Gap(p):F3},{g.Ball.Position:F3},{p.feet:F3}");
                        if(g.Event=="二传")
                        {
                            int id=g.LastActor;
                            var rig=c.rigs[id];
                            var line=BeachMatch.Flat(g.Ball.Velocity);
                            float Error(Vector3 dir) => Vector3.Angle(BeachMatch.Flat(dir),line);
                            debug.AppendLine(FormattableString.Invariant($"set,{point+1},{g.Tick},{p.action},{id},{p.yaw:F2},{Error(BeachMatch.Face(p.yaw)):F2},{Error(rig.Body.Root.forward):F2},{Error(c.eyes[id]*Vector3.forward):F2},{g.SetLook(id):F2},{rig.Head:F3},{rig.LeftHand:F3},{rig.RightHand:F3},{g.Ball.Velocity:F3}"));
                        }
                        if(hits<18 || r.Swapped && hits<21)
                        {
                            c.cam=2;c.PresentLive();yield return null;CaptureShot("hit"+hits);
                            c.cam=0;c.PresentLive();yield return null;CaptureShot("eye"+hits);
                        }
                        hits++;
                    }
                    else if(g.Serving && g.Tossed && Mathf.Abs(g.UntilServe)<.025f || r.Live && Mathf.Abs(g.Until)<.021f)
                    {
                        int pick=g.Serving ? r.Server : g.Receiver;
                        // A deflection can leave no assigned receiver. Skip only the
                        // approach log, keeping the step, yields and replay checks intact.
                        if((uint)pick<(uint)g.Players.Length)
                        {
                            var p=g.Players[pick];
                            debug.AppendLine($"  approach {pick} {p.action} at {g.Tick} gap={g.Gap(p):F3} ball={g.Ball.Position:F2} root={p.feet:F2} hand={c.rigs[pick].RightHand:F2}");
                        }
                    }
                    if(i%240==0)yield return null;
                }
                if(!r.RallyOver)throw new InvalidOperationException("Non-terminating point");
                debug.AppendLine($"point={point+1} {r.Reason} {r.Points(0)}-{r.Points(1)}");
                File.WriteAllText(Path.Combine(folder,"events.txt"),debug.ToString());
                longest=Math.Max(longest,g.Hits);
                int decided=g.Tick,contacts=g.Hits;
                int awarded=r.Points(0)+r.Points(1);
                var where=g.Ball.Position;
                float peak=where.y;
                while(c.Coasting)
                {
                    c.CoastStep(true);
                    peak=Mathf.Max(peak,g.Ball.Position.y);
                }
                if(peak>where.y+.015f && (g.Ball.Position-where).magnitude>.05f)rebounds++;
                if(g.Tick!=decided+TailTicks || g.Hits!=contacts || r.Points(0)+r.Points(1)!=awarded ||
                    c.tape.Current.decision!=decided || c.tape.Current.frames[c.tape.Current.frames.Count-1].tick!=g.Tick)
                    throw new InvalidOperationException("Post-point motion changed the decision");
                c.PresentLive();
                c.ExportPoint("auto"+(point+1));
                Vector3 end=c.rigs[1].LeftHand;
                previous=r.Points(0)+r.Points(1);
                c.Watch(point,true);
                c.SeekMark(1);c.RenderReview();
                if(point==0 || point==3){yield return null;CaptureShot("clip"+point);}
                if(scout)yield return SampleRally(c,point);
                if(film && serial==0)yield return RenderRun(c,point);
                if(film && point==0)
                {
                    c.Watch(0,false);
                    for(int i=-192;i<=TailTicks;i+=4)
                    {
                        c.cursor=(decided+i)*BeachMatch.Dt;
                        c.RenderReview();
                        var aim=Vector3.Lerp(where,c.sample.ball,.42f)+Vector3.up*.83f;
                        c.Look(where+new Vector3(4.8f,2.1f,-3.4f),aim,54);
                        yield return null;
                        CaptureShot("tail"+((i+192)/4).ToString("D4"));
                    }
                    Debug.Log($"Beach tail film point=1 decision={decided}");
                }
                c.Watch(0,false);
                c.SeekMark(1);c.RenderReview();
                if(c.point.marks.Count>0)
                {
                    var first=c.point.frames[c.point.marks[0]];
                    if(Mathf.Abs(c.cursor-first.MarkTime)>.00001f || c.sample.hits!=first.hits ||
                        c.sample.actor!=first.actor || !first.HasImpact ||
                        Vector3.Distance(c.sample.ball,first.impact.point)>.001f)
                        throw new InvalidOperationException("Seek missed the contact");
                }
                // Validate every player's mark, including half-step rebounds
                // and random access after poses have been spilled to disk.
                c.Watch(point,false);
                foreach(var b in c.point.secondary)
                {
                    c.Seek(b.Time); c.RenderReview();
                    if(Vector3.Distance(c.sample.ball,b.point)>.001f)
                        throw new InvalidOperationException($"Secondary playback {point}/{b.tick}");
                }
                foreach(int j in c.point.marks)
                {
                    var contact=c.point.frames[j];
                    float at=contact.MarkTime;
                    if(at>0 && at<c.point.End && c.point.StepTime(at,-1)<at &&
                        (c.point.NextMark(c.point.NextMark(at,-1),1)!=at ||
                         c.point.NextMark(c.point.NextMark(at,1),-1)!=at))
                        throw new InvalidOperationException($"Substep playback {point}/{j}");
                    c.Seek(contact.MarkTime);c.RenderReview();
                    if(!contact.HasImpact || j==0 || c.point.frames[j-1].tick!=contact.tick-1 ||
                        c.sample.actor!=contact.actor || c.sample.hits!=contact.hits ||
                        Vector3.Distance(c.sample.ball,contact.impact.point)>.001f)
                        throw new InvalidOperationException($"Contact playback {point}/{j} {contact.action}");
                }
                c.ReviewExit();
                if((end-c.rigs[1].LeftHand).magnitude>.0005f || r.Points(0)+r.Points(1)!=previous)
                    throw new InvalidOperationException("Score or pose changed in replay");
                if(r.MatchOver)break;
                c.Next();
            }
            if(film && serial==0)throw new InvalidOperationException("Missing setter");
            c.sandSound.Log=null;
            File.WriteAllText(Path.Combine(folder,"sand.csv"),cues.ToString());
            File.WriteAllText(Path.Combine(folder,"sounds.csv"),sounds.ToString());
            Debug.Log($"Beach sand steps={steps} landings={landings} drops={drops} rebounds={rebounds} postTicks={TailTicks}");
            if(steps==0 || landings==0 || drops==0 || rebounds==0)throw new InvalidOperationException("Sand or follow-through");
            bool ok=r.MatchOver && attacks>0 && longest>=4 && serves==g.PointNumber;
            Debug.Log($"Beach player check points={g.PointNumber} serves={serves} hits={hits} longest={longest} attacks={attacks} replay=true result={ok}");
            yield return Manual(c,CaptureShot);
            yield return Notes(lab,c,folder);
            yield return Keys(lab,c);
            c.Close();
            lab.OpenMenu(0);
            yield return null;
            lab.view.targetTexture=null;screen.Release();
            UnityEngine.Object.Destroy(photo);
            Application.Quit(ok?0:1);
        }
    }
}
