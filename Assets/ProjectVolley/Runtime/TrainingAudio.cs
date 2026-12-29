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
        private bool disposed, alternate;

        public TrainingAudio(GameObject host)
        {
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0;
            source.dopplerLevel = 0;
            source.bypassReverbZones = true;

            var sound = new Contact(0.20, 173);
            sound.Thump(0, 164, 75, .046, .88);
            sound.Thump(.002, 417, 56, .019, .27);
            sound.Noise(0, .011, .20, .96);
            sound.Noise(.006, .022, .07, .31);
            pass = sound.Clip("Leather on forearms", .38);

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

        public void Pass() => Play(pass);
        public void Floor() => Play(floor);
        public void Net(float speed)
        {
            if (!disposed && source && source.isActiveAndEnabled && net)
                source.PlayOneShot(net, Mathf.Lerp(.36f,1.25f,Mathf.InverseLerp(1,20,speed)));
        }
        public void Land() => Play(land);
        public void Footstep() => Play((alternate = !alternate) ? left : right);

        private void Play(AudioClip clip)
        {
            if (!disposed && source && source.isActiveAndEnabled && clip)
                source.PlayOneShot(clip);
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
            foreach (var clip in new[] { pass, floor, net, land, left, right })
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
