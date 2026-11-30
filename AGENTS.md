# Scope

This is an independent Unity project for raw BLE connectivity to the physical OxyCut mockup.

- Keep edits inside this project. Do not edit or push the original xrmemory-oxycut-ble repository.
- Current scope ends at BLE connection/status, raw key reception, display and logging.
- Do not implement button matching, model button highlights, machine actions, command routing, or firmware changes without a later explicit user request.
- Keep matching ideas only in Docs/BUTTON_MATCHING_PLAN.md. This document must never be loaded as runtime configuration.
- The user requested skipping tests for the initial implementation. Do not run tests, Play Mode, builds, firmware uploads or hardware experiments for that task.
- Do not claim a physical BLE connection is verified without observing a real connection.
- Make scoped local commits. Do not push without an explicit user request.
