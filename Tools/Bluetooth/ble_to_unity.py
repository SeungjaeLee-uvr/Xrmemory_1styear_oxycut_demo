"""Receive raw R4 BLE notifications. This project does not map keys to actions."""
import argparse
import asyncio
import contextlib
import json
import socket
import sys
import uuid
from datetime import datetime, timezone
from pathlib import Path

SERVICE_UUID = "6f4b3a10-2d21-4c15-a6d3-786d656d6f72"
KEY_UUID = "6f4b3a11-2d21-4c15-a6d3-786d656d6f72"
PROTOCOL = "mockup-ble-link/1"


class RawBridge:
    def __init__(self, udp, args):
        self.udp = udp
        self.args = args
        self.bridge_id = uuid.uuid4().hex
        self.session_id = ""
        self.device = ""
        self.state = "starting"
        self.detail = ""
        self.index = 0
        self.last_sequence = None
        self.labels = json.loads(Path(__file__).with_name("key_labels.json").read_text(encoding="utf-8-sig"))

    def emit(self, kind, **fields):
        self.index += 1
        packet = dict(protocol=PROTOCOL, kind=kind, bridge_id=self.bridge_id,
                      session_id=self.session_id, index=self.index, device=self.device,
                      timestamp_utc=datetime.now(timezone.utc).isoformat(), **fields)
        if not self.args.monitor_only:
            try:
                self.udp.sendto(json.dumps(packet, ensure_ascii=False).encode("utf-8"),
                                ("127.0.0.1", self.args.unity_port))
            except OSError as error:
                # Do not queue or replay a key when Unity is closed or unreachable.
                print(f"UDP delivery error (no replay): {error}", file=sys.stderr, flush=True)

    def status(self, state, detail=""):
        self.state, self.detail = state, detail
        print(f"{state.upper()}: {detail}", flush=True)
        self.heartbeat()

    def heartbeat(self):
        self.emit("status", state=self.state, detail=self.detail)

    async def heartbeat_loop(self):
        while True:
            self.heartbeat()
            await asyncio.sleep(1)

    def notify(self, _characteristic, data):
        if len(data) != 4 or data[0] != 1 or not 1 <= data[1] <= 45:
            print("Rejected invalid BLE notification", file=sys.stderr, flush=True)
            return
        key, sequence = data[1], int.from_bytes(data[2:4], "little")
        gap = 0
        if self.last_sequence is not None:
            delta = (sequence - self.last_sequence) & 0xffff
            if delta == 0 or delta > 0x7fff:
                return
            gap = delta - 1
        self.last_sequence = sequence
        label = self.labels.get(f"KEY:{key}", "")
        self.emit("key", key=key, sequence=sequence, gap=gap,
                  label=label, raw_hex=bytes(data).hex())
        print(f"RAW #{sequence}: KEY:{key} [{label}]" +
              (f" (missing {gap})" if gap else ""), flush=True)


async def run(args):
    from bleak import BleakClient, BleakScanner
    from bleak.exc import BleakBluetoothNotAvailableError, BleakError

    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
        # One bridge per destination port. Different ports remain independent.
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as instance_lock:
            try:
                instance_lock.bind(("127.0.0.1", args.unity_port))
                instance_lock.listen(1)
            except OSError as error:
                raise RuntimeError(f"Bridge already running or TCP port {args.unity_port} in use") from error
            bridge = RawBridge(udp, args)
            heartbeat_task = asyncio.create_task(bridge.heartbeat_loop())
            try:
                while True:
                    bridge.device = ""
                    bridge.session_id = ""
                    bridge.status("scanning", "Searching XRMemory-R4")
                    try:
                        device = await BleakScanner.find_device_by_filter(
                            lambda dev, adv: SERVICE_UUID in [u.lower() for u in (adv.service_uuids or [])]
                            and (not args.address or dev.address.lower() == args.address.lower()),
                            timeout=10, service_uuids=[SERVICE_UUID])
                        if device is None:
                            bridge.status("scanning", "No R4 found; check board power and BLE firmware")
                            await asyncio.sleep(2)
                            continue
                        bridge.device = device.address
                        bridge.session_id = uuid.uuid4().hex
                        bridge.last_sequence = None
                        disconnected = asyncio.Event()
                        options = {"services": [SERVICE_UUID]}
                        if sys.platform == "win32":
                            options["winrt"] = {"use_cached_services": False}
                        bridge.status("connecting", device.address)
                        async with BleakClient(device, disconnected_callback=lambda _client: disconnected.set(),
                                               **options) as client:
                            # Subscribe only: reading the last characteristic value replays an old press.
                            await client.start_notify(KEY_UUID, bridge.notify)
                            bridge.status("connected", "BLE notifications subscribed")
                            await disconnected.wait()
                        bridge.status("disconnected", "Reconnecting; offline keys are not replayed")
                    except BleakBluetoothNotAvailableError as error:
                        bridge.status("error", str(error))
                        raise RuntimeError("Bluetooth adapter unavailable or access denied: " + str(error)) from error
                    except (BleakError, OSError, asyncio.TimeoutError) as error:
                        bridge.status("disconnected", str(error))
                    await asyncio.sleep(2)
            finally:
                heartbeat_task.cancel()
                with contextlib.suppress(asyncio.CancelledError):
                    await heartbeat_task
                bridge.status("stopped", "Bridge stopped")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity-port", type=int, default=19760)
    parser.add_argument("--address", help="Choose a specific device address (macOS: device UUID)")
    parser.add_argument("--monitor-only", action="store_true", help="Print raw inputs without UDP delivery")
    args = parser.parse_args()
    if not 1 <= args.unity_port <= 65535:
        parser.error("UDP port must be between 1 and 65535")
    try:
        asyncio.run(run(args))
    except KeyboardInterrupt:
        return 0
    except (ImportError, RuntimeError, OSError) as error:
        print(f"BLE startup failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
