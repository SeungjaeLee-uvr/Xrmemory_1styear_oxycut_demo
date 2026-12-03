using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace MockupBleLink.Editor
{
    // shortcut: Unity Recorder는 Editor 전용. 배포 앱에서 녹화가 필요하면 런타임 인코더로 교체한다.
    public sealed class SixViewRecordingWindow : EditorWindow
    {
        const int Width = 1920, Height = 1080;
        static readonly string[] ViewNames = { "front", "back", "left", "right", "top", "game" };
        readonly List<Capture> captures = new List<Capture>();
        [SerializeField] string lastFolder;
        [SerializeField] string message = "Play 모드에서 녹화를 시작하세요.";
        bool recording;
        double startedAt;
        static SixViewRecordingWindow activeWindow;

        static string OutputRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../Recordings"));

        [InitializeOnLoadMethod]
        static void BindGameControls()
        {
            // GUI 이벤트 안에서 창/녹화 세션을 생성하지 않도록 다음 Editor tick에 처리한다.
            SceneRecordingControls.StartRequested = () => EditorApplication.delayCall += StartFromGame;
            SceneRecordingControls.StopRequested = () => EditorApplication.delayCall += StopFromGame;
            SceneRecordingControls.IsRecording = () => activeWindow && activeWindow.recording;
            SceneRecordingControls.Status = () => activeWindow ? activeWindow.message : "R 시작 · E 종료 · 전후좌우·상단·Game";
        }

        static void StartFromGame()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) return;
            // 창을 띄우지 않아 Game 뷰를 가리거나 키보드 포커스를 빼앗지 않는다.
            if (!activeWindow) activeWindow = CreateInstance<SixViewRecordingWindow>();
            activeWindow.StartRecording();
        }

        static void StopFromGame()
        {
            if (activeWindow) activeWindow.StopRecording();
        }

        sealed class Capture
        {
            public string Name, File;
            public Camera Camera;
            public RenderTexture Texture;
            public MovieRecorderSettings Movie;
            public RecorderControllerSettings Settings;
            public RecorderController Controller;
        }

        [MenuItem("Mockup BLE/6개 뷰 녹화")]
        static void Open()
        {
            GetWindow<SixViewRecordingWindow>("6개 뷰 녹화").Show();
        }

        [MenuItem("Mockup BLE/녹화 시작·종료 _F9")]
        static void Toggle()
        {
            var window = GetWindow<SixViewRecordingWindow>("6개 뷰 녹화");
            if (window.recording) window.StopRecording();
            else window.StartRecording();
        }

        void OnEnable()
        {
            activeWindow = this;
            minSize = new Vector2(380, 275);
            EditorApplication.update += Monitor;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.pauseStateChanged += OnPauseChanged;
            AssemblyReloadEvents.beforeAssemblyReload += StopRecording;
            EditorApplication.quitting += StopRecording;
        }

        void OnDisable()
        {
            StopRecording();
            if (activeWindow == this) activeWindow = null;
            EditorApplication.update -= Monitor;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.pauseStateChanged -= OnPauseChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= StopRecording;
            EditorApplication.quitting -= StopRecording;
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) StopRecording();
        }

        void OnPauseChanged(PauseState state)
        {
            if (state == PauseState.Paused) StopRecording();
        }

        void Monitor()
        {
            if (!recording) return;
            if (captures.Any(c => !c.Controller.IsRecording() || (c.Name != "game" && !c.Camera)))
            {
                StopRecording();
                message = "일부 뷰가 중단되어 전체 녹화를 종료했습니다. 파일과 Console을 확인하세요.";
            }
            Repaint();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("전·후·좌·우·위 + 현재 Game 뷰", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("MP4 6개를 동시에 저장합니다. 고정 뷰는 기계 전체, Game 뷰는 현재 표시된 UI와 앱 소리를 포함합니다.\nGame 화면: R 시작 · E 종료 · F9 시작/종료", MessageType.Info);
            if (recording)
                EditorGUILayout.LabelField("● 녹화 중", TimeSpan.FromSeconds(EditorApplication.timeSinceStartup - startedAt).ToString(@"hh\:mm\:ss"));
            using (new EditorGUI.DisabledScope(!recording && (!EditorApplication.isPlaying || EditorApplication.isPaused)))
            {
                if (GUILayout.Button(recording ? "6개 뷰 녹화 종료" : "6개 뷰 녹화 시작", GUILayout.Height(36)))
                {
                    if (recording) StopRecording();
                    else StartRecording();
                }
            }
            EditorGUILayout.LabelField(message, EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("저장 위치", EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(string.IsNullOrEmpty(lastFolder) ? OutputRoot : lastFolder, EditorStyles.wordWrappedLabel, GUILayout.Height(44));
            if (GUILayout.Button("저장 폴더 열기"))
            {
                Directory.CreateDirectory(OutputRoot);
                EditorUtility.RevealInFinder(Directory.Exists(lastFolder) ? lastFolder : OutputRoot);
            }
            EditorGUILayout.LabelField("고정 뷰 1920×1080 · 목표 30fps · 녹화 중 Game 탭 유지\n일시정지·Play 종료·녹화 창 닫기 시 녹화가 종료됩니다.", EditorStyles.wordWrappedMiniLabel);
        }

        void StartRecording()
        {
            if (recording) return;
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
            {
                message = "씬을 Play하고 일시정지를 해제한 뒤 시작하세요.";
                return;
            }

            try
            {
                var app = UnityEngine.Object.FindFirstObjectByType<XRMemory.OxyCutController>();
                var main = Camera.main;
                if (!app || !app.IsReady || !app.modelRoot || !main)
                    throw new InvalidOperationException("XRMemory 기계와 메인 카메라가 준비되지 않았습니다.");
                if (Time.captureFramerate != 0)
                    throw new InvalidOperationException("다른 고정 프레임 녹화를 먼저 종료하세요.");

                var bounds = ModelBounds(app.modelRoot);
                var front = FrontDirection(app.modelRoot, bounds.center);
                var right = Vector3.Cross(Vector3.up, -front).normalized;
                var directions = new[] { front, -front, -right, right, Vector3.up };
                EditorApplication.ExecuteMenuItem("Window/General/Game");
                var gameSize = Handles.GetMainGameViewSize();
                if (gameSize.x < 2 || gameSize.y < 2)
                    throw new InvalidOperationException("Game 뷰를 연 뒤 다시 시작하세요.");
                int gameWidth = (int)gameSize.x / 2 * 2;
                int gameHeight = (int)gameSize.y / 2 * 2;

                lastFolder = Path.Combine(OutputRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(lastFolder);

                for (int i = 0; i < ViewNames.Length; i++)
                {
                    var capture = new Capture { Name = ViewNames[i], File = Path.Combine(lastFolder, ViewNames[i] + ".mp4") };
                    captures.Add(capture);
                    ImageInputSettings input;
                    if (i < 5)
                    {
                        CreateCamera(capture, main, bounds, directions[i], i == 4 ? -front : Vector3.up);
                        input = new RenderTextureInputSettings { RenderTexture = capture.Texture };
                    }
                    else
                        input = new GameViewInputSettings { OutputWidth = gameWidth, OutputHeight = gameHeight };

                    capture.Movie = CreateInstance<MovieRecorderSettings>();
                    capture.Movie.name = "XRMemory_" + capture.Name;
                    capture.Movie.Enabled = true;
                    capture.Movie.ImageInputSettings = input;
                    capture.Movie.CaptureAlpha = false;
                    capture.Movie.CaptureAudio = true;
                    capture.Movie.EncoderSettings = new CoreEncoderSettings
                    {
                        Codec = CoreEncoderSettings.OutputCodec.MP4,
                        EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High
                    };
                    capture.Movie.OutputFile = Path.Combine(lastFolder, capture.Name);
                    capture.Settings = CreateInstance<RecorderControllerSettings>();
                    capture.Settings.SetRecordModeToManual();
                    // BLE 입력과 공정 타이머가 실제 시간으로 진행되도록 고정 simulation delta를 쓰지 않는다.
                    capture.Settings.FrameRatePlayback = FrameRatePlayback.Variable;
                    capture.Settings.FrameRate = 30;
                    capture.Settings.CapFrameRate = true;
                    capture.Settings.ExitPlayMode = false;
                    capture.Settings.AddRecorderSettings(capture.Movie);
                    // 뷰별 컨트롤러로 시작 실패를 감지한다. 한 컨트롤러의 성공은 모든 뷰의 성공을 뜻하지 않는다.
                    capture.Controller = new RecorderController(capture.Settings);
                }

                foreach (var capture in captures) capture.Controller.PrepareRecording();
                foreach (var capture in captures)
                    if (!capture.Controller.StartRecording())
                        throw new InvalidOperationException(capture.Name + " 녹화 시작 실패. Console을 확인하세요.");

                recording = true;
                startedAt = EditorApplication.timeSinceStartup;
                message = "6개 뷰 녹화 중. 종료하면 같은 폴더에 MP4 6개가 저장됩니다.";
                Debug.Log("[XRMemory Recording] 녹화 시작: " + lastFolder);
            }
            catch (Exception e)
            {
                ReleaseCaptures();
                message = "녹화 시작 실패: " + e.Message;
                Debug.LogException(e);
            }
        }

        void StopRecording()
        {
            if (captures.Count == 0) return;
            var files = captures.Select(c => c.File).ToArray();
            bool stopped = ReleaseCaptures();
            try
            {
                int saved = files.Count(f => File.Exists(f) && new FileInfo(f).Length > 0);
                message = stopped && saved == 6
                    ? "녹화 종료 · MP4 6개 저장: " + lastFolder
                    : "녹화 종료 · 파일 " + saved + "/6개. 저장 폴더와 Console을 확인하세요.";
                Debug.Log("[XRMemory Recording] " + message);
            }
            catch (Exception e)
            {
                message = "녹화 종료. 저장 파일 확인 실패: " + e.Message;
                Debug.LogException(e);
            }
            Repaint();
        }

        bool ReleaseCaptures()
        {
            recording = false;
            bool success = true;
            // 모든 인코더를 먼저 마감한 후 입력 카메라와 텍스처를 해제한다.
            foreach (var capture in captures)
            {
                try { capture.Controller?.StopRecording(); }
                catch (Exception e) { success = false; Debug.LogException(e); }
            }
            foreach (var capture in captures)
            {
                if (capture.Camera) DestroyImmediate(capture.Camera.gameObject);
                if (capture.Texture) { capture.Texture.Release(); DestroyImmediate(capture.Texture); }
                if (capture.Movie) DestroyImmediate(capture.Movie);
                if (capture.Settings) DestroyImmediate(capture.Settings);
            }
            captures.Clear();
            return success;
        }

        static Bounds ModelBounds(Transform model)
        {
            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new InvalidOperationException("기계 모델의 렌더러가 없습니다.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            if (bounds.size.sqrMagnitude < 0.0001f) throw new InvalidOperationException("기계 모델의 크기를 확인할 수 없습니다.");
            return bounds;
        }

        static Vector3 FrontDirection(Transform model, Vector3 center)
        {
            var nodes = model.GetComponentsInChildren<Transform>(true);
            var panel = nodes.FirstOrDefault(t => t.name == "CNC_ControlPanel")
                ?? nodes.FirstOrDefault(t => t.name == "ControlStation");
            if (!panel) return Vector3.back;
            var direction = ModelBounds(panel).center - center;
            // 조작반이 놓인 바깥쪽 수평축을 전면으로 고정한다.
            return Mathf.Abs(direction.x) > Mathf.Abs(direction.z)
                ? Vector3.right * Mathf.Sign(direction.x)
                : Vector3.forward * Mathf.Sign(direction.z);
        }

        static void CreateCamera(Capture capture, Camera main, Bounds bounds, Vector3 outward, Vector3 up)
        {
            var go = new GameObject("Recording_" + capture.Name) { hideFlags = HideFlags.HideAndDontSave };
            capture.Camera = go.AddComponent<Camera>();
            var camera = capture.Camera;
            camera.CopyFrom(main);
            camera.enabled = false;
            camera.tag = "Untagged";
            camera.rect = new Rect(0, 0, 1, 1);
            camera.orthographic = true;
            camera.aspect = (float)Width / Height;
            camera.useOcclusionCulling = false;
            camera.transform.rotation = Quaternion.LookRotation(-outward, up);
            var extents = bounds.extents;
            float horizontal = ProjectExtent(extents, camera.transform.right);
            float vertical = ProjectExtent(extents, camera.transform.up);
            float depth = ProjectExtent(extents, camera.transform.forward);
            camera.orthographicSize = Mathf.Max(vertical, horizontal / camera.aspect) * 1.12f;
            float distance = bounds.size.magnitude + 1f;
            camera.transform.position = bounds.center + outward * distance;
            camera.nearClipPlane = Mathf.Max(0.01f, distance - depth - 1f);
            camera.farClipPlane = distance + depth + 10f;
            capture.Texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "Recording_" + capture.Name,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (!capture.Texture.Create()) throw new InvalidOperationException(capture.Name + " 렌더 텍스처 생성 실패.");
            camera.targetTexture = capture.Texture;
            camera.enabled = true;
        }

        static float ProjectExtent(Vector3 extents, Vector3 axis)
        {
            return Mathf.Abs(axis.x) * extents.x + Mathf.Abs(axis.y) * extents.y + Mathf.Abs(axis.z) * extents.z;
        }
    }
}
