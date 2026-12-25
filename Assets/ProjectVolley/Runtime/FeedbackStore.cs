using System;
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

        private static void WritePcm(Stream file, float[] samples, int channels, int rate)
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
        }
    }
}
