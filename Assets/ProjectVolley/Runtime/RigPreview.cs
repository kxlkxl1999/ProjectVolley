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
                bool motion = Array.IndexOf(args,"-rigMotion") >= 0;
                if (motion) Directory.CreateDirectory(frames);
                int serial = 0;
                var camera = lab.view;
                void Shot(string name)
                {
                    ok &= SaveFrame(camera, name,folder);
                }
                void Angle(string name, Vector3 focus, Vector3 offset, float fov)
                {
                    camera.transform.position = focus + trial.Body.Root.TransformDirection(offset);
                    camera.transform.LookAt(focus);
                    camera.fieldOfView = fov;
                    Shot(name);
                }

                trial.CameraIndex = 0;
                foreach (var drill in new[] { Drill.Front, Drill.SetHigh, Drill.Block,
                             Drill.Spike, Drill.Tip, Drill.Dive, Drill.Pancake,
                             Drill.UnderServe, Drill.FloatServe, Drill.JumpPower })
                {
                    trial.Begin(drill, true, 0);
                    int due = Mathf.RoundToInt(trial.Report.predictedTime / TrainingTrial.Dt);
                    lab.Present(0,true);
                    for (int i = 0; i < due + 30 && !trial.Report.contacted; ++i)
                    {
                        int n = due-i;
                        bool block = drill == Drill.Block;
                        bool dive = trial.IsDive && i == 65;
                        lab.Step(trial.IsServe ? TrainingTrial.ServeExample(trial)
                            : trial.IsAttack ? TrainingTrial.AttackExample(n, drill == Drill.Tip, true)
                            : new MotionInput {
                                Move = dive ? Vector2.up : Vector2.zero, Sprint = dive,
                                JumpDown = block && n == 84 || dive && drill == Drill.Dive, JumpUp = block && n == 39,
                                Pass = trial.IsDive ? dive : drill == Drill.Front ? i == 124 : n == 20,
                                Held = block
                            });
                        lab.Present(TrainingTrial.Dt);
                        if (drill == Drill.Front && (n == 12 || n == 6))
                        {
                            // Unity caches skinned meshes across camera renders
                            // within a single frame. Advance before each new pose.
                            yield return new WaitForEndOfFrame();
                            Shot(n == 12 ? "receive-before-pov" : "receive-joined-pov");
                        }
                    }
                    if (!trial.Report.contacted)
                    {
                        Debug.LogError("No contact for rig preview: " + drill);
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
                    replay.ToEvent();
                    yield return new WaitForEndOfFrame();
                    ok &= MatchPose(body.Root,replay.DisplayBody);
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
                    if (!motion || drill == Drill.Tip) continue;

                    // Optional review strip. Record follow-through before sampling
                    // unmodified replay poses at one simulation step per image.
                    int end = drill == Drill.Block ? 53 : drill == Drill.Dive ? 44 : 26;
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
                    else if (drill == Drill.Spike)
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
                    for (int pass=0; pass<(drill == Drill.Front ? 2 : 1); pass++)
                    {
                        if (pass == 1) replay.ToggleHands();
                        int start = drill == Drill.Front ? (pass == 0 ? -46 : -39) :
                            trial.IsServe || drill == Drill.Block || drill == Drill.Dive || drill == Drill.Spike ? -58 : -31;
                        Debug.Log($"Motion preview {drill} from frame {serial}");
                        for (int k=start; k<=end-4; ++k)
                        {
                            replay.SeekFrame(Mathf.RoundToInt(replay.Contact/TrainingTrial.Dt)+k);
                            if (pass == 0)
                            {
                                camera.transform.position = focus + body.Root.TransformDirection(offset);
                                camera.transform.LookAt(focus);
                                camera.fieldOfView = 40;
                            }
                            yield return new WaitForEndOfFrame();
                            string file = (serial++).ToString("D4");
                            ok &= SaveFrame(camera, file,frames);
                            if (k == 0)
                                for (int j=0; j<9; j++)
                                    File.Copy(Path.Combine(frames,file+".png"),
                                        Path.Combine(frames,(serial++).ToString("D4")+".png"),true);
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
