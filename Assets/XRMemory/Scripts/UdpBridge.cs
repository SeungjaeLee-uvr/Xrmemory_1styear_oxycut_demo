// 목업 하드웨어·외부 프로그램 연동용 UDP 다리.
//  수신(기본 9750): 한 줄 텍스트 "BTN_SYSTEM_ACTIVATE" 또는 "SIG_A_BACKFIRE" → 3D 버튼을 누른 것과 같이 처리
//  송신(기본 127.0.0.1:9751): 모든 조작 기록(JSON 한 줄)을 그대로 보낸다 → 2팀 MSG 생성기·xr_memory 플랫폼이 실시간 수신
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace XRMemory
{
    public class UdpBridge : IDisposable
    {
        public readonly ConcurrentQueue<string> Inbox = new ConcurrentQueue<string>();
        UdpClient rx, tx;
        Thread th;
        volatile bool run;
        IPEndPoint outEp;

        public void Start(int listenPort, string sendHost, int sendPort)
        {
            try
            {
                rx = new UdpClient(listenPort);
                run = true;
                th = new Thread(Loop) { IsBackground = true, Name = "XRMemoryUdp" };
                th.Start();
                Debug.Log($"[XRMemory] UDP 수신 대기: {listenPort}");
            }
            catch (Exception e) { Debug.LogWarning($"[XRMemory] UDP 수신 포트 {listenPort} 사용 불가: {e.Message}"); }
            try
            {
                if (sendPort > 0) { tx = new UdpClient(); outEp = new IPEndPoint(IPAddress.Parse(sendHost), sendPort); }
            }
            catch (Exception e) { Debug.LogWarning($"[XRMemory] UDP 송신 설정 실패: {e.Message}"); }
        }

        void Loop()
        {
            var ep = new IPEndPoint(IPAddress.Any, 0);
            while (run)
            {
                try
                {
                    var data = rx.Receive(ref ep);
                    var msg = Encoding.UTF8.GetString(data).Trim();
                    if (msg.Length > 0 && msg.Length < 256) Inbox.Enqueue(msg);
                }
                catch (SocketException) { if (!run) break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception) { /* 무시하고 계속 */ }
            }
        }

        public void Send(string line)
        {
            if (tx == null || outEp == null) return;
            try { var b = Encoding.UTF8.GetBytes(line); tx.Send(b, b.Length, outEp); } catch { }
        }

        public void Dispose()
        {
            run = false;
            try { rx?.Close(); } catch { }
            try { tx?.Close(); } catch { }
        }
    }
}
