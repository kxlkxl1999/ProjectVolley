using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace ProjectVolley
{
    // Unity may reuse a player GUID in incremental builds. Each release has its own ID.
    // Never infer a release from the newest folder or from another player's files.
    [Serializable]
    public sealed class ReleaseInfo
    {
        public string version, buildId, playerGuid, sourceCommit, codeSha256;
        public bool modified;
        public int hz;

        internal static string RootFor(string root, string version, string buildId) =>
            Path.Combine(root, "Releases", "v" + version, buildId);

        internal static string Root => RootFor(Application.persistentDataPath, Application.version,
            Current.buildId);

        internal static string Digest(string value)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }
        public static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();

        private static ReleaseInfo current;
        internal static ReleaseInfo Current => current ??= Load();
        private static ReleaseInfo Load()
        {
            if (!Application.isEditor)
            {
                try
                {
                    var path = Path.Combine(Application.dataPath, "..", "ProjectVolley.build.json");
                    var stamp = JsonUtility.FromJson<ReleaseInfo>(File.ReadAllText(path));
                    if (stamp.playerGuid == Application.buildGUID && stamp.version == Application.version &&
                        Guid.TryParseExact(stamp.buildId, "N", out _))
                        return stamp;
                    Debug.LogWarning("Build manifest mismatch. Using player ID.");
                }
                catch (Exception e) { Debug.LogWarning("Build manifest: " + e.Message); }
            }
            return new ReleaseInfo { version = Application.version, playerGuid = Application.buildGUID,
                buildId = Application.isEditor ? "Editor" : "unidentified-" + Application.buildGUID, hz = 120 };
        }
    }
}
