// 메뉴 [XR Memory] → 1. 씬 구성 / 2. Windows 빌드
// 명령줄: Unity.exe -batchmode -quit -projectPath <프로젝트> -executeMethod XRMemory.EditorTools.SceneBuilder.BuildAllBatch
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace XRMemory.EditorTools
{
    public static class SceneBuilder
    {
        const string ModelPath = "Assets/XRMemory/Models/OxyCutStation_v0.3.fbx";
        const string IconPath = "Assets/XRMemory/Icon/xrmemory_icon.png";
        const string ScenePath = "Assets/XRMemory/Scenes/XRMemory_Procedure.unity";
        public const string BuildPath = "Build/XRMemory_Procedure/XRMemory_Procedure.exe";

        [MenuItem("XR Memory/1. 씬 구성 (산소절단 v0.3)", priority = 1)]
        public static void BuildScene()
        {
            var imp = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (imp == null) { Debug.LogError("[XR Memory] 모델이 없습니다: " + ModelPath); return; }
            imp.importAnimation = false; imp.useFileScale = true; imp.bakeAxisConversion = true; imp.isReadable = true;
            imp.SaveAndReimport();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.3f; light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50f, -40f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.75f, 0.78f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.45f, 0.48f, 0.52f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.27f, 0.3f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.106f, 0.133f, 0.188f);
            cam.nearClipPlane = 0.01f; cam.farClipPlane = 200f; cam.fieldOfView = 40f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<XRMemory.OrbitCam>();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.name = "OxyCutStation_v0.3";

            var ctl = new GameObject("XRMemory_Controller").AddComponent<XRMemory.OxyCutController>();
            ctl.modelRoot = model.transform;
            ctl.gameObject.AddComponent<MockupBleLink.BleRawReceiver>();
            // 효과(불티·정렬 링·레이저·천공 구멍)용 Unlit 재질 — 빌드에 셰이더가 포함되도록 에셋으로 참조
            const string FxMatPath = "Assets/XRMemory/Materials/FX_Unlit.mat";
            var fxMat = AssetDatabase.LoadAssetAtPath<Material>(FxMatPath);
            if (fxMat == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FxMatPath));
                fxMat = new Material(Shader.Find("Unlit/Color"));
                AssetDatabase.CreateAsset(fxMat, FxMatPath);
                AssetDatabase.SaveAssets();
            }
            ctl.unlitMat = fxMat;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            PlayerSettings.productName = "XRMemory 산소절단 v0.3";
            PlayerSettings.companyName = "VIRNECT";
            PlayerSettings.bundleVersion = "0.3.0";
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1920; PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.resizableWindow = true;
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (icon != null) PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            Debug.Log("[XR Memory] 씬 구성 완료: " + ScenePath);
        }

        [MenuItem("XR Memory/2. Windows 빌드 (.exe)", priority = 2)]
        public static void BuildWindows()
        {
            if (!File.Exists(ScenePath)) BuildScene();
            Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            Debug.Log($"[XR Memory] 빌드 결과: {r.summary.result} · {BuildPath} · {r.summary.totalSize / 1048576} MB");
            if (Application.isBatchMode && r.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(2);
            if (!Application.isBatchMode) EditorUtility.RevealInFinder(BuildPath);
        }

        public static void BuildAllBatch()
        {
            BuildScene();
            BuildWindows();
        }
    }
}
