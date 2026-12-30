using UnityEngine;
using System;
using System.IO;
using System.Collections.Generic;

namespace ProjectVolley
{
    // Keep all four poses at 120 Hz. A fast off-ball turn or a launch can
    // happen between two display frames. Strikes also store the sub-step impact.
    // Only the current rally keeps its bones in memory. Finished rallies use
    // one temporary, delete-on-close match stream and two seek buffers.
    internal sealed partial class BeachTape : IDisposable
    {
        [Serializable] internal struct Actor
        {
            public Vector3 feet,velocity,target,shotTarget;
            public float swingYaw,platformTurn,platformDrive;
            public bool powerAttack,quickSet;
            public float yaw,squat,age,setLook;
            public Quaternion gaze;
            public string action;
        }
        [Serializable] internal struct Frame
        {
            public int tick,hits,last,touches,actor;
            public BeachMatch.ContactEvent impact;
            public BeachMatch.NetEntry netTouch;
            public BeachMatch.ContactEvent[] brushes;
            public Vector3 ball,velocity,angular;
            public Actor[] actors;
            public int receiver,blocker,cameraMode;
            public float moveYaw,manualYaw,follow;
            public Vector3 intent,assist;
            public bool trimActive,preparing,manualView,lifting,cuttingIn,homeRescue;
            public int outsideLane;
            public float trim,passDrive;
            public Vector3 goal;
            public Quaternion spin;
            public NetState net;
            public Vector4 splash;
            public string action;
            public float Time => tick*BeachMatch.Dt;
            public bool HasImpact => impact!=null && impact.tick==tick && impact.radius>0;
            public float MarkTime => HasImpact ? impact.Time : Time;
        }
        internal sealed class Point
        {
            internal readonly List<Frame> frames=new List<Frame>();
            internal readonly List<int> marks=new List<int>();
            // Keep scoring contacts separate from secondary impacts. The latter
            // are useful inspection points, but do not add to the hit counter.
            internal readonly List<BeachMatch.ContactEvent> secondary=new List<BeachMatch.ContactEvent>();
            internal void Append(Frame f)
            {
                frames.Add(f);
                if(f.brushes==null)return;
                foreach(var b in f.brushes)
                    if(b!=null && b.tick==f.tick && b.radius>0)secondary.Add(b);
            }
            internal readonly List<byte[]> poses=new List<byte[]>();
            internal readonly List<MotionInput> inputs=new List<MotionInput>();
            internal int highlight,server,set,us,them,winner,number,seed,decision;
            internal int openingDraw=-1;
            internal bool swapped,quick,easy,auto;
            internal string id;
            internal float quality;
            internal string reason;
            internal long file=-1;
            internal bool imported;
            internal float End => frames.Count==0 ? 0 : frames[frames.Count-1].Time;
            internal float StepTime(float cursor,int direction)
            {
                int i=At(cursor);
                if(direction>0)i=Math.Min(frames.Count-1,i+1);
                else if(frames[i].Time>=cursor)i=Math.Max(0,i-1);
                return frames[i].Time;
            }

            // Multiple contacts can round to the same millisecond.
            // The ordinal describes this physics step, not team touches.
            internal string ContactOrder(BeachMatch.ContactEvent hit)
            {
                if(hit==null || hit.tick<0 || hit.tick>=frames.Count)return "";
                var frame=frames[hit.tick];
                if(frame.brushes==null)return "";
                int index=1,total=0;
                void Count(BeachMatch.ContactEvent item)
                {
                    if(item==null || item.tick!=hit.tick || item.radius<=0)return;
                    total++;
                    if(item.fraction<hit.fraction)index++;
                }
                Count(frame.impact);
                foreach(var other in frame.brushes)Count(other);
                return total>1 ? $"  {index}/{total}" : "";
            }
            internal float NextMark(float cursor,int direction)
            {
                // The cursor comes from the same stored float when seeking.
                // A dead zone here can swallow a mark on either side of a tick.
                float next=direction>0 ? End : 0;
                void Consider(float t)
                {
                    if(direction>0 ? t>cursor && t<next : t<cursor && t>next)next=t;
                }
                foreach(int j in marks)Consider(frames[j].MarkTime);
                foreach(var hit in secondary)Consider(hit.Time);
                return next;
            }

