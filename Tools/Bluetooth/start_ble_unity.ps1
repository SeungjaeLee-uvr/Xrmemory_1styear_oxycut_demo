param(
    [string]$PythonExe,
    [int]$UnityPort = 19760,
    [string]$Address,
    [switch]$MonitorOnly
)
$ErrorActionPreference = 'Stop'
if (!$PythonExe) {
    if (Get-Command py -ErrorAction SilentlyContinue) {
        $PythonExe = (& py -3 -c 'import sys; print(sys.executable)')
    } elseif (Get-Command python -ErrorAction SilentlyContinue) {
        $PythonExe = (Get-Command python).Source
    } else {
        throw 'Python 3.10+ required. Specify -PythonExe C:\path\to\python.exe'
    }
}
& $PythonExe -c 'import sys; assert sys.version_info >= (3, 10), "Python 3.10+ required"'
if ($LASTEXITCODE -ne 0) { throw 'Python 3.10+ required' }
$taskEnvironment = Join-Path $PSScriptRoot '.venv'
$taskPython = Join-Path $taskEnvironment 'Scripts/python.exe'
if (!(Test-Path -LiteralPath $taskPython)) {
    & $PythonExe -m venv $taskEnvironment
    if ($LASTEXITCODE -ne 0) { throw 'Python environment creation failed' }
}
& $taskPython -c "import importlib.metadata as m, sys; sys.exit(0 if any(d.metadata.get('Name','').lower() == 'bleak' and d.version == '3.0.2' for d in m.distributions()) else 1)"
if ($LASTEXITCODE -ne 0) {
    & $taskPython -m pip install -r (Join-Path $PSScriptRoot 'requirements.txt')
    if ($LASTEXITCODE -ne 0) { throw 'Bluetooth library installation failed' }
}
$taskArgs = @('--unity-port', "$UnityPort")
if ($Address) { $taskArgs += @('--address', $Address) }
if ($MonitorOnly) { $taskArgs += '--monitor-only' }
& $taskPython (Join-Path $PSScriptRoot 'ble_to_unity.py') @taskArgs
exit $LASTEXITCODE
