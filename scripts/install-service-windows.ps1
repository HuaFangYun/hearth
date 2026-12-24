# Runs Hearth (web) in the background on Windows.
#
# For yourself: starts when you sign in, as you, so bots can use Outlook, the screen and your files.
#   .\scripts\install-service-windows.ps1            install / update
#   .\scripts\install-service-windows.ps1 -Uninstall remove
#
# For a server: a Windows service that starts with the computer, before anyone signs in (run as administrator).
#   .\scripts\install-service-windows.ps1 -Service -Password (Read-Host "Hearth password") -OpenFirewall
#   .\scripts\install-service-windows.ps1 -Service             update, keeping its settings
#   .\scripts\install-service-windows.ps1 -Service -Uninstall  remove (data untouched)
#   Add -DryRun to see what -Service would do without changing anything.
param([switch]$Uninstall, [int]$Port = 5290, [string]$Password = "", [switch]$NoLocalTools,
  [switch]$Service, [switch]$OpenFirewall, [switch]$DryRun)
$ErrorActionPreference = "Stop"
$TaskName = "Hearth"
$AppDir = Join-Path $env:LOCALAPPDATA "Hearth-app"
$Repo = Split-Path -Parent $PSScriptRoot

# ------------------------------------------------------------------ the Windows service

function Invoke-Step([string]$What, [scriptblock]$Do) {
  if ($DryRun) { Write-Host "Would: $What"; return }
  Write-Host $What
  & $Do
}

