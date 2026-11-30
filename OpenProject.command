#!/bin/bash
set -euo pipefail
task_project="$(cd "$(dirname "$0")" && pwd)"
task_unity="/Applications/Unity/Hub/Editor/6000.3.12f1/Unity.app"
if [ ! -d "$task_unity" ]; then
  echo "Unity 6000.3.12f1 is required. Add this folder in Unity Hub: $task_project"
  exit 1
fi
if ! open -n -a "$task_unity" --args -projectPath "$task_project"; then
  exec "$task_unity/Contents/MacOS/Unity" -projectPath "$task_project"
fi
