# Grip: start with Windows. Registers the "Grip" scheduled task for you (no admin needed) and adds a
# Start menu shortcut, both pointing at Grip.exe in this folder. Run it again after moving the folder.
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1            # install
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Remove    # undo
# The task starts Grip 15 s after you sign in, on every unlock, and every 5 minutes if it isn't
# running; only one copy ever runs, so the extra starts just exit. The task must be called "Grip":
# --swap-in and --rollback start Grip again through it.
param([switch]$Remove, [string]$TaskName = 'Grip')
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$exe = Join-Path $dir 'Grip.exe'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Grip.lnk'

$oldLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'Octo.lnk'    # Grip was called Octo until 12-2026

if ($Remove) {
    schtasks.exe /Delete /TN $TaskName /F 2>$null | Out-Null
    if (Test-Path $link) { Remove-Item $link }
    # an install from before the rename: only if it starts the Octo.exe in this folder
    $old = schtasks.exe /Query /TN Octo /XML 2>$null | Out-String
    if ($old -match [regex]::Escape('<Command>' + (Join-Path $dir 'Octo.exe') + '</Command>')) { schtasks.exe /Delete /TN Octo /F 2>$null | Out-Null }
    if (Test-Path $oldLink) { Remove-Item $oldLink }
    "Removed the '$TaskName' task and the Start menu shortcut. Grip itself is untouched: quit it from the tray."
    return
}

if (-not (Test-Path $exe)) { throw "Grip.exe is not in $dir. Unzip the release (or build it) first." }
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
function X([string]$s) { [Security.SecurityElement]::Escape($s) }
$xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Grip tray app. Starts at sign-in (+15 s), on every unlock, and every 5 minutes if it is not running; extra starts exit (single instance).</Description>
  </RegistrationInfo>
  <Principals>
    <Principal id="Author">
      <UserId>$(X $user)</UserId>
      <LogonType>InteractiveToken</LogonType>
    </Principal>
  </Principals>
  <Settings>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <Priority>4</Priority>
    <RestartOnFailure>
      <Count>5</Count>
      <Interval>PT1M</Interval>
    </RestartOnFailure>
    <StartWhenAvailable>true</StartWhenAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
  </Settings>
  <Triggers>
    <LogonTrigger>
      <Delay>PT15S</Delay>
      <UserId>$(X $user)</UserId>
      <Repetition>
        <Interval>PT5M</Interval>
        <StopAtDurationEnd>false</StopAtDurationEnd>
      </Repetition>
    </LogonTrigger>
    <SessionStateChangeTrigger>
      <StateChange>SessionUnlock</StateChange>
      <UserId>$(X $user)</UserId>
    </SessionStateChangeTrigger>
  </Triggers>
  <Actions Context="Author">
    <Exec>
      <Command>$(X $exe)</Command>
      <Arguments>--quiet</Arguments>
      <WorkingDirectory>$(X $dir)</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"@
$tmp = Join-Path $env:TEMP ('grip-task-' + [Guid]::NewGuid().ToString('N') + '.xml')
try {
    [IO.File]::WriteAllText($tmp, $xml, [Text.Encoding]::Unicode)
    $out = schtasks.exe /Create /TN $TaskName /XML $tmp /F 2>&1
    if ($LASTEXITCODE -ne 0) { throw "schtasks could not create the task: $out" }
}
finally { Remove-Item $tmp -ErrorAction SilentlyContinue }

$sh = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($link)
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $dir
$lnk.Description = 'Grip: the gamepad and mouse buttons run the PC'
$lnk.Save()

"Installed: the '$TaskName' task starts $exe, and Grip is in the Start menu."
"Start it now from the Start menu, or: schtasks /Run /TN $TaskName"
