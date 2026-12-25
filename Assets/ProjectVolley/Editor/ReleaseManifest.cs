using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ProjectVolley.Editor
{
    // Stamp both BuildWindows and manual Windows builds.
    public sealed class ReleaseManifest : IPostprocessBuildWithReport
    {
        public int callbackOrder => 100;
        private static string Git(string args)
        {
            var options = new ProcessStartInfo("git", args) {
                WorkingDirectory = Path.GetDirectoryName(Application.dataPath),
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
            };
            using var process = Process.Start(options);
            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException("Git unavailable");
            return output;
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64) return;
            string output = report.summary.outputPath;
            string folder = Path.GetDirectoryName(output);
            string assembly = Path.Combine(folder, Path.GetFileNameWithoutExtension(output) + "_Data",
                "Managed", "Assembly-CSharp.dll");
            var stamp = new ReleaseInfo {
                version = PlayerSettings.bundleVersion, buildId = report.summary.guid.ToString(), hz = 120
            };
            try
            {
                stamp.sourceCommit = Git("rev-parse HEAD");
                stamp.modified = Git("status --porcelain -- Assets Packages ProjectSettings").Length > 0;
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning(e.Message); stamp.modified = true; }
            using var file = File.OpenRead(assembly);
            using var sha = SHA256.Create();
            stamp.codeSha256 = ReleaseInfo.Hex(sha.ComputeHash(file));
            File.WriteAllText(Path.Combine(folder, "ProjectVolley.build.json"), JsonUtility.ToJson(stamp, true));
        }
    }
}
