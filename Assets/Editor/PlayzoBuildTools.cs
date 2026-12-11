using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace PlayzoBowling.Editor
{
    public static class PlayzoBuildTools
    {
        private const string ScenePath = "Assets/Scenes/PlayzoBowling.unity";

        [MenuItem("Playzo Bowling/Build Android LAN Dev APK")]
        public static void BuildAndroidLanDevMenu()
        {
            BuildAndroidInternal(Path.Combine(Directory.GetCurrentDirectory(), "Builds", "PlayzoBowling-LAN-Dev.apk"), exitOnFinish: false);
        }

        [MenuItem("Playzo Bowling/Build Windows LAN Dev EXE")]
        public static void BuildWindowsLanDevMenu()
        {
            BuildWindowsInternal(Path.Combine(Directory.GetCurrentDirectory(), "Builds", "Win64", "PlayzoBowling.exe"), exitOnFinish: false);
        }

        public static void BuildAndroidLanDevCLI()
        {
            string outPath = Environment.GetEnvironmentVariable("PLAYZO_BUILD_OUT");
            if (string.IsNullOrWhiteSpace(outPath))
                outPath = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "PlayzoBowling-LAN-Dev.apk");
            BuildAndroidInternal(outPath, exitOnFinish: true);
        }

        public static void BuildWindowsLanDevCLI()
        {
            string outPath = Environment.GetEnvironmentVariable("PLAYZO_BUILD_OUT");
            if (string.IsNullOrWhiteSpace(outPath))
                outPath = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "Win64", "PlayzoBowling.exe");
            BuildWindowsInternal(outPath, exitOnFinish: true);
        }

        private static void EnsureSceneAndSettings()
        {
            if (!File.Exists(ScenePath))
                throw new FileNotFoundException("Main scene missing: " + ScenePath);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            PlayerSettings.productName = "Playzo Bowling";
            PlayerSettings.companyName = "Playzo";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly;
        }

        private static void BuildAndroidInternal(string outputApkPath, bool exitOnFinish)
        {
            bool ok = false;
            try
            {
                EnsureSceneAndSettings();
                PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.playzo.bowling");
                EditorUserBuildSettings.buildAppBundle = false;
                PlayerSettings.Android.forceInternetPermission = true;

                string dir = Path.GetDirectoryName(outputApkPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var opts = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = outputApkPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.Development
                };

                BuildReport report = BuildPipeline.BuildPlayer(opts);
                ok = report.summary.result == BuildResult.Succeeded;
                if (ok)
                    Debug.Log($"[PlayzoBuildTools] Android LAN Dev APK built: {outputApkPath} ({report.summary.totalSize / (1024f * 1024f):F1} MB)");
                else
                    Debug.LogError($"[PlayzoBuildTools] Android build failed: {report.summary.result} (errors={report.summary.totalErrors})");
            }
            catch (Exception ex)
            {
                Debug.LogError("[PlayzoBuildTools] Android build exception: " + ex);
            }

            if (exitOnFinish)
                EditorApplication.Exit(ok ? 0 : 8);
        }

        private static void BuildWindowsInternal(string outputExePath, bool exitOnFinish)
        {
            bool ok = false;
            try
            {
                EnsureSceneAndSettings();
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 430;
                PlayerSettings.defaultScreenHeight = 860;
                PlayerSettings.resizableWindow = true;

                string dir = Path.GetDirectoryName(outputExePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var opts = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = outputExePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development
                };

                BuildReport report = BuildPipeline.BuildPlayer(opts);
                ok = report.summary.result == BuildResult.Succeeded;
                if (ok)
                    Debug.Log($"[PlayzoBuildTools] Windows LAN Dev EXE built: {outputExePath} ({report.summary.totalSize / (1024f * 1024f):F1} MB)");
                else
                    Debug.LogError($"[PlayzoBuildTools] Windows build failed: {report.summary.result} (errors={report.summary.totalErrors})");
            }
            catch (Exception ex)
            {
                Debug.LogError("[PlayzoBuildTools] Windows build exception: " + ex);
            }

            if (exitOnFinish)
                EditorApplication.Exit(ok ? 0 : 9);
        }
    }
}
