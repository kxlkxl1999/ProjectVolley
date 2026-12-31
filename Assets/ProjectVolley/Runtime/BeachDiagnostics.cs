#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    // Editor-only diagnostics. Runs through the same joints and ball solver
    // as a match, without the player, rendering or any saved feedback.
    public static class BeachDiagnostics
    {
        public static void Run(Shader shader)
        {
            var root=new GameObject("Temporary beach anatomy checks");
            try
            {
                var game=new BeachMatch { Rigs=new BeachPose[4] };
                for(int id=0;id<4;id++) game.Rigs[id]=new BeachPose(root.transform,shader,id);
                string folder=Environment.GetEnvironmentVariable("VOLLEY_PROBE");
                if(string.IsNullOrWhiteSpace(folder))folder=Path.Combine("Temp","BeachProbe",Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                if(Environment.GetEnvironmentVariable("VOLLEY_RECEIVE_GRID")=="1")
                    game.ProbeEasyReceive(folder);
                using var log=new StreamWriter(Path.Combine(folder,"contacts.csv"));
                using var movement=new StreamWriter(Path.Combine(folder,"poses.csv"));
                log.WriteLine("seed,point,tick,id,action,shot,hits,age,ballX,ballY,ballZ,x,y,z,gapMm,probe,vx,vy,vz,tx,ty,tz,previous,feetX,feetY,feetZ,vfx,vfy,vfz,normalX,normalY,normalZ,at,actualMm,approach,exit,contactHand,contactProbe,unscaledExit");
                movement.WriteLine("seed,point,tick,id,action,age,speed,headX,headY,headZ,elbowX,elbowY,elbowZ,rightX,rightY,rightZ,leftX,leftY,leftZ,yaw,pelvisX,pelvisY,pelvisZ,shoulderX,shoulderY,shoulderZ,lKneeX,lKneeY,lKneeZ,rKneeX,rKneeY,rKneeZ,lFootX,lFootY,lFootZ,rFootX,rFootY,rFootZ,lQuatX,lQuatY,lQuatZ,lQuatW,rQuatX,rQuatY,rQuatZ,rQuatW");
                string source=Environment.GetEnvironmentVariable("VOLLEY_PROBE_INPUTS");
                if(!string.IsNullOrEmpty(source))BeachCourt.ProbeInputs(game,source,folder);
                if(Environment.GetEnvironmentVariable("VOLLEY_SET_WINDOW")=="1")
                {
                    game.ProbeOverheadWindow(folder);
                    game.ProbeOverpass(folder);
                    game.ProbeNetApproach(folder);
                    game.ProbePartner(folder);
                    game.ProbeSecondEffort(folder);
                }
                if(Environment.GetEnvironmentVariable("VOLLEY_POSITION_GRID")=="1")game.ProbeEasySetAndSpike(folder);
                if(int.TryParse(Environment.GetEnvironmentVariable("VOLLEY_BLOCK_SAMPLE"),out int blocks))
                    game.ProbePowerBlocks(folder,blocks);
                string seeds=Environment.GetEnvironmentVariable("VOLLEY_PROBE_SEEDS") ?? "348,-9911";
                foreach(string entry in seeds.Split(','))
                {
                    int seed=int.Parse(entry);
                    BeachCourt.Probe(game,seed,log,movement);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            BeachMatch.Verify();
            if(Environment.GetEnvironmentVariable("VOLLEY_PROBE_FULL")=="1") BeachMatch.VerifyMatches(shader);
        }
    }

    public sealed partial class AthleteView
    {
        internal void WriteBeachSupport(TextWriter output)
        {
            void Point(Vector3 a)=>output.Write(FormattableString.Invariant($",{a.x:F5},{a.y:F5},{a.z:F5}"));
            void Turn(Quaternion q)=>output.Write(FormattableString.Invariant($",{q.x:F6},{q.y:F6},{q.z:F6},{q.w:F6}"));
            Point(hips.position);Point(limbs[1].upper.position);
            Point(limbs[0].calf.position);Point(limbs[1].calf.position);
            Point(limbs[0].shoe.position);Point(limbs[1].shoe.position);
            Turn(limbs[0].shoe.rotation);Turn(limbs[1].shoe.rotation);
            output.WriteLine();
        }
    }

    internal sealed partial class BeachCourt
    {
        // Replay exported, anonymised input streams against the live pose
        // solver in batch mode. Keep the random cursor and legal serve.
        internal static void ProbeInputs(BeachMatch g,string source,string output)
        {
            using var log=new StreamWriter(Path.Combine(output,"attempts.csv"));
            log.WriteLine("file,tick,kind,receiver,green,action,hand,probe,controlled,help,x,y,z,vx,vy,vz,px,py,pz,yaw,net,goalX,goalZ,reason");
            using var turns=new StreamWriter(Path.Combine(output,"turns.csv"));
            turns.WriteLine("file,tick,action,view,move,body,dx,sx,sz,assist,receiver,hits,landing,air,until,px,pz,mx,mz,mateAction,gx,gz");
            g.Auto=false;
            g.CameraMode=0;
            g.PoseStep=()=>PoseRigs(g,true);
            var files=Directory.GetFiles(source,"trial*.json");
            Array.Sort(files,StringComparer.Ordinal);
            foreach(var file in files)
            {
                var data=JsonUtility.FromJson<InputRun>(File.ReadAllText(file));
                g.Begin(true,data.easy,data.server,data.seed,data.swapped);
                g.SeekCheckDraw(data.openingDraw);
                g.AuditServe=data.velocity;
                g.PointNumber=data.number;
                for(int j=0;j<4;j++)g.Rigs[j].Reset(g.Players[j].feet,g.Players[j].yaw);
                g.PoseStep();
                var p=g.Players[0];
                int seen=-1,net=0;
                void Log(string kind)
                {
                    var b=g.Ball.Position;var v=g.Ball.Velocity;var c=g.Impact;
                    log.WriteLine(FormattableString.Invariant($"{Path.GetFileNameWithoutExtension(file)},{g.Tick},{kind},{g.Receiver},{g.StandardPosition},{p.action},{c?.hand},{c?.probe},{c?.controlled},{c?.assisted},{b.x:F3},{b.y:F3},{b.z:F3},{v.x:F3},{v.y:F3},{v.z:F3},{p.feet.x:F3},{p.feet.y:F3},{p.feet.z:F3},{p.yaw:F1},{g.Ball.NetHits},{g.Goal.x:F3},{g.Goal.z:F3},{g.Rules.Reason}"));
                }
                while(!g.Rules.RallyOver && g.Tick<Mathf.Max(data.inputs.Length+2400,3000))
                {
                    g.UpdatePlayerEye(g.Rigs[0].Head+BeachMatch.Face(p.yaw)*.085f+Vector3.up*.065f);
                    var input=g.Tick<data.inputs.Length ? data.inputs[g.Tick] : default;
                    if(g.Tick%4==0)
                        turns.WriteLine(FormattableString.Invariant($"{Path.GetFileNameWithoutExtension(file)},{g.Tick},{p.action},{g.ViewYaw:F2},{p.controlYaw:F2},{p.yaw:F2},{input.Mouse.x:F1},{input.Move.x:F1},{input.Move.y:F1},{g.LookAssist:F3},{g.Receiver},{g.Hits},{p.landAt-g.Clock:F3},{p.Air},{g.Until:F3},{p.feet.x:F3},{p.feet.z:F3},{g.Players[1].feet.x:F3},{g.Players[1].feet.z:F3},{g.Players[1].action},{g.Goal.x:F3},{g.Goal.z:F3}"));
                    int state=g.StandardPosition ? 1 : 0;
                    if(input.JumpDown || input.Pass || input.RightClick || input.JumpUp || seen!=state)
                        Log(input.JumpDown ? "down" : input.JumpUp ? "up" : input.Pass ? "click" : input.RightClick ? "right" : "guide");
                    seen=state;
                    g.Step(input);
                    if(g.LastActor>=0)Log(g.LastActor+g.Event);
                    if(g.Rules.Live && g.Rules.LastPlayer==1 && g.Rules.Touches==1 && g.Until>0 && g.Until<.095f && g.Tick%10==0)
                        Log("window");
                    if(net!=g.Ball.NetHits){net=g.Ball.NetHits;Log("net");}
                }
                Log("done");
            }
            g.AuditServe=null;
        }

        internal static void Probe(BeachMatch g,int seed,StreamWriter log,StreamWriter movement)
        {
            using var eyeTrace=new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)log.BaseStream).Name),"toss"+seed+".csv"));
            eyeTrace.WriteLine("point,tick,pitch,yaw,actualPitch,actualYaw,localY,z");
            var left=new HandSurface();
            var right=new HandSurface();
            var margin=new float[4];
            var diveUntil=new int[4];
            g.Auto=seed>=0;
            g.Begin(true,true,0,Math.Abs(seed));
            g.CameraMode=g.Auto ? 2 : 0;
            var rigs=g.Rigs;
            var eyes=new[]{Quaternion.identity,Quaternion.identity,Quaternion.identity,Quaternion.identity};
            // Exercise the same in-memory and disk-backed pose interpolation
            // as C / Shift+C. Keep this optional for large seed sweeps.
            using var tape=seed==348 ? new BeachTape(rigs) : null;
            g.PoseStep=()=>PoseRigs(g,!g.Auto);
            void Eye()
            {
                if(!g.Auto)
                    g.UpdatePlayerEye(rigs[0].Head+BeachMatch.Face(g.Players[0].yaw)*.085f+Vector3.up*.065f);
            }
            int total=0,spikes=0,passes=0,ballOut=0,tossCount=0;
            float maxRoll=0,totalRoll=0,peakPitch=0,priorPitch=0;
            int landed=0,steps=0;
            while(!g.Rules.MatchOver && g.PointNumber<=24)
            {
                Array.Clear(diveUntil,0,4);
                for(int k=0;k<4;k++) rigs[k].Reset(g.Players[k].feet,g.Players[k].yaw);
                g.PoseStep();Eye();
                tape?.Start(g,seed,eyes);
                var endPoint=Vector3.zero;
                bool tail=false;
                for(int f=0; !g.Rules.RallyOver || f<240; )
                {
                    int old=g.Hits;
                    var velocity=g.Ball.Velocity;
                    var input=g.Auto || g.Rules.RallyOver ? default : Script(g);
                    if(g.Rules.RallyOver){g.FollowThrough();f++;}
                    else g.Step(input);
                    Eye();
                    tape?.Capture(g,eyes,input);
                    if(!g.Auto && g.LastActor==0 && g.Event=="二传" && g.Players[0].action==BeachAction.Set)
                    {
                        float yawError=Vector3.Angle(BeachMatch.Face(g.ViewYaw),BeachMatch.Flat(g.Ball.Velocity));
                        if(yawError>10)Debug.LogWarning($"Beach probe set view {seed}/{g.PointNumber} t{g.Tick} error={yawError:F1}");
                    }
                    if(!g.Auto && g.Serving && g.Tossed && g.Rules.Server==0)
                    {
                        var rel=g.Ball.Position-(rigs[0].Head+BeachMatch.Face(g.Players[0].yaw)*.085f+Vector3.up*.065f);
                        var view=Quaternion.Inverse(Quaternion.Euler(g.ViewPitch,g.ViewYaw,0))*rel;
                        eyeTrace.WriteLine(FormattableString.Invariant($"{g.PointNumber},{g.Tick},{g.ViewPitch:F3},{g.ViewYaw:F3},{-Mathf.Atan2(rel.y,BeachMatch.Flat(rel).magnitude)*Mathf.Rad2Deg:F3},{Mathf.Atan2(rel.x,rel.z)*Mathf.Rad2Deg:F3},{view.y:F3},{view.z:F3}"));
                        tossCount++;
                        if(view.z<=0 || Mathf.Abs(view.y)>view.z*Mathf.Tan(39.5f*Mathf.Deg2Rad) ||
                            Mathf.Abs(view.x)>view.z*Mathf.Tan(39.5f*Mathf.Deg2Rad)*16/9)ballOut++;
                        if(steps>0)peakPitch=Mathf.Max(peakPitch,Mathf.Abs(g.ViewPitch-priorPitch)/BeachMatch.Dt);
                        priorPitch=g.ViewPitch;steps++;
                    }
                    else steps=0;
                    if(g.Rules.RallyOver && !tail && g.Ball.Landed){endPoint=g.Ball.FirstLanding;tail=true;}
                    if(g.Tick>120*100)throw new InvalidOperationException("Nonterminating match probe");
                    if(old!=g.Hits)
                    {
                        total++;
                        if(g.Event=="扣球")spikes++;
                        if(g.Event=="一传")passes++;
                    }
                    Vector3 ball=g.Ball.Position;
                    for(int id=0;id<4;id++)
                    {
                        var p=g.Players[id];
                        var rig=rigs[id];
                        var head=rig.Head;
                        var hand=rig.RightHand;
                        var elbow=rig.RightElbow;
                        var other=rig.LeftHand;
                        float age=g.Clock-p.meet;
                        var b=p.feet;
                        var v=p.velocity;
                        if(p.action==BeachAction.Dive)diveUntil[id]=g.Tick+19;
                        if(g.Tick<=diveUntil[id] || p.action==BeachAction.Tip ||
                            p.action==BeachAction.Block || (g.Tick<=230 && id==g.Rules.Server))
                        {
                            movement.Write(FormattableString.Invariant(
                                $"{seed},{g.PointNumber},{g.Tick},{id},{p.action},{age:F5},{v.magnitude:F3},{head.x:F5},{head.y:F5},{head.z:F5},{elbow.x:F5},{elbow.y:F5},{elbow.z:F5},{hand.x:F5},{hand.y:F5},{hand.z:F5},{other.x:F5},{other.y:F5},{other.z:F5},{p.yaw:F3}"));
                            rig.Body.WriteBeachSupport(movement);
                        }
                        if(g.LastActor!=id && (p.action==BeachAction.Ready || age<-.08f || age>.11f))continue;
                        rig.Body.ContactSkin(left,right);
                        int index=-1;
                        float dist=float.PositiveInfinity;
                        Vector3 norm=default;
                        void Sample(HandSurface surface,int offset)
                        {
                            for(int j=0;j<surface.centres.Length;j++)
                            {
                                Vector3 d=ball-surface.centres[j];
                                float gap=d.magnitude-HandSurface.radii[j]-VolleyBall.Radius;
                                if(gap>=dist)continue;
                                dist=gap;index=offset+j;norm=d.normalized;
                            }
                        }
                        Sample(left,0);Sample(right,42);
                        string shot=g.LastActor==id ? g.Event : "";
                        var result=g.Ball.Velocity;
                        log.Write(FormattableString.Invariant(
                            $"{seed},{g.PointNumber},{g.Tick},{id},{p.action},{shot},{g.Hits},{age:F5},{ball.x:F5},{ball.y:F5},{ball.z:F5},{hand.x:F5},{hand.y:F5},{hand.z:F5},{dist*1000:F2},{index},{velocity.x:F4},{velocity.y:F4},{velocity.z:F4},{result.x:F4},{result.y:F4},{result.z:F4},{margin[id]*1000:F2},{b.x:F4},{b.y:F4},{b.z:F4},{v.x:F4},{v.y:F4},{v.z:F4},{norm.x:F4},{norm.y:F4},{norm.z:F4}"));
                        if(g.LastActor==id && g.Impact?.tick==g.Tick)
                        {
                            var hit=g.Impact;
                            float gap=Vector3.Distance(hit.point,Vector3.Lerp(hit.surfaceFrom,hit.surfaceTo,hit.fraction))-hit.radius-VolleyBall.Radius;
                            float approach=Vector3.Dot(hit.incoming-hit.surfaceVelocity,hit.normal);
                            float exit=Vector3.Dot(hit.outgoing-hit.releaseSurfaceVelocity,hit.normal);
                            var raw=(hit.surfaceTo-hit.surfaceFrom)/BeachMatch.Dt;
                            float trueExit=Vector3.Dot(hit.outgoing-raw,hit.normal);
                            if(gap>.0002f || approach>=0 || hit.player!=id)
                                throw new InvalidOperationException($"Phantom or outgoing touch {id} {g.Tick}");
                            log.WriteLine(FormattableString.Invariant(
                                $",{hit.fraction:F5},{1000*gap:F3},{approach:F3},{exit:F3},{hit.hand},{hit.probe},{trueExit:F3}"));
                        }
                        else log.WriteLine(",,,,,,,");
                        margin[id]=dist;
                    }
                }
                if(tail)
                {
                    float roll=BeachMatch.Flat(g.Ball.Position-endPoint).magnitude;
                    maxRoll=Mathf.Max(maxRoll,roll);totalRoll+=roll;landed++;
                }
                if(g.Rules.MatchOver)break;
                g.Reset();
            }
            if(tape!=null)
            {
                int marks=0,brushes=0;
                float maxMiss=0;
                foreach(var rally in tape.history)
                {
                    foreach(var frame in rally.frames)
                    {
                        if(frame.brushes==null)continue;
                        foreach(var extra in frame.brushes)
                        {
                            var view=tape.Show(rally,(frame.tick-1+extra.fraction)*BeachMatch.Dt);
                            maxMiss=Mathf.Max(maxMiss,Vector3.Distance(view.ball,extra.point));
                            brushes++;
                        }
                    }
                    foreach(int j in rally.marks)
                    {
                        var pose=rally.frames[j];
                        var view=tape.Show(rally,pose.MarkTime);
                        if(!pose.HasImpact || j==0 || rally.frames[j-1].tick!=pose.tick-1 ||
                            view.actor!=pose.actor || view.hits!=pose.hits)
                            throw new InvalidOperationException($"Missed mark {rally.number} t{pose.tick}");
                        maxMiss=Mathf.Max(maxMiss,Vector3.Distance(view.ball,pose.impact.point));
                        marks++;
                    }
                }
                if(maxMiss>.001f)throw new InvalidOperationException("Misplaced replay contact "+maxMiss);
                Debug.Log($"Beach probe replay marks={marks} brushes={brushes} errorMm={maxMiss*1000:F3}");
            }
            Debug.Log($"Beach probe seed={seed} points={g.PointNumber} hits={total} passes={passes} spikes={spikes} score={g.Rules.Points(0)}-{g.Rules.Points(1)} roll={totalRoll/Mathf.Max(1,landed):F2}/{maxRoll:F2}m tossOutside={ballOut}/{tossCount} pitchSpeed={peakPitch:F0}");
        }
    }
}
#endif
