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
            if (!Directory.Exists(archive)) throw new DirectoryNotFoundException(archive);
            Directory.CreateDirectory(folder);
            var trial = lab.Trial;
            var camera = lab.view;
            lab.Archive.Open(archive);
            var flags = Environment.GetCommandLineArgs();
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
                foreach (var note in lab.Archive.Records)
                {
                    if (!note.Playable || note.telemetry.number!=number || note.telemetry.drill!=cut[0]) continue;
                    take=lab.Replay.Read(note.path,note.trialId);
                    break;
                }
                if (index<0 || take==null || first<0 || stride<=0 || count<=0 || take.Count<=first+(count-1)*stride)
                    throw new ArgumentException("Unavailable input motion: "+request);

                trial.CameraIndex = 1;
                trial.Begin(SkillCatalog.All[index].Task,take.Report.mode=="Easy",
                    Mathf.Max(0,TrainingTrial.Dt-take.At(0).clock));
                var key = $"{drill}-{number}" + (mirror ? "-mirror" : "");
                Debug.Log($"Input motion {request} from {serial} as {key}");
                // These two cameras stay fixed on the court. Never track the
                // hips when checking whether the floor contact itself slides.
                float sign = drill.EndsWith("-R",StringComparison.Ordinal) ? 1 : -1;
                Vector3 centre = trial.Player.Feet + Vector3.right * (trial.IsDive ? 1.83f : .92f)*sign;
                for (int i=0;i<=first+(count-1)*stride;i++)
                {
                    var controls = take.At(i).input;
                    if (mirror)
                    {
                        controls.Move.x = -controls.Move.x;
                        controls.Mouse.x = -controls.Mouse.x;
                    }
                    trial.Tick(controls);
                    if (i<first) continue;
                    trace.Write($"{key},{i},{serial},{(trial.Report.contacted ? 1 : 0)},{(trial.Report.passed ? 1 : 0)}");
                    var v = trial.Ball.Velocity;
                    var u = trial.Player.Velocity;
                    trace.Write($",{trial.ReviewPhase},{(trial.Player.Grounded ? 1 : 0)},{trial.Ball.NetHits},{(trial.Ball.Landed ? 1 : 0)}");
                    trace.Write(FormattableString.Invariant($",{v.x:F6},{v.y:F6},{v.z:F6},{u.x:F6},{u.y:F6},{u.z:F6}"));
                    trial.Body.WriteReviewPose(trace,trial.Ball.Position);
                    if ((i-first)%stride!=0) continue;
                    if (metricsOnly) { serial++; continue; }
                    lab.Present(TrainingTrial.Dt*stride,true);
                    var player = trial.Body.Root;
                    bool side = trial.IsServe || trial.IsAttack;
                    Vector3 pivot = player.position + Vector3.up*(trial.IsServe ? 1.44f :
                        trial.IsDive ? .69f : side ? 1.12f : 1.04f);
                    Vector3 eye = trial.IsDive ? new Vector3(3.6f,1.18f,1.72f) :
                        side ? new Vector3(3.85f,.17f,.64f) : new Vector3(.78f,.44f,3.5f);
                    if (trial.Drill == Drill.RollLeft || trial.Drill == Drill.RollRight)
                        eye = new Vector3(1.16f,1.38f,3.44f);
                    if (trial.IsSet) eye=new Vector3(-2.67f,.44f,2.41f);
                    bool blocker = trial.Drill==Drill.Block || trial.Drill==Drill.MoveBlock;
                    if (blocker)
                    {
                        pivot += Vector3.up*.21f;
                        eye = new Vector3(4.16f,.68f,-.13f);
                    }
                    var pos = pivot + player.TransformDirection(eye);
                    pos.z=Mathf.Min(-.20f,pos.z);
                    camera.transform.position=pos;
                    camera.transform.LookAt(pivot);
                    camera.fieldOfView=trial.IsServe ? 51 : trial.IsDive ? 36 : blocker ? 47 : 42;
                    yield return new WaitForEndOfFrame();
                    string id = (serial++).ToString("D4");
                    if (!SaveFrame(camera,id,folder))
                        throw new InvalidDataException("Empty frame in "+request);
                    if (alternate)
                    {
                        Vector3 reverse = trial.IsDive ? new Vector3(-3.38f,1.78f,-1.6f) :
                            side ? new Vector3(-1.62f,.83f,-3.35f) : new Vector3(3.6f,.12f,-1.37f);
                        camera.transform.position = pivot + player.TransformDirection(reverse);
                        camera.transform.LookAt(pivot);
                        if (!SaveFrame(camera,id,other))
                            throw new InvalidDataException("Empty alternate in "+request);
                    }
                    if (court)
                    {
                        camera.fieldOfView = 35;
                        camera.transform.position = centre + new Vector3(0,.29f,-4.25f);
                        camera.transform.LookAt(centre+Vector3.up*.86f);
                        if (!SaveFrame(camera,id,floor)) throw new InvalidDataException("Empty ground view");
                        camera.transform.position = centre + Vector3.up*5.8f;
                        camera.transform.rotation = Quaternion.LookRotation(Vector3.down,Vector3.forward);
                        if (!SaveFrame(camera,id,overhead)) throw new InvalidDataException("Empty overhead view");
                    }
                }
                Debug.Log($"Input outcome {key}: active={trial.Report.passed} {trial.Report.action} {trial.Report.result}");
            }
        }
    }

    internal sealed partial class TrainingTrial
    {
        // Commanded phase, not an assertion that the visible surfaces touch.
        internal string ReviewPhase => Diving ?
            (saveAge < PushTime ? "push" : saveAge < slideAt ? "reach" :
             saveAge > saveEnd-.436f ? "rise" : save == SaveMotion.Roll ? "roll" : "slide")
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
