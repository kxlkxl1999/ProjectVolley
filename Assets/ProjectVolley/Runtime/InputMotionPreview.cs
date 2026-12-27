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
            string other = Path.Combine(folder,"other");
            if (alternate && !metricsOnly) Directory.CreateDirectory(other);
            using var trace = new StreamWriter(Path.Combine(folder,"joints.csv"),false);
            trace.Write("cut,tick,frame,contact,phase,grounded,net_hits,ball_landed,ball_vx,ball_vy,ball_vz,root_vx,root_vy,root_vz");
            foreach (string joint in AthleteView.ReviewJoints)
                trace.Write($",{joint}_x,{joint}_y,{joint}_z");
            trace.WriteLine();
            int serial = 0;
            foreach (var request in cuts.Split(','))
            {
                var cut = request.Split(':');
                int number=int.Parse(cut[1]), first=int.Parse(cut[2]);
                int count=int.Parse(cut[3]), stride=int.Parse(cut[4]);
                int index = Array.FindIndex(SkillCatalog.All,s=>s.Id==cut[0] && s.Playable);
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
                Debug.Log($"Input motion {request} from {serial}");
                for (int i=0;i<=first+(count-1)*stride;i++)
                {
                    trial.Tick(take.At(i).input);
                    if (i<first) continue;
                    trace.Write($"{cut[0]}-{number},{i},{serial},{(trial.Report.contacted ? 1 : 0)}");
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
                }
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
