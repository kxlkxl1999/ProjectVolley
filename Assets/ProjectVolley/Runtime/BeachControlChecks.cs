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
            game.ManualView=true;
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
            game.ManualView=false;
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
