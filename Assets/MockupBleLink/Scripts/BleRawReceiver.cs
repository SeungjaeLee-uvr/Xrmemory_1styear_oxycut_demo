using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace MockupBleLink
{
    // Validate and deduplicate raw input before forwarding it to the normal-procedure mapping.
    public sealed class BleRawReceiver : MonoBehaviour
    {
        const string Protocol = "mockup-ble-link/1";
        public int listenPort = 19760;
        public float heartbeatTimeoutSeconds = 4f;
        public string Status { get; private set; } = "Waiting for bridge";
        public string LastKey { get; private set; } = "-";
        public int ReceivedCount { get; private set; }

        [Serializable]
        sealed class Packet
        {
            public string protocol, kind, bridge_id, session_id, device, timestamp_utc;
            public string state, detail, label, raw_hex;
            public long index;
            public int key, sequence, gap;
        }

        [Serializable]
        sealed class LogEntry
        {
            public string received_utc;
            public Packet packet;
            public NormalProcedure.MatchResult matching;
        }

        UdpClient socket;
        StreamWriter log;
        string activeBridge = "", device = "", detail = "", logPath = "", logError = "";
        string lastSession = "";
        int lastSequence = -1;
        long lastIndex;
        float lastHeartbeat = -1f;
        int missingBle, missingUdp;
        readonly Queue<string> recent = new Queue<string>();
        Vector2 scroll;
        NormalProcedure procedure;

        void OnEnable()
        {
            procedure = GetComponent<NormalProcedure>();
            if (!procedure) procedure = gameObject.AddComponent<NormalProcedure>();
            ReceivedCount = missingBle = missingUdp = 0;
            lastIndex = 0;
            lastHeartbeat = -1f;
            activeBridge = lastSession = device = detail = logError = "";
            lastSequence = -1;
            LastKey = "-";
            recent.Clear();
            try
            {
                socket = new UdpClient(AddressFamily.InterNetwork);
                socket.Client.ExclusiveAddressUse = true;
                socket.Client.Bind(new IPEndPoint(IPAddress.Loopback, listenPort));
                socket.Client.Blocking = false;
                Status = "Waiting for bridge";
            }
            catch (Exception error)
            {
                Status = "Receiver error";
                detail = error.Message;
                Close();
                Debug.LogError("[BLE Raw] " + detail);
                return;
            }
            try
            {
                string folder = Path.Combine(Application.persistentDataPath, "RawBleLogs");
                Directory.CreateDirectory(folder);
                logPath = Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff") + "_" + Guid.NewGuid().ToString("N") + ".jsonl");
                log = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (Exception error)
            {
                logError = error.Message;
                Debug.LogWarning("[BLE Raw] Logging unavailable: " + logError);
            }
        }

        void Update()
        {
            if (socket == null) return;
            // Bound work per frame so malformed local traffic cannot stall the view.
            try
            {
                for (int i = 0; i < 128 && socket.Available > 0; i++)
                {
                    var sender = new IPEndPoint(IPAddress.Any, 0);
                    byte[] bytes = socket.Receive(ref sender);
                    if (!IPAddress.IsLoopback(sender.Address) || bytes.Length > 4096) continue;
                    Packet packet;
                    try { packet = JsonUtility.FromJson<Packet>(Encoding.UTF8.GetString(bytes)); }
                    catch (ArgumentException) { continue; }
                    if (!Valid(packet)) continue;

                    if (packet.bridge_id != activeBridge)
                    {
                        // Do not mix two concurrently running bridges. A stopped/stale bridge can be replaced.
                        if (activeBridge.Length > 0 && lastHeartbeat >= 0 &&
                            Time.realtimeSinceStartup - lastHeartbeat <= heartbeatTimeoutSeconds &&
                            Status != "stopped") continue;
                        activeBridge = packet.bridge_id;
                        lastIndex = 0;
                        lastSequence = -1;
                        lastSession = "";
                    }
                    if (packet.index <= lastIndex) continue;
                    if (lastIndex > 0) missingUdp += (int)Math.Min(packet.index - lastIndex - 1, int.MaxValue - missingUdp);
                    lastIndex = packet.index;
                    device = packet.device;

                    NormalProcedure.MatchResult matching = null;
                    if (packet.kind == "status")
                    {
                        lastHeartbeat = Time.realtimeSinceStartup;
                        Status = packet.state;
                        detail = packet.detail;
                    }
                    else
                    {
                        if (packet.session_id != lastSession)
                        {
                            lastSession = packet.session_id;
                            lastSequence = -1;
                        }
                        if (lastSequence >= 0)
                        {
                            int delta = (packet.sequence - lastSequence) & 0xffff;
                            if (delta == 0 || delta > 0x7fff) continue;
                        }
                        lastSequence = packet.sequence;
                        ReceivedCount++;
                        missingBle += packet.gap;
                        LastKey = "KEY:" + packet.key + " [" + packet.label + "] #" + packet.sequence;
                        recent.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + LastKey);
                        while (recent.Count > 12) recent.Dequeue();
                        Debug.Log("[BLE Raw] " + LastKey);
                        matching = procedure.HandleKey(packet.key);
                    }
                    WriteLog(packet, matching);
                }
            }
            catch (SocketException error)
            {
                if (error.SocketErrorCode != SocketError.WouldBlock)
                {
                    Status = "Receiver error";
                    detail = error.Message;
                    Close();
                }
            }
            if (socket != null && lastHeartbeat >= 0 &&
                Time.realtimeSinceStartup - lastHeartbeat > heartbeatTimeoutSeconds)
            {
                Status = "Bridge heartbeat lost";
                detail = "BLE connection state unknown; restart or check the bridge.";
            }
        }

        static bool Valid(Packet p)
        {
            if (p == null || p.protocol != Protocol || p.index <= 0 ||
                !Guid.TryParseExact(p.bridge_id, "N", out _)) return false;
            if (p.kind == "status")
                return p.state == "starting" || p.state == "scanning" || p.state == "connecting" ||
                       p.state == "connected" || p.state == "disconnected" || p.state == "error" || p.state == "stopped";
            if (p.kind != "key" || !Guid.TryParseExact(p.session_id, "N", out _) || p.key < 1 || p.key > 45 ||
                p.sequence < 0 || p.sequence > 65535 || p.gap < 0 || p.gap > 32766) return false;
            string expected = "01" + p.key.ToString("x2") + (p.sequence & 255).ToString("x2") + (p.sequence >> 8).ToString("x2");
            return string.Equals(expected, p.raw_hex, StringComparison.Ordinal);
        }

        void WriteLog(Packet packet, NormalProcedure.MatchResult matching)
        {
            if (log == null) return;
            try
            {
                log.WriteLine(JsonUtility.ToJson(new LogEntry { received_utc = DateTime.UtcNow.ToString("O"), packet = packet, matching = matching }));
            }
            catch (Exception error)
            {
                logError = error.Message;
                try { log.Dispose(); } catch (IOException) { }
                log = null;
            }
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12, 12, Mathf.Min(530, Screen.width - 24), Mathf.Max(120, Screen.height - 24)), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("MOCKUP / BLE LINK");
            GUILayout.Label("Status: " + Status);
            GUILayout.Label(detail);
            GUILayout.Label("Device: " + (string.IsNullOrEmpty(device) ? "-" : device));
            GUILayout.Label("Local receiver: 127.0.0.1:" + listenPort);
            GUILayout.Space(10);
            GUILayout.Label("Received: " + ReceivedCount + "   BLE gaps: " + missingBle + "   UDP gaps: " + missingUdp);
            GUILayout.Label("Last raw input: " + LastKey);
            procedure.DrawStatus();
            GUILayout.Space(10);
            foreach (string line in recent) GUILayout.Label(line);
            GUILayout.Space(10);
            GUILayout.Label("Raw log: " + (string.IsNullOrEmpty(logError) ? logPath : "unavailable: " + logError));
            GUILayout.Label("View: right drag / middle drag / wheel");
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void OnDisable() { Close(); }
        void OnApplicationQuit() { Close(); }
        void Close()
        {
            socket?.Close();
            socket = null;
            try { log?.Dispose(); } catch (IOException) { }
            log = null;
        }
    }
}
