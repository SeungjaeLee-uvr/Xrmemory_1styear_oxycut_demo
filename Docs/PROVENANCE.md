# Source record

## 2026-12-04 — Deduplicate the in-memory recording buffer

The user requested lower recording memory/lag while retaining 1080p/30fps and export only after stopping, explicitly skipping tests. Based on local `main` commit `d1a1680`, the buffer now compares raw frames on the existing bounded background workers. Identical frames require no JPEG or new frame entry. Small changes store only changed 256-pixel tiles at the existing JPEG quality 95; more than eight changed tiles fall back to one whole-frame JPEG. Export replays every preceding patch in timestamp order before writing the fixed-rate MP4, including patches between two output frames. Out-of-order input is dropped rather than sorting a dependent delta chain. The first frame is always complete; retry retains the full chain until a file is finalized.

Working arrays are reused and charged to the existing RAM limit. Comparison adds one raw frame plus tile scratch per view (about 8.2 MiB at 1920×1080), in exchange for reducing repeated stored image data. UI status refresh is capped at 4 Hz without reducing audio draining or health checks. The three views, R/E/H behavior, deferred saving, listener audio capture and native state machine remain unchanged. Recording, playback, reconstruction, visual quality and performance tests are skipped at the user’s request; no measured memory/latency improvement is claimed. Validation: scoped static review and diff checks; the Unity 6000.3.12f1 C# compiler completed successfully using the existing generated Editor response file with output redirected to a temporary folder. Unity itself was not started for a test.

## 2026-12-03 — Three recording views

Replaced the six directional recordings with `panel.mp4` (front-on CNC control panel close-up), `game.mp4` (current Game view), and `isometric.mp4` (whole-machine orthographic isometric view). The panel camera follows its moving model parent, frames the panel without the stand, and temporarily selects the visible screen-text face for each recording camera. The isometric camera uses equal world-axis contributions and whole-machine bounds. Menu, HUD, file counts, and documentation now describe three views; 1080p/30fps settings, deferred export, R/E, and H remain. Live-audio fix is preserved from local `main` commit `02f1c0c`.

Recording/playback/visual legibility/performance tests remain skipped per the user’s standing request. The saved model hierarchy was used to identify the CNC panel and screen text placement. Unity 6000.3.12f1 script compilation and scoped diff checks passed.

## 2026-12-03 — Keep live audio audible during recording

The user clarified that the app becomes silent while recording. Recorder 5.1.8 AudioInput calls AudioRenderer.Start, which Unity documents as silencing live output. Disabled Recorder audio capture and added a temporary listener-side OnAudioFilterRead tap that leaves output untouched, transfers PCM through a bounded ring buffer, and feeds the existing deferred MP4 audio buffer once. This replaces the audio path from local `main` commit `2244d41`.

Read-only inspection of existing `Recordings/20261203_140316_574_b4c3c9/game.mp4` found 48 kHz stereo AAC, 56.233 seconds, and non-silent samples (peak -19.6 dB). This is evidence about the previous file, not a new recording test. Unity 6000.3.12f1 script compilation and scoped diff checks passed. New recording/listening and hardware tests remain skipped per the user’s standing instruction.

## 2026-12-03 — Deferred MP4 export

The user reported recording stalls and requested saving once after recording, explicitly retaining 1080p/30fps. The six-view recorder now collects JPEG-compressed frames in memory with bounded background work; it records application audio once. All capture sessions stop before MediaEncoder writes the six MP4 files sequentially. Capture timestamps drive fixed-30fps export with repeated frames for capture gaps. A RAM budget ends capture and saves before unbounded growth. R/E and H behavior from local `main` commit `4fe5032` remain unchanged. Recording/playback/synchronization/performance tests remain skipped at the user's request; no measured speedup is claimed.

Validation: scoped static review and `git diff --check`; Unity 6000.3.12f1 completed script compilation successfully. A view with no captured frames is reported as missing without preventing other views from being exported. Pre-existing package and ProjectSettings changes remain outside this change.

## 2026-12-03 — Game recording controls and keyboard mapping

Added recording controls to the Game view, using the six-view Editor recorder introduced in local `main` commit `d3250ba`. H hides the recording controls along with the other HUD; R starts recording and E stops it even when the HUD is hidden. The original controller's session reset moved to Shift+R. Emergency shutdown moved from E to F8 in both the JSON mapping and built-in fallback; the keyboard consumer also handles the old E mapping retained during script reload. UI labels reflect the new keys. The procedure state machine and physical BLE mappings are unchanged. Per the user's instruction, recording, playback, keyboard, and scenario tests were skipped; the change was reviewed statically.

## 2026-12-03 — User-supplied ZIP application integration

Authoritative application source: `/Users/seungjaelee/Downloads/XRMemory_OxyCut.zip`.
SHA-256: `21ffca7a73fcd8f9ed2a88533ce32a78b7f6fa271cd1c8837945800c6c93b261`.
The original ZIP remains unchanged. Imported its Assets, excluding OS metadata. Library/cache, local settings, source Logs and Backups were not imported.
The identical FBX and its .meta were moved to the ZIP's original path, preserving hash and GUID without a duplicate asset.

The native ProcedureMachine, scene effects, TorchPresentation, shaders, script guide and field data replace the prior standalone simulator. The retained BLE validator calls the original OxyCutController.Press with via=BLE; the returned StepResult feeds existing raw matching logs. Controller changes expose readiness/state/mapping/results and display BLE status in the original scrollable control panel. The scene and scene builder attach the receiver. Four shutdown labels reflect the physical mockup; normal button nodes follow the ZIP.

The project keeps its independent identity and BLE port. Added only the built-in video and screenshot modules required by imported code. ProjectSettings.asset and preexisting generated settings were not replaced. Per the user's latest instruction, scenario/hardware tests are skipped for this integration. Earlier PASS records refer to the previous minimal app, not this ZIP integration.

## 2026-12-03 — Shutdown extension

The user subsequently requested ten mappings including shutdown. Added source-documented keys 9/25/5/4 and their model nodes, reusing the already imported shutdown guards without changing the state machine. Firmware and the source repository remain unchanged.

## 2026-12-03

With explicit user authorization, copied `FirstDemoMachine.cs` and `OxyMachine.cs` from source commit `677ec8de1bf3a4e495541eb1b40c44dbfc98c81e`, changing only their namespace to MockupBleLink. Six physical-key/model-node mappings reuse that source's documented normal procedure. The source repository remains untouched. The new receiver logs additive matching results; raw packet fields are preserved.

## 2026-11-30

Created 2026-11-30 (Asia/Seoul).

Source repository: https://github.com/SeungjaeLee-uvr/xrmemory-oxycut-ble

Source commit: `677ec8de1bf3a4e495541eb1b40c44dbfc98c81e`.

Copied only the OxyCutStation_v0.3 model/materials, base scene layout, input settings, BLE firmware and physical-label inventory. The source project was not modified. BLE UUIDs and the four-byte firmware format are preserved. Application controllers, button bindings, experiment scenes, logging/graph systems, Meta packages and developer settings are not imported. Firmware is supplied unchanged as a reference; no upload was performed.

This is an independent local repository; no remote is configured.
