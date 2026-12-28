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
                        if(g.Event=="二传")sets++;
                        if(g.Event=="一传")receives++;
                        if(contacts<=8){c.PresentLive(0,true);yield return null;save("manual"+contacts);}
                    }
                    if(i%360==0)yield return null;
                }
                if(!g.Rules.RallyOver)throw new InvalidOperationException("Manual rally failed");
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
            yield return Press(Key.Digit2);
            yield return Press(Key.Q);
            yield return Press(Key.R);
            yield return Press(Key.Enter);
            Require(c.Playing && !c.score.Quick && !c.game.Easy && c.score.Server==2,"start a Pro match");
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
            yield return Click();
            Require(c.game.Tossed,"first click");
            while(c.Playing && c.game.UntilServe>.24f)c.Step(default);
            yield return Click();
            while(c.Playing && !c.score.Live && c.game.Tick<500)c.Step(default);
            Require(c.score.Live && c.score.LastServe,"second click");
            Debug.Log("Beach controls PASS: F2, Pro, server, score, V, H, G, focus, C, Enter, Esc, mouse serve.");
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
            bool film=Array.IndexOf(args,"-beachFilm")>=0;
            int serial=0;
            IEnumerator RenderRun(BeachCourt court,int nr)
            {
                // Test-player export uses the real recording and camera controls.
                // Give the renderer a frame to skin the pose before reading pixels.
                court.Watch(nr,false);
                court.focus=0;
                court.lens=nr==0 ? 0 : 4;
                court.InitLens();
                for(int t=0;t<=court.point.End*120;t+=4)
                {
                    court.cursor=t*BeachMatch.Dt;
                    court.RenderReview();
                    yield return null;
                    CaptureShot("frame"+(serial++).ToString("D4"));
                }
                Debug.Log($"Beach film point={nr+1} count={serial}");
            }
            var c=lab.OpenBeach();
            var g=c.game;
            yield return null;
            CaptureShot("lobby");
            c.Start(true,348);
            int hits=0,attacks=0,longest=0,serves=0;
            var r=g.Rules;
            var debug=new System.Text.StringBuilder();
            int previous=0;
            for(int point=0;point<18;point++)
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
                        if(hits<18 || r.Swapped && hits<21)
                        {
                            c.cam=2;c.PresentLive(0,true);yield return null;CaptureShot("hit"+hits);
                            c.cam=0;c.PresentLive(0,true);yield return null;CaptureShot("eye"+hits);
                        }
                        hits++;
                    }
                    else if(g.Serving && g.Tossed && Mathf.Abs(g.UntilServe)<.025f || r.Live && Mathf.Abs(g.Until)<.021f)
                    {
                        int pick=g.Serving ? r.Server : g.Receiver;
                        var p=g.Players[pick];
                        debug.AppendLine($"  approach {pick} {p.action} at {g.Tick} gap={g.Gap(p):F3} ball={g.Ball.Position:F2} root={p.feet:F2} hand={c.rigs[pick].RightHand:F2}");
                    }
                    if(i%240==0)yield return null;
                }
                if(!r.RallyOver)throw new InvalidOperationException("Non-terminating point");
                debug.AppendLine($"point={point+1} {r.Reason} {r.Points(0)}-{r.Points(1)}");
                File.WriteAllText(Path.Combine(folder,"events.txt"),debug.ToString());
                longest=Math.Max(longest,g.Hits);
                c.PresentLive(0,true);
                Vector3 end=c.rigs[1].LeftHand;
                previous=r.Points(0)+r.Points(1);
                c.Watch(point,true);
                c.SeekMark(1);c.RenderReview();
                if(point==0 || point==3){yield return null;CaptureShot("clip"+point);}
                if(film && point<2)yield return RenderRun(c,point);
                c.Watch(0,false);
                c.SeekMark(1);c.RenderReview();
                if(c.point.marks.Count>0 && c.sample.tick!=c.point.frames[c.point.marks[0]].tick)
                    throw new InvalidOperationException("Seek");
                c.ReviewExit();
                if((end-c.rigs[1].LeftHand).magnitude>.0005f || r.Points(0)+r.Points(1)!=previous)
                    throw new InvalidOperationException("Score or pose changed in replay");
                if(r.MatchOver)break;
                c.Next();
            }
            bool ok=r.MatchOver && attacks>0 && longest>=4 && serves==g.PointNumber;
            Debug.Log($"Beach player check points={g.PointNumber} serves={serves} hits={hits} longest={longest} attacks={attacks} replay=true result={ok}");
            yield return Manual(c,CaptureShot);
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