            internal int At(float t)
            {
                int low=0,high=frames.Count-1;
                while(low<high)
                {
                    int mid=(low+high+1)/2;
                    if(frames[mid].Time>t) high=mid-1; else low=mid;
                }
                return low;
            }
        }
        internal readonly List<Point> history=new List<Point>();
        internal Point Current => history[history.Count-1];
        private readonly Transform[] nodes;
        private readonly int[] roots=new int[4];
        private string matchId;
        private readonly Stream file;
        private Stream saved;
        private readonly float[] input,a,b;
        private readonly byte[] buffer;
        private readonly Stack<byte[]> pool=new Stack<byte[]>();
        private readonly int bytes;
        internal BeachTape(BeachPose[] actors)
        {
            var parts=new List<Transform>();
            for(int i=0;i<4;i++)
            {
                roots[i]=parts.Count;
                parts.AddRange(actors[i].Body.Root.GetComponentsInChildren<Transform>(true));
            }
            nodes=parts.ToArray();
            input=new float[nodes.Length*10]; a=new float[input.Length]; b=new float[input.Length];
            buffer=new byte[bytes=input.Length*4];
            file=Cache();
        }
        private static Stream Cache()
        {
            try
            {
                var path=Path.Combine(Application.temporaryCachePath,"pv-sand-"+Guid.NewGuid().ToString("N")+".tmp");
                return new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
            }
            catch (Exception e) when(e is IOException || e is UnauthorizedAccessException)
            { return new MemoryStream(); }
        }
        internal void Reset()
        {
            matchId=Guid.NewGuid().ToString("N");
            history.Clear();
            file.SetLength(0);
            file.Seek(0,SeekOrigin.Begin);
        }
        internal void Start(BeachMatch g,int seed,Quaternion[] gaze)
        {
            if(history.Count>0)
            {
                var q=Current;
                try
                {
                    q.file=file.Seek(0,SeekOrigin.End);
                    foreach(var sample in q.poses) file.Write(sample,0,bytes);
                    file.Flush();
                    foreach(var sample in q.poses) pool.Push(sample);
                    q.poses.Clear();
                }
                catch(IOException) {q.file=-1;}
            }
            history.Add(new Point{server=g.Rules.Server,set=g.Rules.SetNumber,number=g.PointNumber,
                quick=g.Rules.Quick,easy=g.Easy,auto=g.Auto,seed=seed,openingDraw=g.OpeningDraw,swapped=g.Rules.Swapped,
                id="beach-"+matchId+"-"+g.PointNumber});
            Capture(g,gaze,default);
        }
        internal void Capture(BeachMatch g,Quaternion[] gaze,MotionInput controls)
        {
            var q=Current;
            if(g.Tick>0) q.inputs.Add(controls);
            var frame=new Frame{tick=g.Tick,ball=g.Ball.Position,velocity=g.Ball.Velocity,
                spin=g.Ball.Rotation,net=g.Ball.Net,splash=g.Ball.Splash,action=g.Event,last=g.Rules.LastPlayer,actor=g.LastActor,
                netTouch=g.NetTouch?.tick==g.Tick ? g.NetTouch : null,
                brushes=g.Brushes,impact=g.LastActor>=0 && g.Impact?.tick==g.Tick ? g.Impact : null,
                hits=g.Hits,touches=g.Rules.Touches,angular=g.Ball.Spin,actors=new Actor[4],
                receiver=g.Receiver,blocker=g.Blocker,goal=g.Goal,cameraMode=g.CameraMode,
                moveYaw=g.MoveYaw,manualYaw=g.Players[0].controlYaw,follow=g.LookAssist,manualView=g.ManualView,
                intent=g.Intent,assist=g.AssistedMove,trimActive=g.Steer,
                trim=g.LastActor==0 ? g.AppliedTrim : g.Trim,passDrive=g.LastActor==0 ? g.AppliedDrive : g.PassDrive,
                preparing=g.VisualReady(g.Players[0]),
                lifting=g.Lifting,cuttingIn=g.CuttingIn,homeRescue=g.HomeRescue,outsideLane=g.OutsideLane};
            for(int i=0;i<4;i++)
            {
                var p=g.Players[i];
                frame.actors[i]=new Actor{feet=p.feet,velocity=p.velocity,target=p.target,yaw=p.yaw,
                    shotTarget=p.attackTo,swingYaw=p.shotYaw,powerAttack=p.powerAttack,quickSet=p.quickSet,platformTurn=p.platformTurn,platformDrive=p.platformDrive,
                    squat=p.squat,age=g.Clock-p.meet,action=p.action.ToString(),setLook=g.SetLook(i),gaze=gaze[i]};
            }
            if(g.Event!=null && g.LastActor>=0)
            {
                q.marks.Add(q.frames.Count);
                float weight=g.Strength+(g.LastActor==0 ? .19f : 0)+.026f*g.Hits;
                if(weight>=q.quality) {q.quality=weight; q.highlight=q.frames.Count;}
            }
            if(g.Rules.RallyOver && q.decision==0)
            {
                q.decision=g.Tick;
                q.winner=g.Rules.Winner; q.reason=g.Rules.Reason;
                q.us=g.Rules.Points(0);q.them=g.Rules.Points(1);
                if(q.marks.Count==0)q.highlight=q.frames.Count;
            }
            q.Append(frame);
            int j=0;
            foreach(var node in nodes)
            {
                node.GetLocalPositionAndRotation(out var v,out var r);
                var s=node.localScale;
                input[j++]=v.x; input[j++]=v.y; input[j++]=v.z;
                input[j++]=r.x; input[j++]=r.y; input[j++]=r.z; input[j++]=r.w;
                input[j++]=s.x; input[j++]=s.y; input[j++]=s.z;
            }
            var dst=pool.Count>0 ? pool.Pop() : new byte[bytes];
            Buffer.BlockCopy(input,0,dst,0,bytes);
            q.poses.Add(dst);
        }
        private void Read(Point p,int i,float[] dst)
        {
            if(p.file<0) Buffer.BlockCopy(p.poses[i],0,dst,0,bytes);
            else
            {
                long at=p.file+(long)i*bytes;
                var stream=p.imported ? saved : file;
                if(stream.Position!=at)stream.Position=at;
                for(int pos=0;pos<bytes;)
                {
                    int n=stream.Read(buffer,pos,bytes-pos);
                    if(n==0) throw new EndOfStreamException();
                    pos+=n;
                }
                Buffer.BlockCopy(buffer,0,dst,0,bytes);
            }
        }
        internal Frame Show(Point p,float time)
        {
            int i=p.At(time),k=Math.Min(i+1,p.frames.Count-1);
            Frame v=p.frames[i],w=p.frames[k];
            float f=Mathf.InverseLerp(v.Time,w.Time,time);
            Read(p,i,a); Read(p,k,b);
            for(int n=0;n<nodes.Length;n++)
            {
                int j=10*n;
                nodes[n].SetLocalPositionAndRotation(Vector3.Lerp(Vec(a,j),Vec(b,j),f),
                    Quaternion.Slerp(Rot(a,j+3),Rot(b,j+3),f));
                nodes[n].localScale=Vector3.Lerp(Vec(a,j+7),Vec(b,j+7),f);
            }
            v.net=NetState.Lerp(v.net,w.net,f);
            if(w.splash.w>0 && v.net.time>=w.splash.z)v.splash=w.splash;
            v.spin=Quaternion.Slerp(v.spin,w.spin,f);
            if(i!=k)FollowFlight(ref v,w,time);
            return v;
        }
        // The velocity changes discontinuously at a physical impulse. Never
        // draw a straight chord across the corner, even on a two-hand block.
        internal static void FollowFlight(ref Frame v,Frame w,float time)
        {
            float start=v.Time;
            bool main=w.HasImpact;
            int count=w.brushes?.Length ?? 0;
            for(int i=main ? -1 : 0;i<count;i++)
            {
                var hit=i<0 ? w.impact : w.brushes[i];
                float mark=hit.Time;
                // A change of direction at the tape or on landing may be
                // followed by a second hit in the very same physics step.
                float begin=(hit.tick-1+hit.startFraction)*BeachMatch.Dt;
                if(begin>start && begin<mark)
                {
                    if(time<begin)
                    {
                        v.ball=Vector3.Lerp(v.ball,hit.from,Mathf.InverseLerp(start,begin,time));
                        return;
                    }
                    v.ball=hit.from;
                    start=begin;
                }
                if(time<mark)
                {
                    float f=Mathf.InverseLerp(start,mark,time);
                    v.ball=Vector3.Lerp(v.ball,hit.point,f);
                    v.velocity=Vector3.Lerp(v.velocity,hit.incoming,f);
                    v.angular=Vector3.Lerp(v.angular,hit.spinIn,f);
                    return;
                }
                start=mark;
                v.ball=hit.point;v.velocity=hit.outgoing;v.angular=hit.spinOut;
                if(i>=0)continue;
                v.action=w.action;v.last=w.last;v.actor=w.actor;
                v.hits=w.hits;v.touches=w.touches;v.impact=hit;
            }
            float t=Mathf.InverseLerp(start,w.Time,time);
            v.velocity=Vector3.Lerp(v.velocity,w.velocity,t);
            v.angular=Vector3.Lerp(v.angular,w.angular,t);
            v.ball=Vector3.Lerp(v.ball,w.ball,t);
        }
        private static Vector3 Vec(float[] x,int j) => new Vector3(x[j],x[j+1],x[j+2]);
        private static Quaternion Rot(float[] x,int j) => new Quaternion(x[j],x[j+1],x[j+2],x[j+3]);
        internal void Unload() {saved?.Dispose();saved=null;}
        public void Dispose() {Unload();file.Dispose();pool.Clear();history.Clear();}
    }
}
