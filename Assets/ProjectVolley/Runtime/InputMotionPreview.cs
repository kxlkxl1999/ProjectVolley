using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    public static partial class PreviewSmokeTest
    {
        // Offline only: replay saved controls through the current motor and
        // film the result. Each cut is drill:number:firstTick:count:stride.
        private static IEnumerator CaptureInputMotion(FeedPreview lab,string folder,string cuts)
        {
            var archive = Environment.GetEnvironmentVariable("VOLLEY_TEST_NOTES");
            Directory.CreateDirectory(folder);
            var trial = lab.Trial;
            var camera = lab.view;
            if (Directory.Exists(archive)) lab.Archive.Open(archive);
            var flags = Environment.GetCommandLineArgs();
            bool full = Array.IndexOf(flags,"-auditFull") >= 0;
            bool pro = Array.IndexOf(flags,"-auditPro") >= 0;
            bool intent = Array.IndexOf(flags,"-auditIntent") >= 0;
            int bias = ReadAuditBias(flags);
            bool oppositeSwipe = Array.IndexOf(flags,"-auditReverse") >= 0;
            bool retime = Array.IndexOf(flags,"-auditRetimed") >= 0;
            bool returnRun = Array.IndexOf(flags,"-auditReturn") >= 0;
            bool firstPerson = Array.IndexOf(flags,"-auditFirst") >= 0;
            bool lookDown = firstPerson && Array.IndexOf(flags,"-auditLookDown") >= 0;
            bool portrait = Array.IndexOf(flags,"-auditPortrait") >= 0;
            using var lens = firstPerson ? new StreamWriter(Path.Combine(folder,"view.csv"),false) : null;
            lens?.WriteLine("cut,tick,frame,x,y,z,pitch,yaw,roll,ball_u,ball_v,depth,tracking");
            trial.ReviewOldGait = Array.IndexOf(flags,"-auditOriginalGait") >= 0;
            var nodes = trial.Body.Root.GetComponentsInChildren<Transform>(true);
            string tracks = Path.Combine(folder,"tracks");
            if (full) Directory.CreateDirectory(tracks);
            bool metricsOnly = Array.IndexOf(flags,"-auditOnly") >= 0;
            bool alternate = Array.IndexOf(flags,"-auditAngles") >= 0;
            bool court = Array.IndexOf(flags,"-auditCourt") >= 0;
            var floor = Path.Combine(folder,"floor");
            var overhead = Path.Combine(folder,"overhead");
            if (court && !metricsOnly)
            {
                Directory.CreateDirectory(floor);
                Directory.CreateDirectory(overhead);
            }
            string other = Path.Combine(folder,"other");
            if (alternate && !metricsOnly) Directory.CreateDirectory(other);
            using var trace = new StreamWriter(Path.Combine(folder,"joints.csv"),false);
            trace.Write("cut,tick,frame,contact,active_hit,phase,grounded,net_hits,ball_landed,ball_vx,ball_vy,ball_vz,root_vx,root_vy,root_vz");
            foreach (string joint in AthleteView.ReviewJoints)
                trace.Write($",{joint}_x,{joint}_y,{joint}_z");
            trace.WriteLine();
            int serial = 0;
            foreach (var request in cuts.Split(','))
            {
                var cut = request.Split(':');
                bool mirror = cut.Length == 6 && cut[5] == "mirror";
                if (cut.Length != 5 && !mirror) throw new ArgumentException("Invalid input motion: "+request);
                int number=int.Parse(cut[1]), first=int.Parse(cut[2]);
                int count=int.Parse(cut[3]), stride=int.Parse(cut[4]);
                int index = Array.FindIndex(SkillCatalog.All,s=>s.Id==cut[0] && s.Playable);
                var drill = cut[0];
                bool run = number == 0 && drill.StartsWith("RUN-",StringComparison.Ordinal);
                bool jumpRun = run && (drill=="RUN-08" || drill=="RUN-09" ||
                                       drill=="RUN-14" || drill=="RUN-15");
                if (run) index = Array.FindIndex(SkillCatalog.All,s=>s.Task==Drill.Front);
                if (mirror)
                {
                    switch (cut[0])
                    {
                        case "REC-005-L": drill="REC-005-R"; break;
                        case "REC-005-R": drill="REC-005-L"; break;
                        case "DEF-002-L": drill="DEF-002-R"; break;
                        case "DEF-002-R": drill="DEF-002-L"; break;
                        default: throw new ArgumentException("No mirror drill for "+cut[0]);
                    }
                    index = Array.FindIndex(SkillCatalog.All,s=>s.Id==drill && s.Playable);
                }
                ReplayTake take = null;
                if (number != 0)
                foreach (var note in lab.Archive.Records)
                {
                    if (!note.Playable || note.telemetry.number!=number || note.telemetry.drill!=cut[0]) continue;
                    take=lab.Replay.Read(note.path,note.trialId);
                    break;
                }
                if (index<0 || first<0 || stride<=0 || count<=0 || number!=0 &&
                    (take==null || take.Count<=first+(count-1)*stride))
                    throw new ArgumentException("Unavailable input motion: "+request);

                trial.CameraIndex = firstPerson ? 0 : 1;
                if (number != 0)
                    trial.Begin(SkillCatalog.All[index].Task,take.Report.mode=="Easy",
                        Mathf.Max(0,TrainingTrial.Dt-take.At(0).clock));
                else
                    StartExample(trial,SkillCatalog.All[index].Task,drill,!pro,run);
                // Keep the source ball number in offline tracks. Synthetic
                // examples have number zero and never enter the feedback UI.
                trial.Report.number=number;
                bool filming=firstPerson || !metricsOnly;
                var fresh = full ? new ReplayTake(nodes.Length) : null;
                bool matchToss = retime && take!=null && trial.IsServe && trial.ServeJump;
                bool stand = matchToss && take.Report.clickTime>=0 &&
                    (take.Report.jumps==0 || take.Report.jumpTime>take.Report.clickTime);
                var key = $"{drill}-{number}" + (mirror ? "-mirror" : "") + (matchToss ? "-retimed" : "");
                if (take==null && bias!=0)
                    key += bias<0 ? "-early"+(-bias*4) : "-late"+(bias*4);
                if (run && lookDown) key+="-lookdown";
                bool runBack = returnRun && take==null && trial.IsServe;
                if (runBack) key+="-return";
                Debug.Log($"Input motion {request} from {serial} as {key}");
                // These two cameras stay fixed on the court. Never track the
                // hips when checking whether the floor contact itself slides.
                float sign = drill.EndsWith("-R",StringComparison.Ordinal) ? 1 : -1;
                Vector3 centre = trial.Player.Feet + Vector3.right * (trial.IsDive ? 1.83f : .92f)*sign;
                if(trial.IsServe)
                    centre=trial.Player.Feet+Vector3.forward*(trial.ServeJump ? 2.55f : .16f);
                int filmEnd=first+(count-1)*stride;
                int trackEnd=full && take!=null ? Mathf.Max(filmEnd,take.Count-1) : filmEnd;
                // The taller toss can keep the ball in flight beyond the
                // original archive. Simulate the tail with neutral inputs.
                if (full && matchToss) trackEnd+=180;
                MotionInput Controls(int i)
                {
                    var controls = run ? RunExample(drill,i) : take == null ?
                        SkillExample(trial,i) : i<take.Count ? take.At(i).input : default;
                    if (take==null && bias!=0)
                        VaryExample(trial,drill,i,run,bias,ref controls);
                    if (run && lookDown) LookDownExample(i,ref controls);
                    if (intent && !run && take==null)
                        ShapeExample(trial,ref controls,oppositeSwipe);
                    if (mirror)
                    {
                        controls.Move.x = -controls.Move.x;
                        controls.Mouse.x = -controls.Mouse.x;
                    }
                    if (matchToss && !trial.WaitingServe)
                        trial.RetimeServeExample(ref controls,stand);
                    if (runBack) trial.ReturnExample(ref controls);
                    return controls;
                }
                float overheadLens=trial.ServeJump ? 58 : trial.IsServe ? 41 : 35;
                float groundLens=trial.ServeJump ? 46 : trial.IsServe ? 41 : 35;
                float setback=4.25f;
                if(court && !metricsOnly && !firstPerson && !trial.IsServe)
                {
                    // Measure the actual motion once. Left/right names and
                    // the starting mark alone miss running attacks and
                    // saves. Both inspection cameras then stay fixed.
                    Bounds extent=default;
                    for(int i=0;i<=filmEnd;i++)
                    {
                        trial.Tick(Controls(i));
                        if(i<first || (i-first)%stride!=0)continue;
                        if(i==first)extent=new Bounds(trial.Player.Feet,Vector3.zero);
                        foreach(var node in nodes)extent.Encapsulate(node.position);
                    }
                    centre=extent.center;
                    centre.y=0;
                    float width=(extent.extents.x+.32f)/Mathf.Max(.5f,camera.aspect);
                    float half=Mathf.Max(width,extent.extents.z+.32f);
                    float distance=Mathf.Max(2.25f,5.8f-extent.max.y-.13f);
                    overheadLens=Mathf.Max(35,2*Mathf.Atan2(half,distance)*Mathf.Rad2Deg);
                    setback=Mathf.Max(4.25f,extent.extents.z+Mathf.Max(2.8f,width*2.25f));
                    groundLens=Mathf.Max(35,2*Mathf.Atan2(Mathf.Max(1.13f,width),
                        setback-extent.extents.z)*Mathf.Rad2Deg);
                    if(take!=null)
                        trial.Begin(SkillCatalog.All[index].Task,take.Report.mode=="Easy",
                            Mathf.Max(0,TrainingTrial.Dt-take.At(0).clock));
                    else StartExample(trial,SkillCatalog.All[index].Task,drill,!pro,run);
                    trial.Report.number=number;
                }
                if(filming)lab.PrepareFilming();
                fresh?.Begin(trial.Report);
                for(int i=0;i<=trackEnd;i++)
                {
                    var controls=Controls(i);
                    if (filming) lab.Step(controls);
                    else
                    {
                        trial.Tick(controls);
                        if(trial.DidPass && string.IsNullOrEmpty(trial.Report.contactCue))
                            lab.ContactSound(false);
                    }
                    // The sliding pre-toss buffer may begin in mid-stride.
                    // Its first row is the state AFTER the first stored input.
                    if (i==0 && take!=null && trial.WaitingServe && take.Launch==ReplayTake.Preparation)
                        trial.ResumeTossApproach(take.At(0));
                    fresh?.Capture(trial,nodes,trial.Ball.Rotation,"audit",false,controls,true);
                    if (firstPerson)
                    {
                        lab.Present(TrainingTrial.Dt);
                        fresh?.CaptureView(trial,camera);
                        var pos3=camera.transform.position;
                        var e=camera.transform.eulerAngles;
                        var uv=camera.WorldToViewportPoint(trial.Ball.Position);
                        lens.WriteLine(FormattableString.Invariant($"{key},{i},{serial},{pos3.x:F5},{pos3.y:F5},{pos3.z:F5},{e.x:F4},{e.y:F4},{e.z:F4},{uv.x:F4},{uv.y:F4},{uv.z:F4},{(trial.LockView?1:0)}"));
                    }
                    if (i<first || i>filmEnd) continue;
                    trace.Write($"{key},{i},{serial},{(trial.Report.contacted ? 1 : 0)},{(trial.Report.passed ? 1 : 0)}");
                    var v = trial.Ball.Velocity;
                    var u = trial.Player.Velocity;
                    trace.Write($",{trial.ReviewPhase},{(trial.Player.Grounded ? 1 : 0)},{trial.Ball.NetHits},{(trial.Ball.Landed ? 1 : 0)}");
                    trace.Write(FormattableString.Invariant($",{v.x:F6},{v.y:F6},{v.z:F6},{u.x:F6},{u.y:F6},{u.z:F6}"));
                    trial.Body.WriteReviewPose(trace,trial.Ball.Position);
                    if ((i-first)%stride!=0) continue;
                    if (metricsOnly) { serial++; continue; }
                    if (firstPerson)
                    {
                        yield return new WaitForEndOfFrame();
                        if (!SaveFrame(camera,(serial++).ToString("D4"),folder))
                            throw new InvalidDataException("Empty first-person frame in "+request);
                        continue;
                    }
                    lab.Present(TrainingTrial.Dt*stride,true);
                    var player = trial.Body.Root;
                    bool side = trial.IsServe || trial.IsAttack;
                    // Anchor the vertical axis to the floor. A following
                    // camera masks the real rise, braking and landing.
                    Vector3 pivot = player.position;
                    pivot.y = trial.IsDive ? .79f : trial.IsAttack ? 1.60f : 1.13f;
                    // Hold a fixed lens and target height throughout each
                    // cut. Keep the shoes visible, plus the fingertips at apex.
                    if (run) pivot.y = jumpRun ? 1.40f : .95f;
                    Vector3 eye = trial.IsDive ? new Vector3(3.6f,1.18f,1.72f) :
                        side ? new Vector3(3.85f,.17f,.64f) : new Vector3(.78f,.44f,3.5f);
                    if (trial.Drill == Drill.RollLeft || trial.Drill == Drill.RollRight)
                        eye = new Vector3(1.16f,1.38f,3.44f);
                    if (trial.IsSet)
                    {
                        bool jump=trial.Drill==Drill.JumpSet || trial.Drill==Drill.Dump || trial.Drill==Drill.OneSet;
                        eye=jump ? new Vector3(-4.29f,.42f,-1.53f) : new Vector3(-3.86f,.44f,-1.34f);
                        pivot.y=jump ? 1.57f : 1.38f;
                    }
                    if (trial.IsServe)
                    {
                        pivot.y=trial.ServeJump ? 2.42f : trial.Drill==Drill.UnderServe ? 1.13f : 1.54f;
                        eye=trial.Drill==Drill.UnderServe ? new Vector3(2.48f,.39f,2.06f) :
                            new Vector3(trial.ServeJump ? 5.87f : 4.08f,.28f,.98f);
                    }
                    bool blocker = trial.Drill==Drill.Block || trial.Drill==Drill.MoveBlock;
                    if (blocker)
                    {
                        pivot.y = 1.61f;
                        eye = new Vector3(4.16f,.68f,-.13f);
                    }
                    var pos = pivot + player.TransformDirection(eye);
                    if (run)
                    {
                        // As the sprint approaches the tape, move around
                        // the same radius instead of zooming into the feet.
                        float z=Mathf.Min(3.04f,-.20f-pivot.z);
                        float x=Mathf.Sqrt(1.88f*1.88f+3.04f*3.04f-z*z);
                        pos=pivot+new Vector3(-x,.30f,z);
                    }
                    if (trial.IsAttack) pos=pivot+new Vector3(4.63f,.32f,.35f);
                    if (trial.IsSet) pos=pivot+eye;
                    if (trial.Drill==Drill.Short || trial.Drill==Drill.NetDrive || trial.Drill==Drill.TapeDrop)
                        pos=pivot+new Vector3(3.53f,.33f,.91f);
                    pos.z=Mathf.Min(-.20f,pos.z);
                    camera.transform.position=pos;
                    camera.transform.LookAt(pivot);
                    camera.fieldOfView=run ? (jumpRun ? 56 : 44) :
                        trial.IsServe ? 51 : trial.IsDive ? 36 : blocker ? 47 : 42;
                    if (portrait)
                    {
                        var face=player.Find("Head").position;
                        camera.transform.position=face+player.TransformDirection(new Vector3(-.92f,.09f,.71f));
                        camera.transform.LookAt(face-Vector3.up*.073f);
                        camera.fieldOfView=29;
                    }
                    yield return new WaitForEndOfFrame();
                    string id = (serial++).ToString("D4");
                    if (!SaveFrame(camera,id,folder))
                        throw new InvalidDataException("Empty frame in "+request);
                    if (alternate)
                    {
                        Vector3 reverse = trial.IsDive ? new Vector3(-3.38f,1.78f,-1.6f) :
                            side ? new Vector3(-1.62f,.83f,-3.35f) : new Vector3(3.6f,.12f,-1.37f);
                        if (trial.IsServe && trial.ServeJump) pivot.y=1.55f;
                        if (trial.IsAttack || blocker) reverse=new Vector3(-2.21f,.71f,-3.96f);
                        if (trial.IsSet) reverse=trial.Drill==Drill.LowSet ? new Vector3(1.42f,1.01f,-3.62f) :
                            new Vector3(2.76f,.46f,-3.64f);
                        if (trial.Drill==Drill.UnderServe) reverse=new Vector3(-3.22f,.51f,-1.08f);
                        if (trial.Drill==Drill.Short || trial.Drill==Drill.NetDrive || trial.Drill==Drill.TapeDrop)
                            reverse=new Vector3(-1.57f,1.45f,-3.12f);
                        camera.transform.position = pivot + player.TransformDirection(reverse);
                        if (trial.IsSet || trial.IsAttack) camera.transform.position=pivot+reverse;
                        if (run) camera.transform.position = pivot + new Vector3(3.52f,.16f,-.89f);
                        if (run && (drill=="RUN-03" || drill=="RUN-11"))
                            camera.transform.position=pivot+new Vector3(.38f,.23f,Mathf.Min(3.59f,-.20f-pivot.z));
                        camera.transform.LookAt(pivot);
                        if (!SaveFrame(camera,id,other))
                            throw new InvalidDataException("Empty alternate in "+request);
                    }
                    if (court)
                    {
                        // A baseline serve would put a rear low camera
                        // outside the hall. Keep a fixed lateral view of
                        // both shoes through the approach and recovery.
                        camera.fieldOfView = groundLens;
                        camera.transform.position = centre + (trial.IsServe ?
                            new Vector3(5.25f,.29f,.84f) : new Vector3(0,.29f,-setback));
                        camera.transform.LookAt(centre+Vector3.up*.86f);
                        if (!SaveFrame(camera,id,floor)) throw new InvalidDataException("Empty ground view");
                        // Keep the end line and the whole run-up in one
                        // fixed view, including the forward landing step.
                        camera.fieldOfView=overheadLens;
                        camera.transform.position = centre + Vector3.up*(trial.ServeJump ? 8 : 5.8f);
                        camera.transform.rotation = Quaternion.LookRotation(Vector3.down,Vector3.forward);
                        if (!SaveFrame(camera,id,overhead)) throw new InvalidDataException("Empty overhead view");
                    }
                }
                if (fresh != null)
                {
                    using var output = File.Create(Path.Combine(tracks,key+".jsonl.gz"));
                    fresh.Write(output,key,trial.SnapshotData("audit",false),nodes,lab.athlete,-1);
                }
                Debug.Log($"Input outcome {key}: active={trial.Report.passed} {trial.Report.action} {trial.Report.result} cue={trial.Report.contactCue}");
            }
            trial.ReviewOldGait = false;
        }
    }

    internal sealed partial class TrainingTrial
    {
        internal void ResumeTossApproach(ReplayTake.Frame start)
        {
            if (!start.grounded || start.charging || !WaitingServe) return;
            Player.Feet=start.feet;
            Player.Velocity=start.movement;
            Player.Yaw=bodyYaw=start.yaw;
            Player.Pitch=start.pitch;
            Player.Stride=start.stride;
            Player.Crouch=start.crouch;
            ResetGait(true);
            HoldServiceBall();
            last=UpdateBody();
        }

        // Commanded phase, not an assertion that the visible surfaces touch.
        internal string ReviewPhase => Diving ?
            (saveAge < pushTime ? "push" : saveAge < slideAt ? "reach" :
             saveAge > saveEnd-.835f ? "rise" : save == SaveMotion.Roll ? "roll" : "slide")
            : !Player.Grounded ? "flight" : Report.jumpLanded && Clock-Report.jumpLandingTime < .22f ?
            "land" : "stance";
    }

    public sealed partial class AthleteView
    {
        // World-space metres, sampled on every simulation tick even for a 30/60 Hz film.
        internal static readonly string[] ReviewJoints = {
            "root","pelvis","head","ball",
            "Lhip","Lknee","Lankle","Lshoe","Lshoulder","Lelbow","Lwrist","Lpalm",
            "Rhip","Rknee","Rankle","Rshoe","Rshoulder","Relbow","Rwrist","Rpalm"
        };

        internal void WriteReviewPose(TextWriter log, Vector3 ball)
        {
            void Point(Vector3 p) => log.Write(FormattableString.Invariant($",{p.x:F6},{p.y:F6},{p.z:F6}"));
            Point(root.position); Point(hips.position); Point(head.position); Point(ball);
            for (int i=0;i<2;i++)
            {
                var leg = limbs[i];
                Point(leg.thigh.position); Point(leg.calf.position);
                Point(leg.calf.TransformPoint(Vector3.up)); Point(leg.shoe.position);
                Point(leg.upper.position); Point(leg.fore.position);
                Point(leg.hand.position); Point(leg.hand.position + palmOffset[i]);
            }
            log.WriteLine();
        }
    }
}
