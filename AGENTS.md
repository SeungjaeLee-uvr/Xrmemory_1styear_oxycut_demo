# Scope

This independent Unity project now uses the user-supplied XRMemory_OxyCut.zip application with the existing BLE transport.

- Keep edits inside this project. Do not edit or push the original xrmemory-oxycut-ble repository.
- On 2026-12-03 the user authorized minimal button matching and actual mockup connection checks.
- Current scope includes the ten normal-procedure and shutdown keys (45, 40, 13, 8, 14, 38, 9, 25, 5, 4), the ZIP application's model responses, S0–S6 procedure and E1–E4 shutdown, and raw input plus matching-result logs.
- On 2026-12-03 the user explicitly requested the ZIP application as the base, including its original scene, effects, motion, script guide and History. The ten BLE keys must call its OxyCutController directly; do not restore a separate simulator.
- The user subsequently instructed us to skip tests for this ZIP integration. Do not run scenario or hardware tests for this change.
- Additional physical key mappings and firmware changes still require a later explicit user request.
- Keep matching ideas only in Docs/BUTTON_MATCHING_PLAN.md. This document must never be loaded as runtime configuration.
- The initial 2026-11-30 implementation skipped tests. The 2026-12-03 request authorizes the needed tests, Play Mode and BLE connection checks. Firmware uploads remain outside scope.
- Do not claim a physical BLE connection is verified without observing a real connection.
- Make scoped local commits. Do not push without an explicit user request.
