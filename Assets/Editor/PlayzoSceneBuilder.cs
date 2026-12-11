using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PlayzoBowling.Editor
{
    public static class PlayzoSceneBuilder
    {
        private const string SceneFolder = "Assets/Scenes";
        private const string ScenePath = "Assets/Scenes/PlayzoBowling.unity";

        [MenuItem("Playzo Bowling/Rebuild Scene & Settings")]
        public static void BuildSceneAndConfigure()
        {
            ConfigurePlayerAndGraphicsSettings();
            BuildMainScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PlayzoBowling] Scene built and project configured successfully at " + ScenePath);
        }

        private static void ConfigurePlayerAndGraphicsSettings()
        {
            PlayerSettings.productName = "Playzo Bowling";
            PlayerSettings.companyName = "Playzo";
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 430;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;

            // Ensure runtime Shader.Find shaders are never stripped in player builds
            AddAlwaysIncludedShader("Standard");
            AddAlwaysIncludedShader("Unlit/Color");
            AddAlwaysIncludedShader("Sprites/Default");
        }

        private static void AddAlwaysIncludedShader(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) return;

            var graphicsAsset = AssetDatabase.LoadAssetAtPath<Object>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAsset == null) return;

            var so = new SerializedObject(graphicsAsset);
            var prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null || !prop.isArray) return;

            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    return;
            }

            int idx = prop.arraySize;
            prop.InsertArrayElementAtIndex(idx);
            prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void BuildMainScene()
        {
            if (!Directory.Exists(SceneFolder))
                Directory.CreateDirectory(SceneFolder);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Clean default preview camera (replaced at runtime by BowlingWorld cameras)
            var camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.027f, 0.024f, 0.059f, 1f);
            camObj.transform.position = new Vector3(0f, 2.3f, -6.9f);
            camObj.transform.LookAt(new Vector3(0f, 0.2f, 5f));

            // EventSystem for Unity uGUI
            var esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
            esObj.AddComponent<StandaloneInputModule>();

            // Root Game Manager that constructs the full 3D worlds, physics, audio, and UI
            var gameRoot = new GameObject("PlayzoBowlingGame");
            gameRoot.AddComponent<BowlingGameManager>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            // Register PlayzoBowling as build scene 0
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
        }
    }
}
