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

        public void Add(float[] samples)
        {
            if (samples.Length == 0 || !budget.Reserve((long)samples.Length * sizeof(float))) return;
            blocks.Add(samples);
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
        sealed class Patch { public RectInt Area; public byte[] Jpeg; }
        sealed class Frame { public double Seconds; public Patch[] Patches; public long Bytes; }
        const int TileSize = 256, MaxDeltaTiles = 8;
        // 원시 프레임을 무제한 큐에 쌓지 않는다. 뷰당 작업 1개, 전체 압축 작업 2개만 실행한다.
        static readonly SemaphoreSlim CompressionWorkers = new SemaphoreSlim(2);
        readonly RecordingMemoryBudget budget;
        readonly BufferedRecordingAudio audio;
        readonly List<Frame> frames = new List<Frame>();
        readonly int width, height;
        readonly long workingBytes;
        readonly List<RectInt> changedTiles = new List<RectInt>(MaxDeltaTiles);
        byte[] raw, previous, tile;
        bool hasPrevious;
        double lastSubmittedTime = double.NegativeInfinity;
        Task<Frame> pending;
        public string Failure { get; private set; }
        public int Dropped { get; private set; }
        public int ReusedFrames { get; private set; }
        public bool Saved { get; private set; }
        public int FrameCount => frames.Count;
        public double LastTime { get; private set; }

        public BufferedMovie(int width, int height, RecordingMemoryBudget budget, BufferedRecordingAudio audio)
        {
            this.width = width; this.height = height; this.budget = budget; this.audio = audio;
            int bytes = checked(width * height * 4);
            workingBytes = (long)bytes * 2 + TileSize * TileSize * 4;
            if (!budget.Reserve(workingBytes)) throw new InvalidOperationException("녹화 버퍼를 할당할 메모리가 부족합니다.");
            try
            {
                raw = new byte[bytes];
                previous = new byte[bytes];
                tile = new byte[TileSize * TileSize * 4];
            }
            catch { budget.Release(workingBytes); throw; }
        }

        public void AddVideo(NativeArray<byte> bytes, MediaTime time)
        {
            if (Failure != null || raw == null) return;
            if (pending != null && !pending.IsCompleted) { Dropped++; return; }
            CollectFrame();
            if (Failure != null || budget.Full) { Dropped++; return; }
            if (bytes.Length != raw.Length) { Failure = "녹화 도중 영상 해상도가 변경됐습니다."; return; }
            double seconds = time.rate.numerator > 0 ? (double)time.count * time.rate.denominator / time.rate.numerator : 0;
            // 차분은 이전 프레임에 의존하므로 늦게 도착한 프레임을 사후 정렬하지 않는다.
            if (seconds <= lastSubmittedTime) { Dropped++; return; }
            lastSubmittedTime = seconds;
            LastTime = Math.Max(LastTime, seconds);
            bytes.CopyTo(raw);
            pending = Task.Run(async () =>
            {
                await CompressionWorkers.WaitAsync().ConfigureAwait(false);
                try
                {
                    return CompressChanges(seconds);
                }
                finally { CompressionWorkers.Release(); }
            });
        }

        Frame CompressChanges(double seconds)
        {
            // 해시나 오차 허용 대신 원본 바이트를 비교해 작은 글자/불꽃 변화도 보존한다.
            if (hasPrevious && raw.AsSpan().SequenceEqual(previous)) return null;
            changedTiles.Clear();
            bool fullFrame = !hasPrevious;
            for (int y = 0; y < height && !fullFrame; y += TileSize)
                for (int x = 0; x < width; x += TileSize)
                {
                    var area = new RectInt(x, y, Math.Min(TileSize, width - x), Math.Min(TileSize, height - y));
                    if (!TileChanged(area)) continue;
                    // 큰 움직임은 전체 JPEG 한 장으로 처리해 압축 호출 수를 제한한다.
                    if (changedTiles.Count == MaxDeltaTiles) { fullFrame = true; break; }
                    changedTiles.Add(area);
                }

            var patches = new Patch[fullFrame ? 1 : changedTiles.Count];
            if (fullFrame)
            {
                patches[0] = EncodePatch(raw, new RectInt(0, 0, width, height));
                Buffer.BlockCopy(raw, 0, previous, 0, raw.Length);
            }
            else
            {
                for (int i = 0; i < changedTiles.Count; i++)
                {
                    var area = changedTiles[i];
                    for (int row = 0; row < area.height; row++)
                    {
                        int offset = ((area.y + row) * width + area.x) * 4;
                        Buffer.BlockCopy(raw, offset, tile, row * area.width * 4, area.width * 4);
                        Buffer.BlockCopy(raw, offset, previous, offset, area.width * 4);
                    }
                    patches[i] = EncodePatch(tile, area);
                }
            }
            hasPrevious = true;
            long size = 64 + patches.Length * 64L;
            foreach (var patch in patches) size += patch.Jpeg.Length;
            return new Frame { Seconds = seconds, Patches = patches, Bytes = size };
        }

        bool TileChanged(RectInt area)
        {
            for (int row = 0; row < area.height; row++)
            {
                int offset = ((area.y + row) * width + area.x) * 4;
                if (!raw.AsSpan(offset, area.width * 4).SequenceEqual(previous.AsSpan(offset, area.width * 4))) return true;
            }
            return false;
        }

        static Patch EncodePatch(byte[] pixels, RectInt area)
        {
            // EncodeArrayToJPG는 thread-safe. Unity 객체 생성이나 파일 쓰기는 하지 않는다.
            var jpeg = ImageConversion.EncodeArrayToJPG(pixels, GraphicsFormat.R8G8B8A8_UNorm,
                (uint)area.width, (uint)area.height, (uint)area.width * 4, 95);
            if (jpeg == null || jpeg.Length == 0) throw new InvalidOperationException("프레임 압축 실패");
            return new Patch { Area = area, Jpeg = jpeg };
        }

        void CollectFrame()
        {
            if (pending == null) return;
            try
            {
                var frame = pending.GetAwaiter().GetResult();
                if (frame == null) ReusedFrames++;
                else if (budget.Reserve(frame.Bytes)) frames.Add(frame);
                else Dropped++;
            }
            catch (Exception e) { Failure = e.Message; }
            finally { pending = null; }
        }

        public void Complete()
        {
            CollectFrame();
            if (raw != null)
            {
                budget.Release(workingBytes);
                raw = previous = tile = null;
            }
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
                        // 출력 시각 사이에 여러 차분이 있어도 의존 순서대로 모두 복원한다.
                        while (loaded < current)
                        {
                            foreach (var patch in frames[++loaded].Patches)
                            {
                                var area = patch.Area;
                                if (!image.LoadImage(patch.Jpeg) || image.width != area.width || image.height != area.height)
                                    throw new InvalidOperationException("버퍼 프레임 복원 실패");
                                rgba.SetPixels32(area.x, area.y, area.width, area.height, image.GetPixels32());
                            }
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
            foreach (var frame in frames) budget.Release(frame.Bytes);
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
        public bool CanCaptureAudio => false;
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
        public void AddAudioFrame(NativeArray<float> bytes) { }
        public void CloseStream() { buffer?.Complete(); }
    }
}
