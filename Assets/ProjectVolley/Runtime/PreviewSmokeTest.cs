using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace ProjectVolley
{
    // Optional two-view check for the local standalone build. Only captures rendered game frames.
    public static class PreviewSmokeTest
    {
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
            yield return new WaitForSeconds(0.45f);
            yield return new WaitForEndOfFrame();
            bool first = SaveFrame(lab.view, "court");
            yield return new WaitForSeconds(1.9f);
            lab.Replay();
            lab.SwitchCamera();
            yield return new WaitForSeconds(0.78f);
            yield return new WaitForEndOfFrame();
            bool second = SaveFrame(lab.view, "side");
            lab.view.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            yield return new WaitForSeconds(0.65f);
            Application.Quit(first && second ? 0 : 2);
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
