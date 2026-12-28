using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    // Feedback is the source of truth for note counts. Progress stores IDs only.
    internal sealed class SkillProgress
    {
        [Serializable] private sealed class RoundState
        {
            public int round = 1;
            public string[] played = Array.Empty<string>();
            public string last = "";
        }
        [Serializable] private sealed class Note { public TrialReport telemetry = null; }
        private readonly HashSet<string> played = new HashSet<string>();
        private readonly Dictionary<string,int> notes = new Dictionary<string,int>();
        private readonly Dictionary<string,int> past = new Dictionary<string,int>();
        private readonly string file;
        private readonly string folder;
        public int Round { get; private set; } = 1;
        public int LastIndex { get; private set; }
        public bool WriteFailed { get; private set; }

        public SkillProgress(string root)
        {
            folder = Path.Combine(root,"Feedback");
            file = Path.Combine(root,"TrainingRounds.json");
            try
            {
                if (File.Exists(file))
                {
                    var data = JsonUtility.FromJson<RoundState>(File.ReadAllText(file));
                    Round = Math.Max(1, data.round);
                    if (data.played != null) played.UnionWith(data.played);
                    LastIndex = Math.Max(0,Array.FindIndex(SkillCatalog.All, x => x.Playable && x.Id == data.last));
                }
            }
            catch (Exception e) { Debug.LogWarning("Training progress: " + e.Message); }
            Reload();
        }

        public int Count(string id) => notes.TryGetValue(id, out int n) ? n : 0;
        public int Previous(string id) => past.TryGetValue(id, out int n) ? n : 0;
        public bool Tested(string id) => played.Contains(id) || Count(id) > 0;

        public void Reload()
        {
            notes.Clear();
            past.Clear();
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
                {
                    try
                    {
                        var r = JsonUtility.FromJson<Note>(File.ReadAllText(path))?.telemetry;
                        if (string.IsNullOrEmpty(r?.drill) || r.drill==BeachReport.Drill) continue;
                        var target = r.round == Round ? notes : past;
                        target[r.drill] = target.TryGetValue(r.drill, out int n) ? n+1 : 1;
                    }
                    catch (Exception) { /* An incomplete or legacy note must not block practice. */ }
                }
            }
            catch (IOException) { Debug.LogWarning("Could not read feedback counts."); }
            catch (UnauthorizedAccessException) { Debug.LogWarning("Feedback folder unavailable."); }
        }

        public void Attempt(Drill task)
        {
            int index = SkillCatalog.Index(task);
            if (index < 0) return;
            bool changed = played.Add(SkillCatalog.All[index].Id);
            if (changed || LastIndex != index || WriteFailed)
            {
                LastIndex = index;
                Persist();
            }
        }

        public bool StartRound()
        {
            int previous = Round;
            Round++;
            if (!Persist(true)) { Round = previous; return false; }
            played.Clear();
            Reload();
            return true;
        }

        private bool Persist(bool clear = false)
        {
            try
            {
                var state = new RoundState { round = Round, last = SkillCatalog.All[LastIndex].Id,
                    played = clear ? Array.Empty<string>() : new List<string>(played).ToArray() };
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file+".tmp",JsonUtility.ToJson(state,true));
                if (File.Exists(file)) File.Replace(file+".tmp",file,null);
                else File.Move(file+".tmp",file);
                WriteFailed = false;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Training progress save: "+e.Message);
                WriteFailed = true;
                return false;
            }
        }
    }
}
