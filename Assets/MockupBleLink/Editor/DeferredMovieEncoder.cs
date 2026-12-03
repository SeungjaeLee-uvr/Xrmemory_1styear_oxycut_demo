using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEditor.Media;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace MockupBleLink.Editor
{
    public sealed class RecordingMemoryBudget
    {
        public readonly long Limit;
        public long Used { get; private set; }
        public bool Full { get; private set; }

        public RecordingMemoryBudget(long limit) { Limit = limit; }
        public bool Reserve(long bytes)
        {
            if (Used + bytes > Limit) { Full = true; return false; }
            Used += bytes;
            return true;
        }
        public void Release(long bytes) { Used -= bytes; }
    }

    public sealed class BufferedRecordingAudio
    {
        public readonly int SampleRate;
        public readonly ushort Channels;
        readonly RecordingMemoryBudget budget;
        readonly List<float[]> blocks = new List<float[]>();

        public BufferedRecordingAudio(RecordingMemoryBudget budget, int sampleRate, ushort channels)
        { this.budget = budget; SampleRate = sampleRate; Channels = channels; }

        public void Add(NativeArray<float> samples)
        {
            if (samples.Length == 0 || !budget.Reserve((long)samples.Length * sizeof(float))) return;
            blocks.Add(samples.ToArray());
        }

        public sealed class Cursor
        {
            readonly BufferedRecordingAudio audio;
            int block, offset;
            public Cursor(BufferedRecordingAudio audio) { this.audio = audio; }
            public void Fill(NativeArray<float> output)
            {
                int written = 0;
                while (written < output.Length && block < audio.blocks.Count)
                {
                    var source = audio.blocks[block];
                    int count = Math.Min(source.Length - offset, output.Length - written);
                    NativeArray<float>.Copy(source, offset, output, written, count);
                    written += count; offset += count;
                    if (offset == source.Length) { block++; offset = 0; }
                }
                while (written < output.Length) output[written++] = 0;
            }
        }

        public void Clear()
        {
            foreach (var block in blocks) budget.Release((long)block.Length * sizeof(float));
            blocks.Clear();
        }
    }

    public sealed class BufferedMovie
    {
        sealed class Frame { public double Seconds; public byte[] Jpeg; }
        // 원시 프레임을 무제한 큐에 쌓지 않는다. 뷰당 작업 1개, 전체 압축 작업 2개만 실행한다.
        static readonly SemaphoreSlim CompressionWorkers = new SemaphoreSlim(2);
        readonly RecordingMemoryBudget budget;
        readonly BufferedRecordingAudio audio;
        readonly List<Frame> frames = new List<Frame>();
        readonly int width, height;
        byte[] raw;
        Task<Frame> pending;
        public string Failure { get; private set; }
        public int Dropped { get; private set; }
        public bool Saved { get; private set; }
        public int FrameCount => frames.Count;
        public double LastTime => frames.Count == 0 ? 0 : frames[frames.Count - 1].Seconds;

        public BufferedMovie(int width, int height, RecordingMemoryBudget budget, BufferedRecordingAudio audio)
        {
            this.width = width; this.height = height; this.budget = budget; this.audio = audio;
            int bytes = checked(width * height * 4);
            if (!budget.Reserve(bytes)) throw new InvalidOperationException("녹화 버퍼를 할당할 메모리가 부족합니다.");
            raw = new byte[bytes];
        }

        public void AddVideo(NativeArray<byte> bytes, MediaTime time)
        {
            if (Failure != null || raw == null) return;
            if (pending != null && !pending.IsCompleted) { Dropped++; return; }
            CollectFrame();
            if (Failure != null || budget.Full) { Dropped++; return; }
            if (bytes.Length != raw.Length) { Failure = "녹화 도중 영상 해상도가 변경됐습니다."; return; }
            bytes.CopyTo(raw);
            double seconds = time.rate.numerator > 0 ? (double)time.count * time.rate.denominator / time.rate.numerator : 0;
            pending = Task.Run(async () =>
            {
                await CompressionWorkers.WaitAsync().ConfigureAwait(false);
                try
                {
                    // EncodeArrayToJPG는 thread-safe. Unity 객체 생성이나 파일 쓰기는 하지 않는다.
                    var jpeg = ImageConversion.EncodeArrayToJPG(raw, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height, 0, 95);
                    if (jpeg == null || jpeg.Length == 0) throw new InvalidOperationException("프레임 압축 실패");
                    return new Frame { Seconds = seconds, Jpeg = jpeg };
                }
                finally { CompressionWorkers.Release(); }
            });
        }

        public void AddAudio(NativeArray<float> samples) { audio.Add(samples); }

        void CollectFrame()
        {
            if (pending == null) return;
            try
            {
                var frame = pending.GetAwaiter().GetResult();
                if (budget.Reserve(frame.Jpeg.Length)) frames.Add(frame);
                else Dropped++;
            }
            catch (Exception e) { Failure = e.Message; }
            finally { pending = null; }
        }

        public void Complete()
        {
            CollectFrame();
            if (raw != null) { budget.Release(raw.Length); raw = null; }
            frames.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        }

        // 모든 뷰의 캡처를 멈춘 뒤에만 호출한다. MP4 인코더는 이 시점에 처음 생성한다.
        public void Save(string path, double duration, int fps, Action<float> progress)
        {
            if (Saved) return;
            if (raw != null || pending != null) throw new InvalidOperationException("캡처를 종료한 후 저장해야 합니다.");
            if (frames.Count == 0) throw new InvalidOperationException("수집된 영상 프레임이 없습니다.");
            var video = new VideoTrackAttributes
            {
                frameRate = new MediaRational(fps), width = (uint)width, height = (uint)height,
                includeAlpha = false, bitRateMode = UnityEditor.VideoBitrateMode.High
            };
            var sound = new AudioTrackAttributes
            { channelCount = audio.Channels, sampleRate = new MediaRational(audio.SampleRate), language = "" };
            Texture2D image = null, rgba = null;
            NativeArray<float> pcm = default;
            string temporary = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".partial_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mp4");
            try
            {
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                rgba = new Texture2D(width, height, TextureFormat.RGBA32, false);
                pcm = new NativeArray<float>((int)Math.Ceiling((double)audio.SampleRate / fps) * audio.Channels, Allocator.Persistent);
                using (var encoder = new MediaEncoder(temporary, video, sound))
                {
                    var cursor = new BufferedRecordingAudio.Cursor(audio);
                    int total = Math.Max(1, (int)Math.Ceiling(duration * fps));
                    int current = 0, loaded = -1;
                    for (int i = 0; i < total; i++)
                    {
                        double seconds = (double)i / fps;
                        while (current + 1 < frames.Count && frames[current + 1].Seconds <= seconds) current++;
                        if (loaded != current)
                        {
                            if (!image.LoadImage(frames[current].Jpeg)) throw new InvalidOperationException("버퍼 프레임 복원 실패");
                            rgba.SetPixels32(image.GetPixels32());
                            loaded = current;
                        }
                        if (!encoder.AddFrame(width, height, 0, TextureFormat.RGBA32, rgba.GetRawTextureData<byte>()))
                            throw new IOException("MP4 영상 프레임 저장 실패");
                        int samples = (int)(((long)(i + 1) * audio.SampleRate / fps - (long)i * audio.SampleRate / fps) * audio.Channels);
                        var chunk = pcm.GetSubArray(0, samples);
                        cursor.Fill(chunk);
                        if (!encoder.AddSamples(chunk)) throw new IOException("MP4 오디오 저장 실패");
                        if (i % 15 == 0 || i + 1 == total) progress((float)(i + 1) / total);
                    }
                }
                if (!File.Exists(temporary) || new FileInfo(temporary).Length == 0) throw new IOException("저장된 MP4 파일이 비어 있습니다.");
                File.Move(temporary, path);
                Saved = true;
                ClearFrames();
            }
            finally
            {
                if (pcm.IsCreated) pcm.Dispose();
                if (image) UnityEngine.Object.DestroyImmediate(image);
                if (rgba) UnityEngine.Object.DestroyImmediate(rgba);
            }
        }

        public void Discard()
        {
            Complete();
            ClearFrames();
        }

        void ClearFrames()
        {
            foreach (var frame in frames) budget.Release(frame.Jpeg.Length);
            frames.Clear();
        }
    }

    [Serializable, EncoderSettings(typeof(DeferredMovieEncoder))]
    public sealed class DeferredMovieEncoderSettings : IEncoderSettings
    {
        [NonSerialized] public BufferedMovie Buffer;
        public string Extension => "mp4";
        public EncoderCoordinateConvention CoordinateConvention => EncoderCoordinateConvention.OriginIsBottomLeft;
        public bool CanCaptureAlpha => false;
        public bool CanCaptureAudio => true;
        public TextureFormat GetTextureFormat(bool inputContainsAlpha) => TextureFormat.RGBA32;
        public bool SupportsCurrentPlatform() => Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.WindowsEditor;
        public void ValidateRecording(RecordingContext context, List<string> errors, List<string> warnings)
        {
            if (Buffer == null) errors.Add("녹화 메모리 버퍼가 준비되지 않았습니다.");
            if (!SupportsCurrentPlatform()) errors.Add("MP4 저장은 macOS/Windows Unity Editor에서 지원합니다.");
            if (context.width % 2 != 0 || context.height % 2 != 0) errors.Add("MP4 해상도는 짝수여야 합니다.");
        }
    }

    public sealed class DeferredMovieEncoder : IEncoder
    {
        BufferedMovie buffer;
        public void OpenStream(IEncoderSettings settings, RecordingContext context) { buffer = ((DeferredMovieEncoderSettings)settings).Buffer; }
        public void AddVideoFrame(NativeArray<byte> bytes, MediaTime time) { buffer.AddVideo(bytes, time); }
        public void AddAudioFrame(NativeArray<float> bytes) { buffer.AddAudio(bytes); }
        public void CloseStream() { buffer?.Complete(); }
    }
}
