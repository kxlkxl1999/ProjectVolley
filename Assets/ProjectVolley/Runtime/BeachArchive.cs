using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace ProjectVolley
{
    [Serializable] internal sealed class BeachView
    {
        public float time,from,to,rate,fraction,fov,yaw,pitch,distance,aspect;
        public int frameIndex,tick,nextTick,lens,focus;
        public string phase,camera,observedUtc;
        public bool clip,paused;
        public Vector3 position,freePos,ball;
        public Quaternion rotation;

        internal bool Same(float t,int mode,int who,float x,float y,Vector3 pos,float d) =>
            t==time && mode==lens && who==focus && x==yaw && y==pitch && pos==freePos && d==distance;
    }

    // The common index fields are also read by ArchiveMenu and ReadFeedback.ps1.
    [Serializable] internal sealed class BeachReport
    {
        internal const string Drill="BCH-2V2";
        public string drill=Drill, title, build, buildId, sourceCommit, codeSha256;
        public string mode,view,result,feedbackPhase,reason,trialId;
        public int round,number,randomSeed,physicsHz,server,us,them,winner,highlight,decisionTick;
        // Number of NextDouble draws before the opening frame of this
        // point. A missing or negative offset means replay-only evidence.
        public int openingDraw=-1;
        public bool quick,swapped,auto,modified;
        public BeachView beachView;
    }

    internal sealed partial class BeachTape
    {
        private const string Schema="projectvolley.beach.v1";
        [Serializable] private sealed class Header
        {
            public string schema,encoding;
            public BeachReport report;
            public int[] marks,roots,parents;
            public string[] names;
            public int frames;
        }

        [Serializable] private sealed class Row
        {
            public Frame state;
            public string pose;
            // Each input belongs to a tick after the preceding frame, up to
            // and including state.tick. This retains odd-tick taps too.
            public MotionInput[] inputs;
        }

        internal void Write(Point p,BeachReport report,Stream output)
        {
            var h=new Header{schema=Schema,report=report,encoding="base64-le-f32:local.xyz,xyzw,scale.xyz",
                marks=p.marks.ToArray(),roots=roots,names=new string[nodes.Length],
                parents=new int[nodes.Length],frames=p.frames.Count};
            for(int i=0;i<nodes.Length;i++)
            {
                h.names[i]=nodes[i].name;
                h.parents[i]=Array.IndexOf(nodes,nodes[i].parent);
            }
            using var zip=new GZipStream(output,System.IO.Compression.CompressionLevel.Fastest,true);
            using var writer=new StreamWriter(zip,new UTF8Encoding(false),65536);
            writer.WriteLine(JsonUtility.ToJson(h));
            int tick=0;
            for(int i=0;i<p.frames.Count;i++)
            {
                // Earlier points may have moved from the pose pool to the
                // temporary match file. Both must produce identical archives.
                Read(p,i,a);
                Buffer.BlockCopy(a,0,buffer,0,bytes);
                var row=new Row{state=p.frames[i],pose=Convert.ToBase64String(buffer)};
                row.inputs=new MotionInput[row.state.tick-tick];
                p.inputs.CopyTo(tick,row.inputs,0,row.inputs.Length);
                tick=row.state.tick;
                writer.WriteLine(JsonUtility.ToJson(row));
            }
        }

        internal Point Load(string path,string id,out BeachView bookmark)
        {
            // Decode into a separate temporary stream. A long rally should
            // not double the memory cost of keeping a live match open.
            Unload();
            saved=Cache();
            try {return Decode(path,id,out bookmark);}
            catch {Unload();throw;}
        }

        private Point Decode(string path,string id,out BeachView bookmark)
        {
            using var fileIn=File.OpenRead(path);
            using var zip=new GZipStream(fileIn,CompressionMode.Decompress);
            using var reader=new StreamReader(zip,Encoding.UTF8,false,65536);
            var h=JsonUtility.FromJson<Header>(reader.ReadLine());
            var r=h.report;
            if(h.schema!=Schema || r.trialId!=id || r.buildId!=ReleaseInfo.Current.buildId ||
                r.drill!=BeachReport.Drill || r.physicsHz!=120 || h.frames<2 ||
                r.highlight<0 || r.highlight>=h.frames ||
                h.roots.Length!=4 || h.names.Length!=nodes.Length || h.parents.Length!=nodes.Length)
                throw new InvalidDataException("Unexpected beach archive");
            for(int i=0;i<4;i++)
                if(h.roots[i]!=roots[i]) throw new InvalidDataException("Player order");
            for(int i=0;i<nodes.Length;i++)
                if(h.names[i]!=nodes[i].name || h.parents[i]!=Array.IndexOf(nodes,nodes[i].parent))
                    throw new InvalidDataException("Skeleton mismatch");
            var p=new Point{id=id,imported=true,file=0,seed=r.randomSeed,openingDraw=r.openingDraw,server=r.server,set=r.round,number=r.number,
                decision=r.decisionTick,us=r.us,them=r.them,winner=r.winner,reason=r.reason,swapped=r.swapped,highlight=r.highlight,
                quick=r.quick,easy=r.mode=="Easy",auto=r.auto};
            foreach(int i in h.marks)
            {
                if(i<0 || i>=h.frames)throw new InvalidDataException("Invalid mark");
                p.marks.Add(i);
            }
            for(int i=0;i<h.frames;i++)
            {
                var row=JsonUtility.FromJson<Row>(reader.ReadLine());
                var f=row.state;
                if(row.pose.Length!=4*((bytes+2)/3) || f.actors.Length!=4 ||
                    f.tick-p.inputs.Count!=row.inputs.Length || row.inputs.Length>2 ||
                    (i==0 ? f.tick!=0 : row.inputs.Length==0) || f.last < -1 || f.last>3)
                    throw new InvalidDataException("Invalid sample");
                var pose=Convert.FromBase64String(row.pose);
                if(pose.Length!=bytes)throw new InvalidDataException("Truncated pose");
                p.Append(f);
                saved.Write(pose,0,bytes);
                p.inputs.AddRange(row.inputs);
            }
            bookmark=r.beachView;
            if(reader.ReadLine()!=null || bookmark.focus<0 || bookmark.focus>3 || bookmark.lens<0 ||
                bookmark.lens>4 || bookmark.frameIndex!=p.At(bookmark.time) ||
                bookmark.tick!=p.frames[bookmark.frameIndex].tick ||
                bookmark.nextTick!=p.frames[Math.Min(bookmark.frameIndex+1,h.frames-1)].tick ||
                !(0<=bookmark.from && bookmark.from<=bookmark.time && bookmark.time<=bookmark.to &&
                bookmark.to<=p.End+.0001f && bookmark.fov>0 && bookmark.fov<180))
                throw new InvalidDataException("Invalid bookmark");
            return p;
        }
    }
}
