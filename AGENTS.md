# Scope

This is an independent Unity project for raw BLE connectivity to the physical OxyCut mockup.

- Keep edits inside this project. Do not edit or push the original xrmemory-oxycut-ble repository.
- On 2026-12-03 the user authorized minimal button matching and actual mockup connection checks.
- Current scope includes the ten normal-procedure and shutdown keys (45, 40, 13, 8, 14, 38, 9, 25, 5, 4), their model highlights, simulated S0–S6 state/timers and shutdown back to S0, and raw input plus matching-result logs.
- Additional key mappings, realistic cutting effects and firmware changes still require a later explicit user request.
- Keep matching ideas only in Docs/BUTTON_MATCHING_PLAN.md. This document must never be loaded as runtime configuration.
- The initial 2026-11-30 implementation skipped tests. The 2026-12-03 request authorizes the needed tests, Play Mode and BLE connection checks. Firmware uploads remain outside scope.
- Do not claim a physical BLE connection is verified without observing a real connection.
- Make scoped local commits. Do not push without an explicit user request.
