using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace MockupBleLink.Editor
{
    // shortcut: Unity Recorder는 Editor 전용. 배포 앱에서 녹화가 필요하면 런타임 인코더로 교체한다.
    public sealed class SceneRecordingWindow : EditorWindow
    {
        const int Width = 1920, Height = 1080, FramesPerSecond = 30;
        static readonly string[] ViewNames = { "panel", "game", "isometric" };
        static readonly List<Capture> captures = new List<Capture>();
        static RecordingMemoryBudget memory;
        static BufferedRecordingAudio bufferedAudio;
        static double recordedDuration;
        [SerializeField] string lastFolder;
        [SerializeField] string message = "Play 모드에서 녹화를 시작하세요.";
        bool recording;
        bool saving;
        double startedAt;
        double startedGameTime;
        double nextStatusUpdate;
        string stopReason;
        RecordingAudioCapture audioCapture;
        Renderer panelTextFront, panelTextBack;
        bool textVisibilityOverridden, frontWasEnabled, backWasEnabled;
        static SceneRecordingWindow activeWindow;

        static string OutputRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../Recordings"));

        [InitializeOnLoadMethod]
        static void BindGameControls()
        {
            // GUI 이벤트 안에서 창/녹화 세션을 생성하지 않도록 다음 Editor tick에 처리한다.
            SceneRecordingControls.StartRequested = () => EditorApplication.delayCall += StartFromGame;
            SceneRecordingControls.StopRequested = () => EditorApplication.delayCall += StopFromGame;
            SceneRecordingControls.IsRecording = () => activeWindow && activeWindow.recording;
            SceneRecordingControls.IsSaving = () => activeWindow && (activeWindow.saving || (!activeWindow.recording && captures.Count > 0));
            SceneRecordingControls.Status = () => activeWindow ? activeWindow.message : "R 시작 · E 종료 · 조작반·Game·등각";
        }

        static void StartFromGame()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) return;
            // 창을 띄우지 않아 Game 뷰를 가리거나 키보드 포커스를 빼앗지 않는다.
            if (!activeWindow) activeWindow = CreateInstance<SceneRecordingWindow>();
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
            public BufferedMovie Buffer;
        }

        [MenuItem("Mockup BLE/3개 뷰 녹화")]
        static void Open()
        {
            GetWindow<SceneRecordingWindow>("3개 뷰 녹화").Show();
        }

        [MenuItem("Mockup BLE/녹화 시작·종료 _F9")]
        static void Toggle()
        {
            var window = GetWindow<SceneRecordingWindow>("3개 뷰 녹화");
            if (window.recording) window.StopRecording();
            else window.StartRecording();
        }

        void OnEnable()
        {
            activeWindow = this;
            if (captures.Count > 0) lastFolder = Path.GetDirectoryName(captures[0].File);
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
            if (audioCapture) bufferedAudio.Add(audioCapture.Drain());
            if (!audioCapture || audioCapture.Failure != null || AudioSettings.outputSampleRate != bufferedAudio.SampleRate)
            {
                stopReason = audioCapture ? audioCapture.Failure ?? "오디오 장치 설정이 변경됐습니다." : "오디오 수집기가 해제됐습니다.";
                StopRecording();
                return;
            }
            if (memory.Full)
            {
                stopReason = "메모리 한도에 도달해 녹화를 종료했습니다. ";
                StopRecording();
            }
            else if (captures.Any(c => c.Buffer.Failure != null || !c.Controller.IsRecording() || (c.Name != "game" && !c.Camera)))
            {
                stopReason = "일부 뷰의 수집이 중단되어 녹화를 종료했습니다. ";
                StopRecording();
            }
            else if (EditorApplication.timeSinceStartup >= nextStatusUpdate)
            {
                nextStatusUpdate = EditorApplication.timeSinceStartup + 0.25;
                message = $"메모리 수집 중 · {memory.Used / 1048576} / {memory.Limit / 1048576} MB · E 종료 후 MP4 저장";
                Repaint();
            }
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("조작반 확대 + 현재 Game + 전체 등각 뷰", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("3개 뷰를 메모리에 수집하고, 종료 후 MP4로 한 번에 저장합니다. 저장이 끝날 때까지 기다려 주세요.\nGame 화면: R 시작 · E 종료 후 저장 · F9 시작/종료", MessageType.Info);
            if (recording)
                EditorGUILayout.LabelField("● 녹화 중", TimeSpan.FromSeconds(EditorApplication.timeSinceStartup - startedAt).ToString(@"hh\:mm\:ss"));
            using (new EditorGUI.DisabledScope(saving || (!recording && (captures.Count > 0 || !EditorApplication.isPlaying || EditorApplication.isPaused))))
            {
                if (GUILayout.Button(recording ? "3개 뷰 녹화 종료" : "3개 뷰 녹화 시작", GUILayout.Height(36)))
                {
                    if (recording) StopRecording();
                    else StartRecording();
                }
            }
            if (!recording && !saving && captures.Count > 0 && GUILayout.Button("남은 영상 저장 재시도")) SaveBufferedMovies();
            EditorGUILayout.LabelField(message, EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("저장 위치", EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(string.IsNullOrEmpty(lastFolder) ? OutputRoot : lastFolder, EditorStyles.wordWrappedLabel, GUILayout.Height(44));
            if (GUILayout.Button("저장 폴더 열기"))
            {
                Directory.CreateDirectory(OutputRoot);
                EditorUtility.RevealInFinder(Directory.Exists(lastFolder) ? lastFolder : OutputRoot);
            }
            EditorGUILayout.LabelField("1080p · 30fps · 녹화 중 Game 탭 유지\n일시정지·Play 종료·창 닫기도 수집을 마치고 저장합니다.", EditorStyles.wordWrappedMiniLabel);
        }

        void StartRecording()
        {
            if (recording || saving) return;
            if (captures.Count > 0)
            {
                message = "이전 녹화의 저장이 남았습니다. 녹화 창에서 저장을 재시도하세요.";
                return;
            }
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

                var nodes = app.modelRoot.GetComponentsInChildren<Transform>(true);
                var panel = nodes.FirstOrDefault(t => t.name == "CNC_ControlPanel");
                if (!panel) throw new InvalidOperationException("확대 촬영할 CNC 조작반을 찾을 수 없습니다.");
                var panelRenderers = panel.GetComponentsInChildren<Renderer>(true);
                panelTextFront = panelRenderers.FirstOrDefault(r => r.name == "CNC_Screen_Text_Front");
                panelTextBack = panelRenderers.FirstOrDefault(r => r.name == "CNC_Screen_Text_Back");
                if (!panelTextFront || !panelTextBack)
                    throw new InvalidOperationException("조작반 화면 글자가 초기화된 뒤 녹화를 시작하세요.");
                var panelBounds = ModelBounds(panel);
                var panelOutward = -panelTextFront.transform.forward;
                var bounds = ModelBounds(app.modelRoot);
                var front = FrontDirection(app.modelRoot, bounds.center);
                var right = Vector3.Cross(Vector3.up, -front).normalized;
                var isometric = (front + right + Vector3.up).normalized;
                EditorApplication.ExecuteMenuItem("Window/General/Game");
                var gameSize = Handles.GetMainGameViewSize();
                if (gameSize.x < 2 || gameSize.y < 2)
                    throw new InvalidOperationException("Game 뷰를 연 뒤 다시 시작하세요.");
                float gameScale = Mathf.Min(1, Mathf.Min(Width / gameSize.x, Height / gameSize.y));
                int gameWidth = Mathf.Max(2, (int)(gameSize.x * gameScale) / 2 * 2);
                int gameHeight = Mathf.Max(2, (int)(gameSize.y * gameScale) / 2 * 2);

                if (AudioSettings.speakerMode != AudioSpeakerMode.Mono && AudioSettings.speakerMode != AudioSpeakerMode.Stereo)
                    throw new InvalidOperationException("MP4 녹화에는 Mono 또는 Stereo 오디오 설정이 필요합니다.");
                var listener = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).FirstOrDefault(a => a.isActiveAndEnabled);
                if (!listener) throw new InvalidOperationException("활성 AudioListener가 없어 앱 소리를 수집할 수 없습니다.");
                int memoryMB = SystemInfo.systemMemorySize > 0 ? Mathf.Clamp(SystemInfo.systemMemorySize / 4, 512, 4096) : 1024;
                memory = new RecordingMemoryBudget((long)memoryMB * 1048576);
                bufferedAudio = new BufferedRecordingAudio(memory, AudioSettings.outputSampleRate, (ushort)(AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2));
                stopReason = "";

                lastFolder = Path.Combine(OutputRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(lastFolder);

                for (int i = 0; i < ViewNames.Length; i++)
                {
                    var capture = new Capture { Name = ViewNames[i], File = Path.Combine(lastFolder, ViewNames[i] + ".mp4") };
                    captures.Add(capture);
                    ImageInputSettings input;
                    if (capture.Name == "game")
                        input = new GameViewInputSettings { OutputWidth = gameWidth, OutputHeight = gameHeight };
                    else
                    {
                        bool closeup = capture.Name == "panel";
                        CreateCamera(capture, main, closeup ? panelBounds : bounds,
                            closeup ? panelOutward : isometric, closeup ? panelTextFront.transform.up : Vector3.up,
                            closeup ? 1.04f : 1.12f);
                        // 조작반은 갠트리와 함께 움직인다. 카메라도 같은 변환을 따라간다.
                        if (closeup) capture.Camera.transform.SetParent(panel, true);
                        input = new RenderTextureInputSettings { RenderTexture = capture.Texture };
                    }

                    capture.Movie = CreateInstance<MovieRecorderSettings>();
                    capture.Movie.name = "XRMemory_" + capture.Name;
                    capture.Movie.Enabled = true;
                    capture.Movie.ImageInputSettings = input;
                    capture.Movie.CaptureAlpha = false;
                    // Recorder의 AudioRenderer는 스피커를 끄므로 Listener에서 따로 수집한다.
                    capture.Movie.CaptureAudio = false;
                    capture.Buffer = new BufferedMovie(input.OutputWidth, input.OutputHeight, memory, bufferedAudio);
                    capture.Movie.EncoderSettings = new DeferredMovieEncoderSettings { Buffer = capture.Buffer };
                    capture.Movie.OutputFile = Path.Combine(lastFolder, capture.Name);
                    capture.Settings = CreateInstance<RecorderControllerSettings>();
                    capture.Settings.SetRecordModeToManual();
                    // BLE 입력과 공정 타이머가 실제 시간으로 진행되도록 고정 simulation delta를 쓰지 않는다.
                    capture.Settings.FrameRatePlayback = FrameRatePlayback.Variable;
                    capture.Settings.FrameRate = FramesPerSecond;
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

                audioCapture = listener.gameObject.AddComponent<RecordingAudioCapture>();
                audioCapture.hideFlags = HideFlags.HideAndDontSave;
                audioCapture.Begin(bufferedAudio.SampleRate, bufferedAudio.Channels);
                recording = true;
                Camera.onPreCull += PrepareScreenText;
                Camera.onPostRender += RestoreScreenText;
                startedAt = EditorApplication.timeSinceStartup;
                nextStatusUpdate = startedAt;
                startedGameTime = Time.unscaledTimeAsDouble;
                message = "3개 뷰 메모리 수집 중 · E 종료 후 MP4 저장";
                Debug.Log("[XRMemory Recording] 녹화 시작: " + lastFolder);
            }
            catch (Exception e)
            {
                ReleaseCaptures();
                foreach (var capture in captures) capture.Buffer?.Discard();
                captures.Clear();
                bufferedAudio?.Clear();
                message = "녹화 시작 실패: " + e.Message;
                Debug.LogException(e);
            }
        }

        void StopRecording()
        {
            if (saving || captures.Count == 0) return;
            if (recording)
            {
                recordedDuration = Math.Max(1d / FramesPerSecond, Time.unscaledTimeAsDouble - startedGameTime);
                bool stopped = ReleaseCaptures();
                if (!stopped) stopReason += "캡처 종료 중 오류가 있었습니다. ";
                foreach (var capture in captures) capture.Buffer.Complete();
                if (captures.All(c => c.Buffer.FrameCount == 0))
                {
                    captures.Clear();
                    bufferedAudio.Clear();
                    message = "수집된 영상 프레임이 없어 MP4를 만들지 않았습니다.";
                    return;
                }
                recordedDuration = Math.Max(recordedDuration, captures.Max(c => c.Buffer.LastTime) + 1d / FramesPerSecond);
            }
            SaveBufferedMovies();
        }

        void SaveBufferedMovies()
        {
            if (saving || captures.Count == 0) return;
            saving = true;
            int dropped = captures.Sum(c => c.Buffer.Dropped);
            int reused = captures.Sum(c => c.Buffer.ReusedFrames);
            try
            {
                for (int i = 0; i < captures.Count; i++)
                {
                    int index = i;
                    var capture = captures[i];
                    if (!capture.Buffer.Saved && capture.Buffer.FrameCount == 0) continue;
                    message = $"MP4 저장 중 {i + 1}/{captures.Count} · {capture.Name}";
                    EditorUtility.DisplayProgressBar("3개 뷰 MP4 일괄 저장", message, (float)i / captures.Count);
                    capture.Buffer.Save(capture.File, recordedDuration, FramesPerSecond,
                        progress => EditorUtility.DisplayProgressBar("3개 뷰 MP4 일괄 저장", message, (index + progress) / captures.Count));
                }
                var missing = captures.Where(c => !c.Buffer.Saved).Select(c => c.Name).ToArray();
                message = stopReason + $"MP4 {captures.Count - missing.Length}/{captures.Count}개 저장 완료: " + lastFolder;
                if (missing.Length > 0) message += " · 수집된 프레임이 없는 뷰: " + string.Join(", ", missing);
                if (dropped > 0) message += $" · 부하로 생략한 프레임 {dropped}개는 직전 화면을 반복해 채움";
                if (reused > 0) message += $" · 동일 프레임 {reused}개 중복 저장 생략";
                captures.Clear();
                bufferedAudio.Clear();
                Debug.Log("[XRMemory Recording] " + message);
            }
            catch (Exception e)
            {
                message = "MP4 저장 실패: " + e.Message + " · 메모리 버퍼를 보존했습니다. 녹화 창에서 저장을 재시도하세요.";
                Debug.LogException(e);
            }
            finally
            {
                saving = false;
                EditorUtility.ClearProgressBar();
            }
            Repaint();
        }

        bool ReleaseCaptures()
        {
            recording = false;
            Camera.onPreCull -= PrepareScreenText;
            Camera.onPostRender -= RestoreScreenText;
            RestoreScreenText(null);
            if (audioCapture)
            {
                bufferedAudio.Add(audioCapture.Drain(stop: true));
                DestroyImmediate(audioCapture);
                audioCapture = null;
            }
            bool success = true;
            // 모든 인코더를 먼저 마감한 후 입력 카메라와 텍스처를 해제한다.
            foreach (var capture in captures)
            {
                try { capture.Controller?.StopRecording(); }
                catch (Exception e) { success = false; Debug.LogException(e); }
                capture.Controller = null;
            }
            foreach (var capture in captures)
            {
                if (capture.Camera) DestroyImmediate(capture.Camera.gameObject);
                if (capture.Texture) { capture.Texture.Release(); DestroyImmediate(capture.Texture); }
                if (capture.Movie) DestroyImmediate(capture.Movie);
                if (capture.Settings) DestroyImmediate(capture.Settings);
            }
            return success;
        }

        // 원본은 Game 카메라 쪽 글자만 켠다. 녹화 카메라는 자기 시점의 면을 켜고 즉시 복원한다.
        void PrepareScreenText(Camera camera)
        {
            if (!recording || !panelTextFront || !panelTextBack || !captures.Any(c => c.Camera == camera)) return;
            frontWasEnabled = panelTextFront.enabled;
            backWasEnabled = panelTextBack.enabled;
            textVisibilityOverridden = true;
            bool front = Vector3.Dot(camera.transform.position - panelTextFront.transform.position, -panelTextFront.transform.forward) >= 0;
            panelTextFront.enabled = front;
            panelTextBack.enabled = !front;
        }

        void RestoreScreenText(Camera camera)
        {
            if (!textVisibilityOverridden || (camera && !captures.Any(c => c.Camera == camera))) return;
            if (panelTextFront) panelTextFront.enabled = frontWasEnabled;
            if (panelTextBack) panelTextBack.enabled = backWasEnabled;
            textVisibilityOverridden = false;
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

        static void CreateCamera(Capture capture, Camera main, Bounds bounds, Vector3 outward, Vector3 up, float margin)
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
            camera.orthographicSize = Mathf.Max(vertical, horizontal / camera.aspect) * margin;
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
