using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        [Serializable] private sealed class InputRun
        {
            public int seed=0,server=0,number=0;
            public bool easy=true;
            public Vector3 velocity=default;
            public MotionInput[] inputs=null;
        }
        private string auditDirectory;
        private void ExportPoint(string name)
        {
            if(!testing || auditDirectory==null)return;
            FinishTail();
            PresentLive();
            var p=tape.Current;
            var r=Describe(p,Observation(p));
            using var file=File.Create(Path.Combine(auditDirectory,name+".jsonl.gz"));
            tape.Write(p,r,file);
        }

        // One repeatable third serve. Change the timing or a single mouse
        // axis. After the first pass all controls are released. The rally
        // keeps running through the decision, including the full sand tail.
        private IEnumerator CheckReception(string folder)
        {
            if(!testing)yield break;
            string previous=auditDirectory;
            auditDirectory=Path.Combine(folder,"reception");
            Directory.CreateDirectory(auditDirectory);
            first=2;
            Vector3 serve=Vector3.zero;
            string[] names={"soft","level","lift","left","right","early","late"};
            var result=new System.Text.StringBuilder("mode,test,press,touch,actor,action,trim,passDrive,speedX,speedY,speedZ\n");
            try
            {
                for(int mode=0;mode<2;mode++)
                {
                    easy=mode==0;
                    string label=easy ? "easy" : "pro";
                    var velocities=new Vector3[names.Length];
                    for(int test=0;test<names.Length;test++)
                    {
                        Start(false,348);
                        game.PointNumber=tape.Current.number=3;
                        int press=0,hit=0;
                        float lead=test==5 ? .445f : test==6 ? .033f : .15f;
                        for(int i=0;i<9000 && Playing;i++)
                        {
                            MotionInput input=default;
                            if(game.Rules.Live && game.Hits==1)
                            {
                                input=Script(game);
                                input.Pass=press==0 && game.Until<=lead;
                                if(input.Pass)press=game.Tick+1;
                                if(press!=0 && game.Tick+1-press<8)
                                {
                                    if(test<3)input.Mouse.y=34*(test-1);
                                    if(test==3 || test==4)input.Mouse.x=test==3 ? -20 : 20;
                                }
                            }
                            Step(input);
                            if(game.Hits==1 && game.LastActor==2)
                            {
                                if(serve==Vector3.zero)serve=game.Ball.Velocity;
                                if(Vector3.Distance(game.Ball.Velocity,serve)>.0001f)
                                    throw new InvalidOperationException("Reception serve changed");
                            }
                            if(hit==0 && game.Hits>=2)
                            {
                                hit=game.Tick;
                                var v=velocities[test]=game.Ball.Velocity;
                                var frame=tape.Current.frames[tape.Current.frames.Count-1];
                                result.AppendLine(FormattableString.Invariant($"{label},{names[test]},{press},{hit},{game.LastActor},{game.Event},{frame.trim:F4},{frame.passDrive:F4},{v.x:F4},{v.y:F4},{v.z:F4}"));
                                if(easy && (frame.trim!=0 || frame.passDrive!=0) ||
                                    test<3 && (game.LastActor!=0 || game.Event!="一传") ||
                                    !easy && test<3 && Mathf.Abs(frame.passDrive-.954386f*(test-1))>.002f)
                                    throw new InvalidOperationException("Reception gesture "+label+" "+names[test]);
                            }
                            if(i%420==0)yield return null;
                        }
                        if(Playing || press==0 || hit==0)throw new InvalidOperationException("Reception fixture incomplete");
                        ExportPoint(label+"-"+names[test]);
                        yield return null;
                    }
                    if(!easy && (velocities[0].y+.2f>=velocities[1].y || velocities[1].y+.2f>=velocities[2].y ||
                        velocities[3].x+.12f>=velocities[4].x))
                        throw new InvalidOperationException("Pro pass direction or lift");
                }
                File.WriteAllText(Path.Combine(auditDirectory,"compare.csv"),result.ToString());
                Debug.Log("Beach paired serve PASS "+serve);
            }
            finally
            {
                auditDirectory=previous;
                first=0; easy=true;
            }
        }

        private IEnumerator CheckSteering()
        {
            var dir=Environment.GetEnvironmentVariable("VOLLEY_BEACH_INPUT");
            if(!testing)yield break;
            for(int mode=0;mode<2;mode++)
            {
                first=2; easy=mode==0;
                Start(false,348);
                // Turn while W is already down. At this time the other team
                // is tossing; no receiving camera is permitted.
                float baseYaw=game.ViewYaw;
                for(int i=0;i<162 && Playing;i++)
                {
                    var input=new MotionInput();
                    if(i>103 && i<146)
                    {
                        input.Move=Vector2.up;
                        input.Mouse=Vector2.right*22;
                    }
                    Step(input);
                    var front=BeachMatch.Flat(eyes[0]*Vector3.forward);
                    if(game.LookAssist!=0 || game.AssistedMove!=Vector3.zero ||
                        (input.Move.y>0 && Vector3.Angle(front,game.Intent)>.1f))
                        throw new InvalidOperationException("Mouse and W do not share a heading");
                }
                if(Mathf.Abs(Mathf.DeltaAngle(baseYaw,game.ViewYaw))<90)
                    throw new InvalidOperationException("Horizontal camera clamped during toss");
            }

            // Mouse-only pitch/yaw must remain unchanged through a high
            // arc and a catch attempt with auto tracking switched off.
            game.SetManualView(true);
            first=2; easy=true;
            Start(false,348);
            for(int i=0;i<680 && Playing;i++)
            {
                var input=Script(game);
                Step(input);
                if(game.LookAssist!=0 || Mathf.Abs(game.ViewPitch)>.01f ||
                    Mathf.Abs(Mathf.DeltaAngle(game.ViewYaw,0))>.01f)
                    throw new InvalidOperationException("Manual beach camera override");
            }
            game.SetManualView(false);

            // Take over in the middle of a fast pitch change, not just
            // before the first rally. The eye must not rewind to level.
            first=0;
            Start(false,348);
            bool observed=false;
            for(int i=0;i<160 && Playing;i++)
            {
                Step(Script(game));
                if(game.LookAssist<.5f || game.ViewPitch>-20)continue;
                float pitch=game.ViewPitch,yaw=game.ViewYaw;
                game.SetManualView(true);
                for(int j=0;j<12;j++)
                {
                    Step(default);
                    if(game.LookAssist!=0 || Mathf.Abs(pitch-game.ViewPitch)>.01f ||
                        Mathf.Abs(Mathf.DeltaAngle(yaw,game.ViewYaw))>.01f)
                        throw new InvalidOperationException("Manual eye handoff");
                }
                observed=true;
                break;
            }
            game.SetManualView(false);
            if(!observed)throw new InvalidOperationException("No assisted toss to take over");
            if(Directory.Exists(dir))
            {
                int nr=0;
                var files=Directory.GetFiles(dir,"trial*.json");
                Array.Sort(files,StringComparer.Ordinal);
                foreach(var file in files)
                {
                    var run=JsonUtility.FromJson<InputRun>(File.ReadAllText(file));
                    first=run.server; easy=run.easy;
                    Start(false,run.seed);
                    game.PointNumber=run.number;
                    game.AuditServe=run.velocity;
                    int following=0,assist=0,steps=0;
                    float maxError=0,peak=0,oldYaw=game.ViewYaw,worstTurn=0;
                    while(Playing && steps<9000)
                    {
                        var input=steps<run.inputs.Length ? run.inputs[steps] : default;
                        Step(input);
                        if(input.Move.sqrMagnitude>.1f && Playing)
                        {
                            var world=Quaternion.Euler(0,game.ViewYaw,0)*new Vector3(input.Move.x,0,input.Move.y);
                            maxError=Mathf.Max(maxError,Vector3.Angle(world,game.Intent));
                            if(game.AssistedMove!=Vector3.zero) throw new InvalidOperationException("Easy override");
                        }
                        if(game.LookAssist>.01f)following++;
                        if(game.AssistedMove!=Vector3.zero)assist++;
                        if(game.Rules.LastPlayer==1 && game.Rules.Touches==1)
                            peak=Mathf.Max(peak,game.Ball.Position.y);
                        worstTurn=Mathf.Max(worstTurn,Mathf.Abs(Mathf.DeltaAngle(oldYaw,game.ViewYaw)));
                        oldYaw=game.ViewYaw;
                        if(++steps%360==0)yield return null;
                    }
                    game.AuditServe=null;
                    if(Playing || maxError>.1f)throw new InvalidOperationException("Beach steering failed");
                    Debug.Log($"Beach legacy {++nr} steps={steps} hits={game.Hits} follow={following} assist={assist} inputError={maxError:F3} peak={peak:F2} turn={worstTurn:F2}");
                    ExportPoint("legacy"+nr);
                    yield return null;
                }
            }
            first=0; easy=true;
        }
    }
}
