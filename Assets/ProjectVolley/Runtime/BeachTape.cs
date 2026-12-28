using UnityEngine;
using System;
using System.IO;
using System.Collections.Generic;

namespace ProjectVolley
{
    // 60 Hz poses plus every contact, recorded after the 120 Hz physical step.
    // Only the current rally keeps its bones in memory. Finished rallies use
    // one temporary, delete-on-close match stream and two seek buffers.
    internal sealed class BeachTape : IDisposable
    {
        internal struct Frame
        {
            public int tick,hits,last,touches;
            public Vector3 ball,velocity;
            public Quaternion spin;
            public NetState net;
            public string action;
            public float Time => tick*BeachMatch.Dt;
        }
        internal sealed class Point
        {
            internal readonly List<Frame> frames=new List<Frame>();
            internal readonly List<int> marks=new List<int>();
            internal readonly List<byte[]> poses=new List<byte[]>();
            internal int highlight,server,set,us,them,winner;
            internal float quality;
            internal string reason;
            internal long file=-1;
            internal float End => frames.Count==0 ? 0 : frames[frames.Count-1].Time;
            internal int At(float t)
            {
                int low=0,high=frames.Count-1;
                while(low<high)
                {
                    int mid=(low+high+1)/2;
                    if(frames[mid].Time>t+.00001f) high=mid-1; else low=mid;
                }
                return low;
            }
        }
        internal readonly List<Point> history=new List<Point>();
        internal Point Current => history[history.Count-1];
        private readonly Transform[] nodes;
        private readonly Stream file;
        private readonly float[] input,a,b;
        private readonly byte[] buffer;
        private readonly Stack<byte[]> pool=new Stack<byte[]>();
        private readonly int bytes;
        internal BeachTape(BeachPose[] actors)
        {
            var parts=new List<Transform>();
            foreach(var p in actors) parts.AddRange(p.Body.Root.GetComponentsInChildren<Transform>(true));
            nodes=parts.ToArray();
            input=new float[nodes.Length*10]; a=new float[input.Length]; b=new float[input.Length];
            buffer=new byte[bytes=input.Length*4];
            try
            {
                var path=Path.Combine(Application.temporaryCachePath,"pv-sand-"+Guid.NewGuid().ToString("N")+".tmp");
                file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
            }
            catch (Exception e) when(e is IOException || e is UnauthorizedAccessException)
            { file=new MemoryStream(); }
        }
        internal void Reset()
        {
            history.Clear();
            file.SetLength(0);
            file.Seek(0,SeekOrigin.Begin);
        }
        internal void Start(BeachMatch g)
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
            history.Add(new Point{server=g.Rules.Server,set=g.Rules.SetNumber});
            Capture(g);
        }
        internal void Capture(BeachMatch g)
        {
            var q=Current;
            if(g.Tick%2!=0 && g.Event==null && !g.Rules.RallyOver) return;
            var frame=new Frame{tick=g.Tick,ball=g.Ball.Position,velocity=g.Ball.Velocity,
                spin=g.Ball.Rotation,net=g.Ball.Net,action=g.Event,last=g.Rules.LastPlayer,
                hits=g.Hits,touches=g.Rules.Touches};
            if(g.Event!=null && g.LastActor>=0)
            {
                q.marks.Add(q.frames.Count);
                float weight=g.Strength+(g.LastActor==0 ? .19f : 0)+.026f*g.Hits;
                if(weight>=q.quality) {q.quality=weight; q.highlight=q.frames.Count;}
            }
            if(g.Rules.RallyOver)
            {
                q.winner=g.Rules.Winner; q.reason=g.Rules.Reason;
                q.us=g.Rules.Points(0);q.them=g.Rules.Points(1);
                if(q.marks.Count==0)q.highlight=q.frames.Count;
            }
            q.frames.Add(frame);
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
                if(file.Position!=at)file.Position=at;
                for(int pos=0;pos<bytes;)
                {
                    int n=file.Read(buffer,pos,bytes-pos);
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
            v.ball=Vector3.Lerp(v.ball,w.ball,f); v.spin=Quaternion.Slerp(v.spin,w.spin,f);
            return v;
        }
        private static Vector3 Vec(float[] x,int j) => new Vector3(x[j],x[j+1],x[j+2]);
        private static Quaternion Rot(float[] x,int j) => new Quaternion(x[j],x[j+1],x[j+2],x[j+3]);
        public void Dispose() {file.Dispose();pool.Clear();history.Clear();}
    }
}
