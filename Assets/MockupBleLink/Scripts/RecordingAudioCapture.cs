#if UNITY_EDITOR
using System;
using UnityEngine;

namespace MockupBleLink
{
    [RequireComponent(typeof(AudioListener))]
    public sealed class RecordingAudioCapture : MonoBehaviour
    {
        readonly object gate = new object();
        float[] ring;
        int read, write, count, expectedChannels;
        bool capturing;
        string failure;
        public string Failure { get { lock (gate) return failure; } }

        public void Begin(int sampleRate, int channels)
        {
            lock (gate)
            {
                ring = new float[checked(sampleRate * channels * 2)];
                expectedChannels = channels;
                read = write = count = 0;
                failure = null;
                capturing = true;
            }
        }

        // 출력 배열은 수정하지 않는다. 오디오 스레드에서는 할당·파일 쓰기 없이 복사만 한다.
        void OnAudioFilterRead(float[] data, int channels)
        {
            lock (gate)
            {
                if (!capturing) return;
                if (channels != expectedChannels)
                {
                    failure = "녹화 중 오디오 채널 설정이 변경됐습니다.";
                    capturing = false;
                    return;
                }
                if (data.Length > ring.Length - count)
                {
                    failure = "오디오 수집이 2초 이상 밀려 녹화를 종료합니다.";
                    capturing = false;
                    return;
                }
                int first = Math.Min(data.Length, ring.Length - write);
                Array.Copy(data, 0, ring, write, first);
                Array.Copy(data, first, ring, 0, data.Length - first);
                write = (write + data.Length) % ring.Length;
                count += data.Length;
            }
        }

        // Editor 메인 스레드에서 비운다. stop이면 진행 중인 오디오 콜백까지 마친 뒤 반환한다.
        public float[] Drain(bool stop = false)
        {
            lock (gate)
            {
                if (stop) capturing = false;
                if (count == 0) return Array.Empty<float>();
                var result = new float[count];
                int first = Math.Min(count, ring.Length - read);
                Array.Copy(ring, read, result, 0, first);
                Array.Copy(ring, 0, result, first, count - first);
                read = (read + count) % ring.Length;
                count = 0;
                return result;
            }
        }

        void OnDisable() { lock (gate) capturing = false; }
    }
}
#endif
