using System;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        internal float SandClearance(int i)
        {
            var foot=limbs[i].shoe;
            return foot.position.y-SoleHeight(i,foot.rotation);
        }

        internal float SandClearance() => Mathf.Min(SandClearance(0),SandClearance(1));
        internal float SandHip => hips.position.y;
    }

    // 0-3 steps, 4-5 braking, 6 landing, 7 bounce. The hands have their
    // own resonances. A simultaneous heel strike must not repitch the ball.
    internal sealed class BeachSound : IDisposable
    {
        internal const int Slide=8,Set=9,Spike=10,Serve=11,Poke=12,Block=13,Body=14,Pass=15,Net=16,Water=17,Brush=18;
        private readonly AudioClip[] clips=new AudioClip[Brush+1];
        private readonly float[] lastContact=new float[4];
        private readonly AudioSource[] sources=new AudioSource[16];
        private readonly float[] priorSpeed=new float[4],fall=new float[4],last=new float[5];
        private readonly float[] brakeUntil=new float[4],slideSpeed=new float[4];
        private readonly int[] variants=new int[4];
        private readonly bool[] sliding=new bool[4];
        private readonly bool[,] lifted=new bool[4,2];
        private const float ContactGap=.001f;
        private int next;
        private readonly bool testing;
        private readonly Camera camera;
        private Vector3 eye, right;
        internal Action<int,int,int,float,float,float> Log;
        private readonly System.Random random=new System.Random(182);

        internal BeachSound(GameObject root,Camera camera,bool testing,TrainingAudio audio)
        {
            this.testing=testing;
            this.camera=camera;
            for(int i=0;i<Slide;i++)
            {
                clips[i]=Resources.Load<AudioClip>("Volley/Sand/"+i);
                if(testing && !clips[i])throw new InvalidOperationException("Missing beach sound "+i);
            }
            clips[Slide]=SlideOverSand();
            clips[Set]=Fingers();
            clips[Spike]=Leather("Palm",162,.052,1.26f,.78,89);
            clips[Serve]=Leather("Service",181,.042,.91,.76,173);
            clips[Poke]=Leather("Knuckles",224,.026,.42,.41,101);
            clips[Block]=Leather("Block",181,.037,.59,.68,163);
            clips[Body]=Leather("Glance",132,.036,.21,.61,131);
            clips[Pass]=audio.PlatformSound;
            clips[Net]=audio.NetSound;
            clips[Water]=Splash();
            clips[Brush]=Leather("Secondary impact",148,.031,.19,.57,193);
            for(int i=0;i<sources.Length;i++)
            {
                var source=sources[i]=root.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.dopplerLevel=0;
                source.spatialBlend=0;
                source.bypassReverbZones=true;
            }
        }

        private static AudioClip Splash()
        {
            var c=new TrainingAudio.Contact(.49,561);
            c.Noise(0,.056,.23,.78);
            c.Noise(.022,.042,.63,.35);
            c.Noise(.065,.081,.21,.32);
            for(int i=0;i<12;i++)
            {
                double t=.048+.014*i+.003*(i%3);
                c.Noise(t,.008,.52,.19-.009*i);
                c.Thump(t,473+(199*i)%754,-154,.013,.085-.004*i);
            }
            return c.Clip("Shore splash",.60);
        }

        private static AudioClip Fingers()
        {
            // Arrival on two hands, a few milliseconds apart. The fingers
            // damp the low resonance before the wrists release the ball.
            var c=new TrainingAudio.Contact(.152,311);
            c.Noise(0,.011,.43,.66);
            c.Noise(.006,.018,.29,.58);
            c.Noise(.018,.014,.55,.44);
            c.Thump(.005,224,68,.018,.32);
            c.Thump(.009,483,82,.013,.16);
            c.Thump(.017,715,133,.011,.08);
            return c.Clip("Fingers",.42);
        }

        private static AudioClip Leather(string name,double hz,double decay,double snap,double skin,int seed)
        {
            var c=new TrainingAudio.Contact(.23,seed);
            // A short palm slap contains several broad modes and rushing
            // air. Let the shell ring underneath with less energy than the
            // attack, especially when the hand is open.
            c.Noise(0,.009,.95,1.28*snap);
            c.Noise(.002,.024,.31,.78*skin);
            c.Noise(.006,.014,.62,.52*snap);
            c.Noise(.012,.045,.12,.31*snap);
            c.Thump(.001,hz,89,decay,.76*skin);
            c.Thump(.001,1.54*hz,41,.028,.35*skin);
            c.Thump(.003,2.73*hz,135,.018,.32*skin);
            c.Thump(.002,4.21*hz,213,.010,.27*snap);
            c.Thump(.007,6.7*hz,167,.010,.14*snap);
            return c.Clip(name,.55);
        }

        // Broad contact is a sequence of grain displacements. Layer the
        // existing sand recordings with staggered onsets and a fading tail.
        private AudioClip SlideOverSand()
        {
            if(!clips[4] || !clips[5] || !clips[6])return null;
            int rate=clips[4].frequency;
            var samples=new float[rate*3/4];
            void Scatter(int index,float when,float speed,float gain)
            {
                var c=clips[index];
                var data=new float[c.samples];
                if(!c.GetData(data,0))return;
                int start=(int)(when*rate);
                for(int i=start;i<samples.Length;i++)
                {
                    float f=(i-start)*speed*c.frequency/rate;
                    int k=(int)f;
                    if(k>=data.Length-1)break;
                    samples[i]+=gain*Mathf.Lerp(data[k],data[k+1],f-k);
                }
            }
            Scatter(6,0,.92f,.52f);
            Scatter(4,.018f,1.04f,.60f);
            Scatter(5,.101f,.87f,.42f);
            Scatter(4,.203f,.79f,.21f);
            float peak=.001f;
            for(int i=0;i<samples.Length;i++)
            {
                samples[i]*=Mathf.Clamp01((samples.Length-i-1)/512f);
                peak=Mathf.Max(peak,Mathf.Abs(samples[i]));
            }
            for(int i=0;i<samples.Length;i++)samples[i]*=.65f/peak;
            var clip=AudioClip.Create("Sand slide",samples.Length,1,rate,false);
            clip.SetData(samples,0);
            return clip;
        }

        internal void Reset()
        {
            foreach(var source in sources)source.Stop();
            Array.Clear(lifted,0,lifted.Length);
            for(int i=0;i<lastContact.Length;i++)lastContact[i]=-1;
            for(int i=0;i<5;i++)
            {
                last[i]=-1;
                if(i==4)break;
                fall[i]=priorSpeed[i]=slideSpeed[i]=0;
                brakeUntil[i]=-1;
                sliding[i]=false;
            }
        }

        // During the final stride the dive pose overrides the gait. A foot
        // must lift clear before its next contact can sound, even if the
        // other foot remains planted. Track both through the sound cooldown.
        private bool DivePlant(int id,AthleteView body)
        {
            bool planted=false;
            for(int foot=0;foot<2;foot++)
            {
                float gap=body.SandClearance(foot);
                if(gap>.005f)lifted[id,foot]=true;
                else if(gap<=ContactGap && lifted[id,foot])
                {
                    planted=true;
                    lifted[id,foot]=false;
                }
            }
            return planted;
        }

        internal void Tick(BeachMatch g,Vector3 ballSpeed,bool landed,int cam,bool net,Vector3 eye,Quaternion gaze)
        {
            // The automatic player follows the ball independently of ViewYaw.
            // Use the same physics-step eye and orientation as the recorded view.
            this.eye=eye;
            right=cam==0 ? gaze*Vector3.right : camera.transform.right;
            if(g.LastActor>=0 && g.Impact!=null)
            {
                var contact=g.Impact;
                lastContact[contact.player]=contact.Time;
                float impulse=(contact.outgoing-contact.incoming).magnitude;
                int cue=g.Event switch {
                    "发球"=>Serve,"扣球"=>Spike,"轻拍"=>Poke,"拦网"=>Block,
                    "二传" when g.Players[contact.player].action==BeachAction.Set=>Set,
                    "一传" or "二传" or "扑救"=>Pass,_=>Body
                };
                float touch=Mathf.InverseLerp(1,23,impulse);
                float volume=cue==Set ? .54f : cue==Body ? .62f : cue==Poke ? .60f : 1;
                Emit(g,contact.player,cue,contact.point,volume*Mathf.Lerp(.32f,1.05f,touch),cam);
            }
            // Separate body impacts can belong to one legal play. Keep the
            // faint, nearly simultaneous pad contacts in the primary cue.
            var brushes=g.Brushes;
            if(brushes!=null)foreach(var hit in brushes)
            {
                if(hit.tick!=g.Tick || hit.Time-lastContact[hit.player]<.018f)continue;
                float change=(hit.outgoing-hit.incoming).magnitude;
                if(change<1.5f)continue;
                lastContact[hit.player]=hit.Time;
                Emit(g,hit.player,Brush,hit.point,Mathf.Lerp(.12f,.67f,Mathf.InverseLerp(1.5f,18,change)),cam);
            }
            if(net)Emit(g,4,Net,g.Ball.Position,Mathf.Lerp(.36f,1.25f,ballSpeed.magnitude/20),cam);

            for(int i=0;i<4;i++)
            {
                var p=g.Players[i];
                var rig=g.Rigs[i];
                float speed=BeachMatch.Flat(p.velocity).magnitude;
                float previous=priorSpeed[i];
                priorSpeed[i]=speed;
                bool dive=p.action==BeachAction.Dive;
                if(!dive || p.Air)lifted[i,0]=lifted[i,1]=false;
                if(p.Air)
                {
                    fall[i]=Mathf.Max(fall[i],-p.velocity.y);
                    brakeUntil[i]=-1;
                    continue;
                }
                float drop=fall[i]; fall[i]=0;
                if(drop>1)
                {
                    Emit(g,i,6,p.feet,Mathf.Lerp(.17f,.33f,drop/4),cam);
                    continue;
                }
                if(dive && g.Clock>p.meet-.145f)
                {
                    brakeUntil[i]=-1;
                    slideSpeed[i]=Mathf.Max(slideSpeed[i],speed);
                    // A missed ball can still end in a slide. Trigger from
                    // contact with sand, not from the button or the hit.
                    if(!sliding[i] && rig.Body.SandHip<.41f &&
                        (Mathf.Min(rig.LeftHand.y,rig.RightHand.y)<.079f || rig.Body.SandHip<.214f))
                    {
                        sliding[i]=true;
                        Emit(g,i,Slide,p.feet,Mathf.Lerp(.15f,.40f,slideSpeed[i]/5),cam);
                    }
                    continue;
                }
                sliding[i]=false;slideSpeed[i]=0;
                bool planted=dive ? DivePlant(i,rig.Body) : rig.Planted;
                if(g.Clock-last[i]<.137f)continue;
                if(previous>2.6f && speed<=2.6f && previous-speed>.055f)brakeUntil[i]=g.Clock+.104f;
                bool brake=g.Clock<brakeUntil[i];
                if(!brake && (!planted || Mathf.Max(speed,previous)<.47f))continue;
                float clearance=brake && !dive ? .018f : ContactGap;
                if(rig.Body.SandClearance()>clearance)continue;
                brakeUntil[i]=-1;
                int n=++variants[i];
                Emit(g,i,brake ? 4+n%2 : (n+i)%4,p.feet,brake ? .165f : Mathf.Lerp(.064f,.162f,speed/5.6f),cam);
            }
            var splash=g.Ball.Splash;
            if(g.Ball.InSea)
            {
                if(g.Ball.FlightTime-splash.z<BeachMatch.Dt && g.Clock-last[4]>.025f)
                {
                    last[4]=g.Clock;
                    Emit(g,4,Water,g.Ball.Position,Mathf.Lerp(.22f,.84f,splash.w),cam);
                }
            }
            else if(g.Ball.Landed && (!landed || ballSpeed.y<-.75f && g.Ball.Velocity.y>=0) &&
                g.Clock-last[4]>.085f)
                Emit(g,4,7,g.Ball.Position,Mathf.Lerp(.066f,.30f,Mathf.Abs(ballSpeed.y)/10),cam);
        }

        private void Emit(BeachMatch g,int id,int cue,Vector3 pos,float level,int cam)
        {
            if(!clips[cue])return;
            if(cue<=Slide)last[id]=g.Clock;
            bool ball=cue>Slide;
            var delta=pos-g.Players[0].feet;
            if(ball)delta.y-=1.57f;
            float range=delta.magnitude;
            // Keep the near-field level of the listener's own steps.
            var direction=cam==0 ? pos-eye : delta;
            float pan=Vector3.Dot(right,direction.normalized)*.66f;
            if(cam==2)
            {
                // Align stereo with the same screen right used for WASD,
                // including the change of end between sets.
                pan=Mathf.Clamp(Vector3.Dot(g.SideRight,pos)*.074f,-.77f,.77f);
                level*=ball ? .69f : .49f;
            }
            else if(ball)level/=1+.080f*range+.003f*range*range;
            else level/=1+.26f*range+.016f*range*range;
            float pitch=(ball ? .948f : .89f)+(ball ? .104f : .18f)*(float)random.NextDouble();
            Log?.Invoke(g.Tick,id,cue,level,pan,pitch);
            if(testing)return;
            var source=sources[next];
            next=(next+1)%sources.Length;
            source.panStereo=pan;
            source.pitch=pitch;
            source.PlayOneShot(clips[cue],level);
        }

        internal void ExportSamples(string folder)
        {
            Directory.CreateDirectory(folder);
            for(int i=0;i<clips.Length;i++)
            {
                var c=clips[i];
                var data=new float[c.samples*c.channels];
                if(!c.GetData(data,0))throw new InvalidDataException("Sound read failed "+i);
                using var stream=File.Create(Path.Combine(folder,i+".wav"));
                FeedbackStore.WritePcm(stream,data,c.channels,c.frequency);
            }
        }

        public void Dispose()
        {
            if(clips[Water])UnityEngine.Object.Destroy(clips[Water]);
            if(clips[Brush])UnityEngine.Object.Destroy(clips[Brush]);
            for(int i=Slide;i<Pass;i++)if(clips[i])UnityEngine.Object.Destroy(clips[i]);
        }
    }
}
