using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace ProjectVolley
{
    // UTF-8 JSON Lines inside gzip. The first row identifies the trial and rig.
    // Every subsequent row is the command consumed and the state AFTER that tick.
    internal sealed partial class ReplayTake
    {
        [Serializable] private sealed class Header
        {
            public string format, trialId, athleteJson;
            public int hz, count, launch, contact, landing, bookmark;
            public string[] nodes;
            public TrialReport report;
        }

        [Serializable] private sealed class Row
        {
            public int tick;
            public Frame state;
            public Pose[] local;
        }

        private const string Format = "ProjectVolley/1";
        private string archivedProfile;
        internal string ArchivedId { get; private set; }
        internal int Bookmark { get; private set; }
        internal Frame At(int index) => frames[(start+index) % Capacity];

        internal void Write(Stream file, string id, TrialReport report, Transform[] rig,
            AthleteProfile profile, int bookmark)
        {
            if (Count < 1) throw new InvalidDataException("Empty trajectory");
            var header = new Header {
                format = Format, hz = Rate, nodes = Array.ConvertAll(rig, n => n.name),
                count = Count, launch = Launch, contact = Contact, landing = Landing,
                bookmark = bookmark, trialId = id, report = report,
                athleteJson = archivedProfile ?? JsonUtility.ToJson(profile)
            };
            using var compressed = new GZipStream(file,System.IO.Compression.CompressionLevel.Fastest,true);
            using var writer = new StreamWriter(compressed,new UTF8Encoding(false));
            writer.WriteLine(JsonUtility.ToJson(header));
            var row = new Row { local = new Pose[rig.Length] };
            for (int i = 0; i < Count; i++)
            {
                row.tick = i;
                row.state = At(i);
                Array.Copy(pose, ((start+i)%Capacity)*rig.Length, row.local, 0, rig.Length);
                writer.WriteLine(JsonUtility.ToJson(row));
            }
            writer.WriteLine("{\"complete\":" + Count + "}");
        }

        internal static ReplayTake Read(Stream file, string id, Transform[] rig)
        {
            using var compressed = new GZipStream(file,CompressionMode.Decompress,true);
            using var reader = new StreamReader(compressed,new UTF8Encoding(false,true));
            var buffer = new char[32768];
            string Next()
            {
                int n = 0, c;
                while ((c=reader.Read()) >= 0 && c != '\n')
                {
                    if (n == buffer.Length) throw new InvalidDataException("Oversize replay record");
                    buffer[n++] = (char)c;
                }
                if (c < 0) throw new EndOfStreamException();
                return new string(buffer,0,n).TrimEnd('\r');
            }
            var h = JsonUtility.FromJson<Header>(Next());
            if (h == null || h.format != Format || h.hz != Rate || h.count < 1 || h.count > Capacity ||
                h.nodes?.Length != rig.Length || h.report == null || h.trialId != id)
                throw new InvalidDataException("Unknown trajectory or wrong trial");
            foreach (int tick in new[] { h.launch,h.contact,h.landing,h.bookmark })
                if (tick < -1 || tick >= h.count) throw new InvalidDataException("Invalid event");
            for (int n=0; n<rig.Length; n++)
                if (h.nodes[n] != rig[n].name) throw new InvalidDataException("Rig mismatch");
            var take = new ReplayTake(rig.Length) {
                Count = h.count, Launch = h.launch, Contact = h.contact, Landing = h.landing,
                Report = h.report, ArchivedId = id, Bookmark = h.bookmark, archivedProfile = h.athleteJson
            };
            for (int i = 0; i < h.count; i++)
            {
                var row = JsonUtility.FromJson<Row>(Next());
                if (row == null || row.tick != i || row.local?.Length != rig.Length ||
                    !(row.state.ball.sqrMagnitude < 1e6f && row.state.center.sqrMagnitude < 1e6f))
                    throw new InvalidDataException("Bad replay frame");
                take.frames[i] = row.state;
                Array.Copy(row.local,0,take.pose,i*rig.Length,rig.Length);
            }
            if (Next() != "{\"complete\":" + h.count + "}" || reader.Read() != -1)
                throw new InvalidDataException("Incomplete trajectory");
            return take;
        }
    }
}