# For programs, which report failure with an exit code rather than an error.
function Assert-Ok([string]$What) { if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." } }

function Install-HearthService {
  $name = "Hearth"; $account = "NT SERVICE\Hearth"   # its own low-privilege account, made by Windows: no password to manage
  $app = Join-Path $env:ProgramFiles "Hearth Server"
  $root = Join-Path $env:ProgramData "Hearth"
  $data = Join-Path $root "data"; $config = Join-Path $root "server.json"
  $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$name"
  $rule = "Hearth web server"

  $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  if (-not $admin -and -not $DryRun) { throw "Run this in PowerShell opened with 'Run as administrator'. (-DryRun shows the steps without it.)" }
  $existing = Get-Service -Name $name -ErrorAction SilentlyContinue

  if ($Uninstall) {
    if ($existing) {
      Invoke-Step "Stop and remove the $name service" {
        Stop-Service $name -Force
        sc.exe delete $name | Out-Null; Assert-Ok "Removing the service"
      }
    }
    Invoke-Step "Remove its firewall rule, if there is one" { Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule }
    Write-Host "The service is removed. Its data is still in $root."
    return
  }

  if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Write-Warning "Hearth is also set to start when you sign in. Two copies would run your routines twice: remove that one with -Uninstall (without -Service)."
  }
  # Anyone can make folders in ProgramData: don't take settings from one that someone else put there first.
  if (-not $DryRun -and (Test-Path $root)) {
    $owner = (Get-Acl $root).GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin "S-1-5-32-544", "S-1-5-18") { throw "$root wasn't made by an administrator. Check what's in it, move it away, and run this again." }
  }
  # An update without -Password, -Port or -NoLocalTools keeps what's there.
  $update = Test-Path $config -ErrorAction SilentlyContinue
  $change = -not $update -or $Password -or $PSBoundParametersOfScript.ContainsKey("Port") -or $NoLocalTools

  # Build before stopping the running one, so a build that fails changes nothing.
  $build = Join-Path ([IO.Path]::GetTempPath()) "hearth-service-build"
  Invoke-Step "Build Hearth" {
    if (Test-Path $build) { Remove-Item $build -Recurse -Force }
    dotnet publish "$Repo\src\Hearth.Web\Hearth.Web.csproj" -c Release -o $build --nologo -v quiet -clp:ErrorsOnly; Assert-Ok "The build"
  }
  if ($existing) { Invoke-Step "Stop the running service" { Stop-Service $name -Force } }
  Invoke-Step "Copy it to $app" {
    robocopy $build $app /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying to $app failed (robocopy exit code $LASTEXITCODE)." }
    Remove-Item $build -Recurse -Force
  }
  if (-not $existing) {
    Invoke-Step "Create the $name service: starts with the computer, runs as $account" {
      New-Service -Name $name -DisplayName "Hearth" -Description "Hearth web server: chat, bots and routines." `
        -BinaryPathName "`"$app\Hearth.Web.exe`"" -StartupType Automatic | Out-Null
      sc.exe config $name obj= $account | Out-Null; Assert-Ok "Setting the service's account"
      sc.exe config $name start= delayed-auto | Out-Null; Assert-Ok "Setting the service to start with the computer"
    }
  }
  Invoke-Step "Restart it after a crash, or when Hearth asks to restart" {
    sc.exe failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null; Assert-Ok "Setting recovery"
    sc.exe failureflag $name 1 | Out-Null; Assert-Ok "Setting recovery"
  }
  Invoke-Step "Create $root, readable only by the service and administrators" {
    New-Item -ItemType Directory -Force $data | Out-Null
    # By SID, so it works on Windows in any language: S-1-5-18 is SYSTEM, S-1-5-32-544 is Administrators.
    icacls $root /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "${account}:(OI)(CI)M" | Out-Null; Assert-Ok "Setting permissions"
  }
  if ($change) {
    $bind = if ($Password) { "0.0.0.0" } else { "127.0.0.1" }   # no password = this computer only
    $summary = if ($update) { "Update the settings in $config" }
      elseif ($Password) { "Write $config (port $Port, password set)" }
      else { "Write $config (port $Port, no password: this computer only)" }
    Invoke-Step $summary {
      # Asks for sign-in on this computer too: several people may sign in to a server.
      $settings = @{ Urls = "http://${bind}:$Port"; Hearth = @{ AllowLocalProcesses = -not $NoLocalTools; SignInOnThisComputer = $true } }
      if ($update) {
        # Keep anything added by hand (such as Microsoft sign-in), and what this run doesn't mention.
        $old = Get-Content $config -Raw | ConvertFrom-Json
        if (-not $old.Hearth) { $old | Add-Member Hearth ([pscustomobject]@{}) }
        if ($Password) { $old.Hearth | Add-Member Password $Password -Force }
        if ($NoLocalTools) { $old.Hearth | Add-Member AllowLocalProcesses $false -Force }
        $usePort = if ($PSBoundParametersOfScript.ContainsKey("Port")) { $Port } else { ([Uri]$old.Urls).Port }
        $bindNow = if ($old.Hearth.Password) { "0.0.0.0" } else { ([Uri]$old.Urls).Host }
        $old | Add-Member Urls "http://${bindNow}:$usePort" -Force
        $settings = $old
      }
      elseif ($Password) { $settings.Hearth.Password = $Password }
      [IO.File]::WriteAllText($config, ($settings | ConvertTo-Json -Depth 10))
    }
  }
  Invoke-Step "Point the service at its data and settings" {
    New-ItemProperty $key -Name Environment -PropertyType MultiString -Force -Value @("HEARTH_SERVICE=1", "HEARTH_DATA_DIR=$data", "HEARTH_CONFIG=$config") | Out-Null
    if (-not [Diagnostics.EventLog]::SourceExists($name)) { [Diagnostics.EventLog]::CreateEventSource($name, "Application") }
  }
  if (-not $DryRun) { $Port = ([Uri](Get-Content $config -Raw | ConvertFrom-Json).Urls.Replace("0.0.0.0", "localhost")).Port }
  if ($OpenFirewall) {
    Invoke-Step "Let other computers on work (domain) and private networks connect to port $Port" {
      Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
      New-NetFirewallRule -DisplayName $rule -Direction Inbound -Action Allow -Protocol TCP -LocalPort $Port -Profile Domain,Private | Out-Null
    }
  }
  Invoke-Step "Start it" { Start-Service $name }
  if ($DryRun) { Write-Host "Nothing was changed."; return }
  for ($i = 0; $i -lt 30; $i++) {
    try { Invoke-WebRequest "http://127.0.0.1:$Port/health" -UseBasicParsing -TimeoutSec 2 | Out-Null; Write-Host "Hearth is running as a service: http://localhost:$Port"; return }
    catch { Start-Sleep 1 }
  }
  throw "The service was installed but isn't answering on port $Port. See Event Viewer > Windows Logs > Application, source Hearth or .NET Runtime."
}

$PSBoundParametersOfScript = $PSBoundParameters
if ($Service) { Install-HearthService; return }
if ($OpenFirewall -or $DryRun) { throw "-OpenFirewall and -DryRun go with -Service." }

# ------------------------------------------------------------------ for yourself: starts when you sign in

if ($Uninstall) {
  Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
  Write-Host "Hearth task removed (data untouched)."; exit 0
}

dotnet publish "$Repo\src\Hearth.Web\Hearth.Web.csproj" -c Release -o $AppDir --nologo -v quiet -clp:ErrorsOnly
$bind = if ($Password) { "0.0.0.0" } else { "127.0.0.1" }   # no password = this PC only
$taskArgs = "`"$AppDir\Hearth.Web.dll`" --urls http://${bind}:$Port"
if (-not $NoLocalTools) { $taskArgs += " --Hearth:AllowLocalProcesses=true" }
if ($Password) { [Environment]::SetEnvironmentVariable("Hearth__Password", $Password, "User") }

$action = New-ScheduledTaskAction -Execute "dotnet" -Argument $taskArgs -WorkingDirectory $AppDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) `
  -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -Hidden
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
Start-ScheduledTask -TaskName $TaskName
Write-Host "Hearth runs when you sign in: http://localhost:$Port"
