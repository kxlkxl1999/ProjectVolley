using System;
using UnityEngine;

namespace ProjectVolley
{
    // Sand cues use foot contacts from the gait solver. Keep pitch and pan
    // local to each player, independent of the indoor court and the ball.
    internal sealed class BeachSound
    {
        private readonly AudioClip[] clips=new AudioClip[8];
        private readonly AudioSource[] sources=new AudioSource[5];
        private readonly float[] priorSpeed=new float[4],fall=new float[4],last=new float[5];
        private readonly int[] variants=new int[4];
        private readonly bool testing;
        private readonly Camera camera;
        internal Action<int,int,int,float,float,float> Log;
        private readonly System.Random random=new System.Random(182);

        internal BeachSound(GameObject root,Camera camera,bool testing)
        {
            this.testing=testing;
            this.camera=camera;
            for(int i=0;i<clips.Length;i++)
            {
                clips[i]=Resources.Load<AudioClip>("Volley/Sand/"+i);
                if(testing && !clips[i])throw new InvalidOperationException("Missing beach sound "+i);
            }
            for(int i=0;i<sources.Length;i++)
            {
                var source=sources[i]=root.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.dopplerLevel=0;
                source.spatialBlend=0;
                source.bypassReverbZones=true;
            }
        }
        internal void Reset()
        {
            for(int i=0;i<sources.Length;i++)
            {
                sources[i].Stop();
                last[i]=-1;
                if(i<4)fall[i]=priorSpeed[i]=0;
            }
        }

        internal void Tick(BeachMatch g,Vector3 ballSpeed,bool landed,int cam)
        {
            for(int i=0;i<4;i++)
            {
                var p=g.Players[i];
                float speed=BeachMatch.Flat(p.velocity).magnitude;
                float previous=priorSpeed[i];
                priorSpeed[i]=speed;
                if(p.Air) {fall[i]=Mathf.Max(fall[i],-p.velocity.y);continue;}
                float drop=fall[i]; fall[i]=0;
                if(drop>1)
                {
                    Emit(g,i,6,p.feet,Mathf.Lerp(.17f,.33f,drop/4),cam);
                    continue;
                }
                if(g.Clock-last[i]<.137f || p.action==BeachAction.Dive && g.Clock>p.meet-.145f)continue;
                bool brake=previous>2.6f && speed<=2.6f && previous-speed>.055f;
                if(!brake && (!g.Rigs[i].Planted || Mathf.Max(speed,previous)<.47f))continue;
                int n=++variants[i];
                int index=brake ? 4+n%2 : (n+i)%4;
                Emit(g,i,index,p.feet,brake ? .165f : Mathf.Lerp(.064f,.162f,speed/5.6f),cam);
            }
            // A fault can end play without the ball touching the ground.
            // Only an actual downward impact should kick up sand.
            if(g.Ball.Landed && (!landed || ballSpeed.y<-.75f && g.Ball.Velocity.y>=0) &&
                g.Clock-last[4]>.085f)
                Emit(g,4,7,g.Ball.Position,Mathf.Lerp(.066f,.30f,Mathf.Abs(ballSpeed.y)/10),cam);
        }

        private void Emit(BeachMatch g,int id,int cue,Vector3 pos,float level,int cam)
        {
            if(!clips[cue])return;
            last[id]=g.Clock;
            Vector3 delta=pos-g.Players[0].feet;
            float range=delta.magnitude;
            float pan=Vector3.Dot(camera.transform.right,delta.normalized)*.66f;
            if(cam==2)
            {
                pan=Mathf.Clamp(-pos.z*.074f,-.77f,.77f);
                level*=.49f;
            }
            else level/=1+.26f*range+.016f*range*range;
            float pitch=.89f+.18f*(float)random.NextDouble();
            Log?.Invoke(g.Tick,id,cue,level,pan,pitch);
            if(testing)return;
            var source=sources[id];
            source.panStereo=pan;
            source.pitch=pitch;
            source.PlayOneShot(clips[cue],level);
        }
    }
}
