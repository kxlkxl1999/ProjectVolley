using System;
using System.IO;
using System.Collections;
using UnityEngine;

namespace ProjectVolley
{
    public static partial class PreviewSmokeTest
    {
        // Optional in the already isolated -volleyCheck player. Capture live player
        // vision through Present(), then inspect the exact same tick in the replay.
        private static IEnumerator CaptureRigPreview(FeedPreview lab)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-rigPreview");
            if (at < 0 || !lab.Testing) yield break;
            bool priorChecks = replayVerified;
            replayVerified = false;
            bool ok = true;
            var trial = lab.Trial;
            int priorCamera = trial.CameraIndex;
            try
            {
                if (at+1 >= args.Length) throw new ArgumentException("Supply a folder after -rigPreview.");
                string folder = Path.GetFullPath(args[at+1]);
                Directory.CreateDirectory(folder);
                string frames = Path.Combine(folder,"motion");
                bool powerOnly = Array.IndexOf(args,"-powerMotion") >= 0;
                bool motion = powerOnly || Array.IndexOf(args,"-rigMotion") >= 0;
                if (motion) Directory.CreateDirectory(frames);
                int serial = 0;
                var camera = lab.view;
                int sample = Array.IndexOf(args,"-auditMotion");
                bool suite = Array.IndexOf(args,"-auditSuite") >= 0;
                bool gait = Array.IndexOf(args,"-auditGait") >= 0;
                if (suite || gait || sample >= 0 && sample+1 < args.Length)
                {
                    string cuts = sample >= 0 && sample+1 < args.Length ? args[sample+1] : "";
                    yield return CaptureInputMotion(lab,frames,MotionCuts(cuts,suite,gait));
                    replayVerified = priorChecks;
                    yield break;
                }
                void Shot(string name)
                {
                    bool visible=SaveFrame(camera,name,folder);
                    if(!visible)Debug.LogError("Blank rig view: "+name);
                    ok &= visible;
                }
                void Angle(string name, Vector3 focus, Vector3 offset, float fov)
                {
                    camera.transform.position = focus + trial.Body.Root.TransformDirection(offset);
                    camera.transform.LookAt(focus);
                    camera.fieldOfView = fov;
                    Shot(name);
                }

                trial.CameraIndex = 1;
                trial.Begin(Drill.Front,true,1);
                lab.Present(0,true);
                yield return new WaitForEndOfFrame();
                var head = trial.Body.Root.Find("Head").position;
                Angle("portrait", head-Vector3.up*.025f, new Vector3(.29f,.062f,1.02f),31);
                Angle("face", head, new Vector3(0,.012f,.87f),32);
                Angle("uniform", head-Vector3.up*.65f, new Vector3(1.55f,.30f,3.05f),37);
                Angle("back", head-Vector3.up*.65f, new Vector3(-1.37f,.45f,-3.08f),37);
                Angle("gym", new Vector3(.5f,1.67f,0), new Vector3(6.2f,3.7f,-12.5f),58);
                Angle("huddle", head-Vector3.up*.32f, new Vector3(1.01f,.041f,1.34f),39);
                bool netMotion=Array.IndexOf(args,"-netMotion")>=0;
                Vector3 before=camera.transform.position;
                Quaternion orientation=camera.transform.rotation;
                string unchanged=trial.Snapshot("before",false);
                lab.MenuChoice(SkillMenu.Inspect);
                yield return new WaitForEndOfFrame();
                Shot("club");
                if(netMotion)
                {
                    string turn=Path.Combine(folder,"Player");
                    Directory.CreateDirectory(turn);
                    for(int j=0;j<180;j++)
                    {
                        lab.Showcase.Preview(j/179f);
                        yield return new WaitForEndOfFrame();
                        ok &= SaveFrame(camera,j.ToString("D3"),turn);
                    }
                }
                lab.Showcase.Close(trial.Ball.Net);
                ok &= (before-camera.transform.position).sqrMagnitude<1e-7f &&
                    Quaternion.Angle(orientation,camera.transform.rotation)<.05f &&
                    unchanged==trial.Snapshot("before",false);
                Debug.Log("Ink preview: restored player and camera="+ok);
                foreach(var drill in new[]{ Drill.NetDrive, Drill.TapeDrop })
                {
                    trial.CameraIndex=2;
                    trial.Begin(drill,false,.55f);
                    float peak=0;
                    int atPeak=0;
                    for (int step=0;step<270;step++)
                    {
                        lab.Step(default);
                        lab.Present(TrainingTrial.Dt);
                        if(lab.NetView.MaxTravel>peak) { peak=lab.NetView.MaxTravel; atPeak=step; }
                    }
                    string title=drill.ToString();
                    Debug.Log($"Net test {title}: peak={peak:F4} m, hits={trial.Ball.NetHits}, tick={atPeak}, feet={trial.Player.Feet:F2}");
                    if(peak<.025f || trial.Ball.NetHits==0 || !lab.StartReplay())
                    {
                        Debug.LogError("Missing net reaction in "+title);
                        ok=false;
                        continue;
                    }
                    var review=lab.Replay;
                    review.ToNet();
                    int first=Mathf.RoundToInt(review.FirstNet/TrainingTrial.Dt);
                    review.SeekFrame(first-1);
                    ok &= lab.NetView.MaxTravel==0;
                    review.SeekFrame(atPeak);
                    ok &= Mathf.Abs(peak-lab.NetView.MaxTravel)<.0001f;
                    yield return new WaitForEndOfFrame();
                    Shot(title+"-peak");
                    string path=Path.Combine(Scratch,title+".jsonl.gz");
                    using(var stream=File.Create(path))
                        review.SaveTrack(title,trial,lab.athlete,"side",true)(stream);
                    lab.StopReplay();
                    ok &= lab.NetView.MaxTravel<.002f;
                    var take=review.Read(path,title);
                    ok &= take.FirstNet==first && review.OpenArchive(take);
                    ok &= Mathf.Abs(peak-lab.NetView.MaxTravel)<.0001f;
                    if(netMotion)
                    {
                        var series=Path.Combine(folder,title);
                        Directory.CreateDirectory(series);
                        for (int i=0;i<106;i++)
                        {
                            review.SeekFrame(first-13+i);
                            yield return new WaitForEndOfFrame();
                            ok &= SaveFrame(camera,i.ToString("D3"),series);
                        }
                    }
                    lab.StopReplay();
                    trial.Begin(drill,false,.55f);
                    for (int step=0;step<270;step++)
                        lab.Step(new MotionInput { Pass=trial.Remaining<=.18f && trial.Report.presses==0 });
                    Debug.Log($"Net replay {title}: {ok}, dig={trial.Report.passed} gap={trial.Report.closestArmGap:F3}");
                    ok &= trial.Report.passed;
                }
                trial.CameraIndex = 0;
                foreach (var drill in new[] { Drill.Front, Drill.SetHigh, Drill.Block,
                             Drill.Spike, Drill.Tip, Drill.Dive, Drill.Pancake,
                             Drill.UnderServe, Drill.OverServe, Drill.FloatServe, Drill.JumpFloat, Drill.JumpPower })
                {
                    trial.Begin(drill, true, 0);
                    int due = Mathf.RoundToInt(trial.Report.predictedTime / TrainingTrial.Dt);
                    lab.Present(0,true);
                    for (int i = 0; i < due + 30 && !trial.Report.contacted; ++i)
                    {
                        int n = due-i;
                        bool block = drill == Drill.Block;
                        lab.Step(trial.IsServe ? TrainingTrial.ServeExample(trial)
                            : trial.IsAttack ? TrainingTrial.AttackExample(n, drill == Drill.Tip, true)
                            : trial.IsDive ? SkillExample(trial,i)
                            : new MotionInput {
                                JumpDown = block && n == 84, JumpUp = block && n == TrainingTrial.NetRelease,
                                Pass = drill == Drill.Front ? i == 124 : n == 20,
                                Held = block
                            });
                        // The hand lift precedes the flight clock. At toss release
                        // the jump serve also recomputes its strike time from the run.
                        if (trial.IsServe && !trial.WaitingServe && trial.Clock == 0)
                            due = i + 1 + Mathf.RoundToInt(trial.Report.predictedTime / TrainingTrial.Dt);
                        lab.Present(TrainingTrial.Dt);
                        if (drill == Drill.Front && (n == 12 || n == 6))
                        {
                            // Unity caches skinned meshes across camera renders
                            // within a single frame. Advance before each new pose.
                            yield return new WaitForEndOfFrame();
                            Shot(n == 12 ? "receive-before-pov" : "receive-joined-pov");
                        }
                    }
                    if (!trial.Report.contacted || trial.IsServe && !trial.Report.passed)
                    {
                        Debug.LogError($"No successful contact for rig preview: {drill} clock={trial.Clock:F3} expected={trial.Report.predictedTime:F3}");
                        ok = false;
                        continue;
                    }
                    yield return new WaitForEndOfFrame();
                    if (drill == Drill.Front || drill == Drill.Block || drill == Drill.SetHigh)
                        Shot(drill == Drill.Front ? "receive-touch-pov" : drill + "-pov");
                    var body = trial.Body;
                    body.ArmPoints(out _, out var l, out _, out var r);
                    var hands = (l+r)*.5f;
                    var ball = trial.Report.contactPoint;
                    Debug.Log($"Rig {drill}: ball from L {body.Root.InverseTransformDirection(ball-l):F3} R {body.Root.InverseTransformDirection(ball-r):F3}");
                    if (!lab.StartReplay()) yield break;
                    var replay = lab.Replay;
                    // The live rig is at the end of the recorded tick. A
                    // jump serve can contact mid-tick. Compare like clocks
                    // first, then verify the interpolated impact separately.
                    replay.SeekFrame(int.MaxValue);
                    bool sameFrame=MatchPose(body.Root,replay.DisplayBody);
                    replay.ToEvent();
                    yield return new WaitForEndOfFrame();
                    float miss=Vector3.Distance(replay.DisplayBall,trial.Report.contactPoint);
                    bool sameImpact=trial.Report.contactTailSeconds<=0 || miss<.001f;
                    Debug.Log($"Rig replay {drill}: sameFrame={sameFrame}, sameImpact={sameImpact}, delta={miss:F5} m, tail={trial.Report.contactTailSeconds:F5}");
                    ok &= sameFrame && sameImpact;
                    replay.ToggleHands();
                    Shot(drill + "-hands");
                    replay.ToggleHands();
                    if (drill == Drill.Front)
                    {
                        var center = Vector3.Lerp(hands, body.ViewCenter, .48f) + Vector3.up*.18f;
                        Angle("receive-front", center, new Vector3(.55f,.49f,1.65f), 38);
                        Angle("receive-side", center, new Vector3(1.35f,.72f,.62f), 41);
                        Angle("receive-grip", hands + body.Root.forward*.068f, new Vector3(.28f,.23f,.31f), 32);
                        Angle("receive-under", hands + body.Root.forward*.068f, new Vector3(-.13f,-.27f,.33f), 35);
                        // Show the path into the grip from the same camera, before the ball
                        // can obscure the thumbs or the forearm platform.
                        replay.SeekFrame(Mathf.RoundToInt(replay.Contact / TrainingTrial.Dt) - 8);
                        yield return new WaitForEndOfFrame();
                        Angle("receive-ready", center, new Vector3(.55f,.49f,1.65f), 38);
                        Angle("receive-thumbs", hands+body.Root.forward*.06f, new Vector3(.03f,.38f,.16f), 37);
                    }
                    else if (drill == Drill.SetHigh)
                        Angle("set-touch", hands, new Vector3(.69f,.22f,.55f), 42);
                    else if (drill == Drill.Block)
                        Angle("block-touch", hands, new Vector3(-.54f,.75f,.94f), 36);
                    else if (trial.IsServe)
                        Angle(drill + "-touch",Vector3.Lerp(ball,body.ViewCenter,.52f),
                            new Vector3(1.67f,.39f,1.03f),54);
                    else if (trial.IsAttack)
                        Angle(drill == Drill.Spike ? "spike-touch" : "tip-touch",
                            ball - Vector3.up*.15f, new Vector3(1.02f,.38f,.62f), 39);
                    else
                        Angle(drill == Drill.Dive ? "dive-touch" : "pancake-touch",
                            Vector3.Lerp(ball,body.ViewCenter,.26f), new Vector3(1.12f,.31f,.43f),
                            drill == Drill.Dive ? 38 : 27);
                    lab.StopReplay();
                    bool power = drill == Drill.Spike || drill == Drill.JumpPower;
                    if (!motion || (powerOnly && !power)) continue;

                    // Optional review strip. Record follow-through before sampling
                    // unmodified replay poses at one simulation step per image.
                    int end = power ? 73 : drill == Drill.Block ? 53 : drill == Drill.Dive ? 44 : 26;
                    for (int i=0; i<end; i++)
                        lab.Step(new MotionInput { Held = drill == Drill.Block });
                    lab.Present(0,true);
                    if (!lab.StartReplay()) yield break;
                    replay.ToEvent();
                    Vector3 focus;
                    Vector3 offset;
                    if (drill == Drill.Front)
                    {
                        focus = Vector3.Lerp(hands,body.ViewCenter,.48f) + Vector3.up*.18f;
                        offset = new Vector3(.69f,.51f,1.88f);
                    }
                    else if (drill == Drill.SetHigh)
                    {
                        focus = hands - Vector3.up*.10f;
                        offset = new Vector3(.65f,.32f,.87f);
                    }
                    else if (drill == Drill.Block)
                    {
                        focus = hands - Vector3.up*.65f;
                        offset = new Vector3(-1.81f,.64f,2.29f);
                    }
                    else if (drill == Drill.Spike || drill == Drill.Tip)
                    {
                        focus = ball - Vector3.up*.79f;
                        offset = new Vector3(2.79f,.43f,1.28f);
                    }
                    else if (drill == Drill.Dive)
                    {
                        focus = ball + Vector3.up*.31f - body.Root.forward*1.21f;
                        offset = new Vector3(3.2f,.89f,.82f);
                    }
                    else if (trial.IsServe)
                    {
                        focus = ball - body.Root.forward*.48f + Vector3.up*(drill == Drill.UnderServe ? .14f : -.63f);
                        offset = new Vector3(3.26f,.26f,1.21f);
                    }
                    else
                    {
                        focus = ball + Vector3.up*.09f - body.Root.forward*.30f;
                        offset = new Vector3(1.34f,.35f,.46f);
                    }
                    for (int pass=0; pass<(drill == Drill.Front || powerOnly ? 2 : 1); pass++)
                    {
                        if (pass == 1 && !power) replay.ToggleHands();
                        int start = drill == Drill.Front ? (pass == 0 ? -46 : -39) :
                            trial.IsServe || drill == Drill.Block || drill == Drill.Dive || trial.IsAttack ? -58 : -31;
                        Debug.Log($"Motion preview {drill} from frame {serial}");
                        for (int k=start; k<=end-4; ++k)
                        {
                            replay.SeekFrame(Mathf.RoundToInt(replay.Contact/TrainingTrial.Dt)+k);
                            if (power)
                            {
                                // Keep the hand in shot through the low finish,
                                // including the landing and the return to ready.
                                var player = replay.DisplayBody;
                                var pivot = player.position + Vector3.up*(pass==0 ? 1.21f : 1.43f) + player.forward*.23f;
                                var eye = pass == 0 ? new Vector3(3.67f,.19f,.22f) :
                                    new Vector3(1.82f,1.74f,2.51f);
                                var position = pivot + player.TransformDirection(eye);
                                if (drill == Drill.Spike) position.z = Mathf.Min(-.21f,position.z);
                                camera.transform.position = position;
                                camera.transform.LookAt(pivot);
                                camera.fieldOfView = pass == 0 ? 39 : drill == Drill.Spike ? 38 : 30;
                            }
                            else if (pass == 0)
                            {
                                camera.transform.position = focus + body.Root.TransformDirection(offset);
                                camera.transform.LookAt(focus);
                                camera.fieldOfView = 40;
                            }
                            yield return new WaitForEndOfFrame();
                            string file = (serial++).ToString("D4");
                            ok &= SaveFrame(camera, file,frames);
                        }
                    }
                    lab.StopReplay();
                }
                Debug.Log("Rig preview " + folder + " passed=" + ok);
                replayVerified = priorChecks && ok;
            }
            finally
            {
                if (lab.Replay.Active) lab.StopReplay();
                trial.CameraIndex = priorCamera;
                lab.Present(0,true);
            }
        }
    }
}
