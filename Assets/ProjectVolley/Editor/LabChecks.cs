using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.CodeEditor;

namespace ProjectVolley.Editor
{
    public static class LabChecks
    {
        public const string Scene = "Assets/Scenes/TrainingLab.unity";
        public const string Profile = "Assets/ProjectVolley/TrainingAthlete.asset";

        // Called explicitly once to link the project assets. Never run automatically on import.
        public static void Initialize()
        {
            var scene = EditorSceneManager.OpenScene(Scene);
            var profile = AssetDatabase.LoadAssetAtPath<AthleteProfile>(Profile);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<AthleteProfile>();
                AssetDatabase.CreateAsset(profile, Profile);
            }
            var lab = UnityEngine.Object.FindAnyObjectByType<FeedPreview>();
            if (!lab) lab = new GameObject("Training Lab • DEF-001").AddComponent<FeedPreview>();
            lab.athlete = profile;
            lab.view = Camera.main;
            lab.courtShader = Shader.Find("Universal Render Pipeline/Lit");
            lab.view.transform.position = new Vector3(0, profile.height - 0.20f, -5);
            lab.view.transform.LookAt(Vector3.up);
            lab.view.fieldOfView = 65f;
            lab.view.nearClipPlane = 0.05f;
            lab.view.allowHDR = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save training scene");
            AssetDatabase.SaveAssets();
            Verify();
        }

        [MenuItem("Project Volley/Verify training project")]
        public static void Verify()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != Scene)
                throw new InvalidOperationException("Open TrainingLab.unity to run these checks.");
            Require(GraphicsSettings.currentRenderPipeline != null, "Expected a render pipeline asset.");
            Require(Math.Abs(Time.fixedDeltaTime - 1f / 120f) < 0.000001f, "Expected 120 Hz.");
            Require(Math.Abs(Physics.gravity.y + 9.81f) < 0.001f, "Check gravity.");
            var lab = UnityEngine.Object.FindAnyObjectByType<FeedPreview>();
            Require(lab != null && lab.athlete && lab.courtShader && lab.view, "Missing reference.");
            var athlete = lab.athlete;
            Require(athlete.JumpRise(0f, 0f) <= athlete.JumpRise(1f, 0f) &&
                athlete.JumpRise(1f, 0f) <= athlete.JumpRise(1f, 1f), "Invalid jump profile.");
            VolleyBall.Verify();
            TrainingChecks.Verify(athlete, lab.courtShader);
            FeedbackDialog.Verify(Path.Combine("Temp", "VolleyChecks", Guid.NewGuid().ToString("N")));
            Debug.Log($"TrainingLab verification PASS. Height={athlete.height:F2}, " +
                $"jump reach={athlete.standingReach + athlete.runningRise:F2}, physics, movement, receives and feedback.");
        }

        public static void ExerciseBeach()
        {
            EditorSceneManager.OpenScene(Scene);
            var lab=UnityEngine.Object.FindAnyObjectByType<FeedPreview>();
            Require(lab && lab.courtShader,"Missing training shader");
            VolleyBall.Verify();
            BeachDiagnostics.Run(lab.courtShader);
        }

        public static void VerifyTraining()
        {
            EditorSceneManager.OpenScene(Scene);
            Verify();
        }

        public static void BuildWindows()
        {
            VerifyTraining();
            // Keep release paths untouched until the reviewed package is promoted.
            string folder = Path.Combine("Artifacts", "Candidates", "v" + PlayerSettings.bundleVersion);
            Directory.CreateDirectory(folder);
            var report = BuildPipeline.BuildPlayer(new[] { Scene }, folder + "/ProjectVolley.exe",
                BuildTarget.StandaloneWindows64, BuildOptions.None);
            Require(report.summary.result == BuildResult.Succeeded, "Windows build failed.");
        }

        // Explicit setup only. No preference changes during ordinary project loads.
        public static void ConfigureCode()
        {
            string path = Environment.GetEnvironmentVariable("PROJECTVOLLEY_CODE");
            if (!File.Exists(path)) throw new FileNotFoundException("Set PROJECTVOLLEY_CODE to Code.exe.");
            CodeEditor.SetExternalScriptEditor(path);
            CodeEditor.CurrentEditor.SyncAll();
            Debug.Log($"External editor: {CodeEditor.CurrentEditorInstallation}; " +
                $"integration: {CodeEditor.CurrentEditor.GetType().FullName}");
        }

        private static void Require(bool predicate, string message)
        {
            if (!predicate) throw new InvalidOperationException(message);
        }
    }
}
