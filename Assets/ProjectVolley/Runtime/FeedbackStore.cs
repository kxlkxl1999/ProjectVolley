using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ProjectVolley
{
    internal static class FeedbackStore
    {
        [Serializable]
        private sealed class Entry
        {
            public int version = 2;
            public string trialId, savedUtc, summary, text, audioFile, trajectoryFile;
            public int channels, sampleRate, sampleFrames;
        }

        internal readonly struct Voice
        {
            internal readonly float[] samples;
            internal readonly int channels, rate;
            internal float Seconds => samples.Length / (float)channels / rate;

            internal Voice(float[] samples, int channels, int rate)
            {
                this.samples = samples;
                this.channels = channels;
                this.rate = rate;
            }
        }

        // Count committed attachments only. A lone WAV can be the result of
        // an interrupted save before the metadata was published.
        internal static int VoiceCount(string folder, string trialId)
        {
            if (!Directory.Exists(folder)) return 0;
            int count = 0;
            foreach (string path in Directory.EnumerateFiles(folder, trialId + "_*.wav"))
                if (File.Exists(Path.ChangeExtension(path, "json"))) count++;
            return count;
        }

        // Each recording stays a standalone note with its own trajectory.
        // Only discard a draft once its JSON has committed. If a later write
        // fails, retry just the remaining clips without repeating the text.
        internal static void SavePending(string folder, string id, string summary, string telemetry,
            ref string text, List<Voice> pending, Action<Stream> saveTrajectory)
        {
            if (pending.Count == 0)
            {
                Save(folder, id, summary, telemetry, text, null, 0, 0, saveTrajectory);
                return;
            }
            while (pending.Count > 0)
            {
                Voice voice = pending[0];
                Save(folder, id, summary, telemetry, text, voice.samples, voice.channels, voice.rate, saveTrajectory);
                pending.RemoveAt(0);
                text = "";
            }
        }

        // A complete JSON file is the commit marker. Write all sidecars before publishing it.
        internal static string Save(string folder, string id, string summary, string telemetry,
            string text, float[] samples, int channels, int rate, Action<Stream> saveTrajectory = null)
        {
            if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException(nameof(id));
            if (string.IsNullOrWhiteSpace(text) && samples == null)
                throw new ArgumentException(nameof(text));
            if (samples != null && (channels < 1 || rate < 1 || samples.Length == 0 || samples.Length % channels != 0))
                throw new ArgumentException(nameof(samples));
            telemetry = telemetry?.Trim();
            if (string.IsNullOrEmpty(telemetry) || !telemetry.StartsWith("{") || !telemetry.EndsWith("}"))
                throw new ArgumentException(nameof(telemetry));
            Directory.CreateDirectory(folder);
            string name = id + "_" + Guid.NewGuid().ToString("N");
            var entry = new Entry
            {
                trialId = id, savedUtc = DateTime.UtcNow.ToString("O"), summary = summary, text = text.Trim(),
                trajectoryFile = saveTrajectory == null ? "" : name + ".jsonl.gz",
                audioFile = samples != null ? name + ".wav" : "",
                channels = samples != null ? channels : 0, sampleRate = samples != null ? rate : 0,
                sampleFrames = samples != null ? samples.Length / channels : 0
            };
            string metadata = JsonUtility.ToJson(entry);
            string json = metadata.Substring(0, metadata.Length - 1) + ",\"telemetry\":" + telemetry + "}";
            string path = Path.Combine(folder, name + ".json");
            string wav = Path.Combine(folder, name + ".wav");
            string track = Path.Combine(folder, entry.trajectoryFile);
            bool ownsWav = false, ownsTrack = false, ownsTmp = false;
            try
            {
                if (saveTrajectory != null)
                {
                    using var file = new FileStream(track, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    ownsTrack = true;
                    saveTrajectory(file);
                }
                if (samples != null)
                {
                    using (var file = new FileStream(wav, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        ownsWav = true;
                        WritePcm(file, samples, channels, rate);
                    }
                }
                using (var file = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTmp = true;
                    using var writer = new StreamWriter(file, new UTF8Encoding(false));
                    writer.Write(json);
                }
                File.Move(path + ".tmp", path);
                return path;
            }
            catch
            {
                if (ownsWav) File.Delete(wav);
                if (ownsTmp) File.Delete(path + ".tmp");
                if (ownsTrack) File.Delete(track);
                throw;
            }
        }

        internal static void WritePcm(Stream file, float[] samples, int channels, int rate)
        {
            using var w = new BinaryWriter(file, Encoding.ASCII, true);
            int size = checked(samples.Length * 2);
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + size);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)channels);
            w.Write(rate);
            w.Write(rate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(size);
            foreach (float f in samples)
                w.Write((short)Mathf.RoundToInt(Mathf.Clamp(f, -1, 1) * 32767f));
        }

        internal static void Verify(string tempDirectory)
        {
            const string text = "一传偏左，想要更低的来球。\n“二次” \"试验\"";
            const string trial = "DEF-001-test";
            const string data = "{\"time\":0.8}";
            var samples = new float[] { 0, 1, -1, 0 };
            Directory.CreateDirectory(tempDirectory);
            int originalFiles = Directory.GetFiles(tempDirectory).Length;
            bool rolledBack = false;
            try
            {
                Save(tempDirectory,trial,"test",data,text,samples,1,16000,stream =>
                {
                    stream.WriteByte(42);
                    throw new IOException("Simulated interruption");
                });
            }
            catch (IOException) { rolledBack = true; }
            if (!rolledBack || Directory.GetFiles(tempDirectory).Length != originalFiles)
                throw new InvalidDataException("Interrupted save left sidecars");
            string first = Save(tempDirectory, trial, "中文测试", data, text, samples, 1, 16000);
            string second = Save(tempDirectory, trial, "中文测试", data, text, null, 0, 0);
            string raw = File.ReadAllText(first, new UTF8Encoding(false, true));
            var record = JsonUtility.FromJson<Entry>(raw);
            var other = JsonUtility.FromJson<Entry>(File.ReadAllText(second));
            if (record.text != text || record.trialId != trial || !raw.Contains("\"telemetry\":" + data) ||
                first == second || other.audioFile != "" || other.text != text ||
                record.audioFile != Path.GetFileNameWithoutExtension(first) + ".wav")
                throw new InvalidDataException("反馈数据或关联错误");
            byte[] bytes = File.ReadAllBytes(Path.Combine(tempDirectory, record.audioFile));
            if (bytes.Length != 52 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(bytes, 8, 8) != "WAVEfmt " || BitConverter.ToInt32(bytes, 24) != 16000 ||
                BitConverter.ToInt32(bytes, 40) != 8 || BitConverter.ToInt16(bytes, 46) != 32767 ||
                BitConverter.ToInt16(bytes, 48) != -32767)
                throw new InvalidDataException("反馈录音格式错误");
            VerifyVoices(Path.Combine(tempDirectory, "SameBall"));
        }

        private static void VerifyVoices(string folder)
        {
            const string id = "R01-SRV-004-0082";
            const string data = "{\"drill\":\"SRV-004\",\"number\":82}";
            var pending = new List<Voice>();
            string text = "";
            int track = 1;
            void Commit() => SavePending(folder, id, "test", data, ref text, pending, stream =>
            {
                stream.WriteByte((byte)track);
                if (track++ == 3) throw new IOException("Interrupted third recording");
            });
            pending.Add(new Voice(new float[] { .25f }, 1, 16000));
            Commit();
            string original = Directory.GetFiles(folder, "*.json")[0];
            string metadata = File.ReadAllText(original);
            pending.Add(new Voice(new float[] { .5f }, 1, 24000));
            pending.Add(new Voice(new float[] { .75f }, 1, 48000));
            text = "补充";
            bool interrupted = false;
            try { Commit(); }
            catch (IOException) { interrupted = true; }
            if (!interrupted || pending.Count != 1 || text.Length != 0 || VoiceCount(folder, id) != 2 ||
                Directory.GetFiles(folder).Length != 6)
                throw new InvalidDataException("Voice retry lost drafts or duplicated a committed note");
            Commit();
            if (pending.Count != 0 || VoiceCount(folder, id) != 3 || File.ReadAllText(original) != metadata ||
                Directory.GetFiles(folder).Length != 9)
                throw new InvalidDataException("Repeated voice notes overwrote the same trial");

            var menu = new ArchiveMenu();
            menu.Open(folder);
            int index = 3, seen = 0;
            foreach (var note in menu.Records)
            {
                if (!note.Playable || note.trialId != id || note.telemetry.number != 82 ||
                    note.voiceNumber != index-- || note.voiceCount != 3)
                    throw new InvalidDataException("Voice notes missing from archive");
                byte[] wav = File.ReadAllBytes(Path.Combine(folder, note.audioFile));
                int marker = File.ReadAllBytes(note.path)[0];
                int seq = marker == 4 ? 3 : marker;
                if (seq < 1 || seq > 3 || Path.ChangeExtension(note.audioFile, "jsonl.gz") != note.trajectoryFile ||
                    BitConverter.ToInt16(wav, 44) != Mathf.RoundToInt(seq * .25f * 32767f) ||
                    BitConverter.ToInt32(wav, 24) != (seq == 1 ? 16000 : seq == 2 ? 24000 : 48000) ||
                    note.text != (seq == 2 ? "补充" : ""))
                    throw new InvalidDataException("Voice note audio or trajectory mismatch");
                seen |= 1 << seq;
            }
            if (seen != 14 || index != 0) throw new InvalidDataException("Missing voice note");
            Debug.Log("Feedback check: three separate WAV notes for one ball, retry and archive passed.");
        }
    }
}
