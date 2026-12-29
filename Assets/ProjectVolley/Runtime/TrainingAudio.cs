using System;
using UnityEngine;

namespace ProjectVolley
{
    /// <summary>Short, dry contact sounds. Synthesised once and reused by every trial.</summary>
    public sealed class TrainingAudio : IDisposable
    {
        private const int Rate = 24000;
        private readonly AudioSource source;
        private readonly AudioClip pass, floor, net, land, left, right;
        private readonly AudioClip glance, fingers, instep;
        private bool disposed, alternate;

        public TrainingAudio(GameObject host)
        {
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0;
            source.dopplerLevel = 0;
            source.bypassReverbZones = true;

            SetSound=Fingers();
            SpikeSound=Leather("Palm",162,.052,1.26f,.78,89);
            ServeSound=Leather("Service",181,.042,.91,.76,173);
            PokeSound=Leather("Knuckles",224,.026,.42,.41,101);
            BlockSound=Leather("Block",181,.037,.59,.68,163);

            var sound = new Contact(0.20, 173);
            sound.Thump(0, 164, 75, .046, .88);
            sound.Thump(.002, 417, 56, .019, .27);
            sound.Noise(0, .011, .20, .96);
            sound.Noise(.006, .022, .07, .31);
            pass = sound.Clip("Leather on forearms", .38);

            // Shorter, damped contacts without the low court resonance.
            sound = new Contact(.16, 241);
            sound.Thump(0, 117, 46, .024, .51);
            sound.Thump(.001, 284, 74, .010, .12);
            sound.Noise(0, .014, .32, .69);
            sound.Noise(.002, .022, .17, .52);
            glance = sound.Clip("Ball on body", .29);

            sound = new Contact(.115, 251);
            sound.Thump(0, 236, 82, .017, .38);
            sound.Thump(.001, 543, 113, .010, .14);
            sound.Noise(0, .007, .74, .72);
            sound.Noise(.003, .016, .36, .37);
            fingers = sound.Clip("Ball on fingers", .33);

            sound = new Contact(.16, 257);
            sound.Thump(0, 196, 65, .024, .51);
            sound.Thump(.002, 423, 76, .015, .27);
            sound.Noise(0, .006, .87, .67);
            sound.Noise(.004, .021, .45, .41);
            instep = sound.Clip("Ball on shoe upper", .32);

            sound = new Contact(.25, 187);
            sound.Thump(0, 138, 53, .063, .95);
            sound.Thump(.001, 338, 48, .031, .30);
            sound.Thump(.004, 84, 8, .052, .35);
            sound.Noise(0, .007, .45, .95);
            sound.Noise(.016, .014, .13, .18);
            floor = sound.Clip("Ball on maple", .34);

            sound = new Contact(.21, 191);
            sound.Thump(0, 176, 31, .027, .29);
            sound.Noise(0, .034, .039, .86);
            sound.Noise(.013, .012, .44, .46);
            sound.Noise(.036, .031, .11, .54);
            sound.Noise(.069, .021, .23, .21);
            net = sound.Clip("Net cord flutter", .18);

            sound = new Contact(.26, 227);
            sound.Shoe(0, 91, .86);
            sound.Shoe(.039, 105, .74);
            sound.Scuff(.071, 1170, .18);
            land = sound.Clip("Two foot landing", .29);

            sound = new Contact(.15, 229);
            sound.Shoe(0, 126, .75);
            sound.Scuff(.028, 1410, .13);
            left = sound.Clip("Left shoe", .13);
            sound = new Contact(.15, 233);
            sound.Shoe(0, 119, .73);
            sound.Scuff(.033, 1290, .09);
            right = sound.Clip("Right shoe", .12);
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

        internal static AudioClip Leather(string name,double hz,double decay,double snap,double skin,int seed)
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

        internal readonly AudioClip SetSound,SpikeSound,ServeSound,PokeSound,BlockSound;
        internal void PlayContact(TrainingTrial trial,bool audible)
        {
            var r=trial.Report;
            bool platform=r.bodyPart!=null && r.bodyPart.Contains("前臂");
            AudioClip clip=trial.IsServe ? ServeSound : r.action switch
            {
                "拦网" => BlockSound,
                "扣球" => SpikeSound,
                "吊球" or "处理球" or "二次进攻" => PokeSound,
                "下手调整" => pass,
                _ when trial.IsSet => SetSound,
                _ when platform => pass,
                _ when r.bodyPart=="左手" || r.bodyPart=="右手" || r.bodyPart=="手背" => fingers,
                _ => pass
            };
            // Record the selected sample in offline input checks too.
            r.contactCue=clip ? clip.name : "";
            if(audible) Play(clip);
        }
        public void Floor() => Play(floor);
        internal void Deflect(ReboundEvent[] events, int first)
        {
            if (events == null) return;
            // Several surfaces can be struck during one 120 Hz step. Give
            // that transient to the strongest contact, even if it was first.
            int strongest = -1;
            float speedChange = 0;
            for (int i = first; i < events.Length; i++)
            {
                var hit = events[i];
                float change = (hit.outgoing - hit.incoming).magnitude;
                if (change <= speedChange) continue;
                // A weak re-touch while the same patch is still ringing
                // shares its tail. A fresh hard impact always sounds.
                if (first > 0 && change < 2.5f && hit.time - events[first-1].time < .045f &&
                    hit.surface == events[first-1].surface) continue;
                strongest = i;
                speedChange = change;
            }
            if (strongest < 0) return;
            string part = events[strongest].surface;
            AudioClip clip = part switch
            {
                "左脚" or "右脚" => instep,
                "左前臂" or "右前臂" or "左手腕" or "右手腕" => pass,
                "左手掌" or "右手掌" => fingers,
                _ when part != null && part.Contains("指") => fingers,
                _ => glance
            };
            // Ball mass is constant, so the impulse ratio is the ratio of
            // velocity changes. Let a grazing contact approach silence.
            Play(clip, Mathf.Clamp01(speedChange / 14f));
        }
        public void Net(float speed) => Play(net, Mathf.Lerp(.36f,1.25f,Mathf.InverseLerp(1,20,speed)));
        public void Land() => Play(land);
        public void Footstep() => Play((alternate = !alternate) ? left : right);

        private void Play(AudioClip clip, float gain = 1)
        {
            if (!disposed && source && source.isActiveAndEnabled && clip)
                source.PlayOneShot(clip, gain);
        }

        public void Silence()
        {
            if (!disposed && source) source.Stop();
            alternate = false;
        }

        public void Dispose()
        {
            if (disposed) return;
            Silence();
            disposed = true;
            if (source) UnityEngine.Object.Destroy(source);
            foreach (var clip in new[] { pass, floor, net, land, left, right, glance, fingers, instep,
                SetSound, SpikeSound, ServeSound, PokeSound, BlockSound })
                if (clip) UnityEngine.Object.Destroy(clip);
        }

        internal AudioClip NetSound => net;
        internal AudioClip PlatformSound => pass;

        internal sealed class Contact
        {
            private readonly float[] samples;
            private readonly System.Random random;

            public Contact(double seconds, int seed)
            {
                samples = new float[(int)(seconds * Rate)];
                random = new System.Random(seed);
            }

            // Brief pressure rise, then relaxation towards the shell's resting resonance.
            public void Thump(double delay, double hz, double drop, double decay, double gain)
            {
                int start = (int)(delay * Rate);
                for (int i = start; i < samples.Length; i++)
                {
                    double t = (i - start) / (double)Rate;
                    double turns = hz * t + drop * .012 * (1 - Math.Exp(-t / .012));
                    samples[i] += (float)(gain * Math.Sin(2 * Math.PI * turns) * Math.Exp(-t / decay));
                }
            }

            public void Noise(double delay, double decay, double bandwidth, double gain)
            {
                int start = (int)(delay * Rate);
                double low = 0, baseLine = 0;
                for (int i = start; i < samples.Length; i++)
                {
                    double t = (i - start) / (double)Rate;
                    low += bandwidth * (random.NextDouble() * 2 - 1 - low);
                    baseLine += .018 * (low - baseLine);
                    samples[i] += (float)(gain * (low - baseLine) * Math.Exp(-t / decay));
                }
            }

            public void Shoe(double delay, double hz, double gain)
            {
                Thump(delay, hz, 32, .034, gain);
                Noise(delay, .023, .087, gain);
                Noise(delay + .01, .009, .29, .53 * gain);
            }

            public void Scuff(double delay, double hz, double gain)
            {
                int start = (int)(delay * Rate);
                double phase = 0;
                for (int i = start; i < samples.Length; i++)
                {
                    double t = (i - start) / (double)Rate;
                    phase += 2 * Math.PI / Rate * (hz + 120 * Math.Sin(143 * t) + 90 * random.NextDouble());
                    double envelope = (1 - Math.Exp(-t / .006)) * Math.Exp(-t / .021);
                    samples[i] += (float)(gain * envelope * Math.Sin(phase));
                }
                Noise(delay, .022, .55, gain);
            }

            public AudioClip Clip(string name, double peak)
            {
                double maximum = .001;
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] *= Math.Min(1f, i / 9f) * Math.Min(1f, (samples.Length - i - 1) / 384f);
                    maximum = Math.Max(maximum, Math.Abs(samples[i]));
                }
                float scale = (float)(peak / maximum);
                for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
                AudioClip clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
                clip.SetData(samples, 0);
                return clip;
            }
        }
    }
}
