using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    // Optional standalone check. All files go to a temporary location outside user feedback.
    public static class PreviewSmokeTest
    {
        internal static readonly string Scratch = Path.Combine(Application.temporaryCachePath,
            "feedback-check-" + Guid.NewGuid().ToString("N"));
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartCheck()
        {
            if (Application.isEditor ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-volleyCheck") < 0) return;
            var lab = UnityEngine.Object.FindAnyObjectByType<FeedPreview>();
            if (lab == null) { Application.Quit(1); return; }
            lab.StartCoroutine(Check(lab));
        }

        private static IEnumerator Check(FeedPreview lab)
        {
            // A hidden Windows player can skip presenting its swap chain. Give the camera
            // an explicit render target so verification also works without a visible window.
            var target = new RenderTexture(1152, 648, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 4;
            target.Create();
            lab.view.targetTexture = target;
            lab.Trial.Begin(Drill.Front, true, 0);
            for (int i = 0; i < 152; i++)
                lab.Step(new MotionInput { Pass = i == 124 });
            lab.Present(0, true);
            yield return new WaitForEndOfFrame();
            bool first = SaveFrame(lab.view, "court");
            lab.SwitchCamera();
            yield return new WaitForEndOfFrame();
            bool second = SaveFrame(lab.view, "athlete");
            for (int i = 0; i < 13; i++) lab.Step(default);
            lab.SwitchCamera();
            yield return new WaitForEndOfFrame();
            bool third = SaveFrame(lab.view, "side");
            for (int i = 0; i < 500; i++) lab.Step(default);
            var r = lab.Trial.Report;
            bool hit = r.passed && r.landed && r.measuredAtSetter;
            Debug.Log("Smoke pass: " + lab.Trial.Snapshot("side",false));
            var keys = InputSystem.AddDevice<Keyboard>();
            keys.MakeCurrent();
            lab.OpenFeedback();
            const string note = "正面接球，手感偏轻。";
            foreach (char c in note) InputSystem.QueueTextEvent(keys, c);
            yield return null;
            yield return new WaitForEndOfFrame();
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.LeftCtrl, Key.Enter));
            yield return null;
            lab.Dialog.Tick();
            bool saved = !lab.Dialog.IsOpen && Directory.Exists(Scratch);
            if (saved)
            {
                var files = Directory.GetFiles(Scratch, "*.json");
                var content = files.Length == 1 ? File.ReadAllText(files[0]) : "";
                saved = content.Contains(note) && content.Contains("REC-001") && content.Contains("\"passed\":true");
            }
            Debug.Log("Smoke text feedback saved: " + saved);
            lab.Dialog.Dispose();
            InputSystem.RemoveDevice(keys);
            lab.Trial.Begin(Drill.Front, true, 4);
            for (int i = 0; i < 130; i++)
                lab.Step(new MotionInput { Move = Vector2.up, Sprint = true,
                    JumpDown = i == 52, JumpUp = i == 92 });
            lab.Present(0, true);
            bool airborne = SaveFrame(lab.view, "jump") && !lab.Trial.Player.Grounded;
            for (int i = 0; i < 85; i++) lab.Step(default);
            var jump = lab.Trial.Report;
            bool ran = airborne && jump.jumps == 1 && jump.jumpLanded && jump.jumpHeight > .52f &&
                       jump.jumpLandingFeet.z > jump.takeoffFeet.z;
            Debug.Log("Smoke approach jump: " + ran + " rise=" + jump.jumpHeight);
            lab.view.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            yield return new WaitForSeconds(0.65f);
            Application.Quit(first && second && third && hit && saved && ran ? 0 : 2);
        }

        private static bool SaveFrame(Camera camera, string name)
        {
            var target = camera.targetTexture;
            var previous = RenderTexture.active;
            camera.Render();
            RenderTexture.active = target;
            var frame = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            RenderTexture.active = previous;
            bool visible = false;
            var reference = frame.GetPixel(0, 0);
            for (int x = 0; x < frame.width && !visible; x += 50)
                visible = frame.GetPixel(x, frame.height / 2) != reference;
            string path = Path.Combine(Application.temporaryCachePath, "volley-" + name + ".png");
            Directory.CreateDirectory(Application.temporaryCachePath);
            File.WriteAllBytes(path, frame.EncodeToPNG());
            UnityEngine.Object.Destroy(frame);
            Debug.Log("Saved frame " + path);
            return visible;
        }
    }
}
