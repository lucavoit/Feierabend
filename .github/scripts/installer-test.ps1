# Installs an old version, updates it while the app runs, and uninstalls it. Runs in CI.
# An update can run several rounds, because closing the running app depends on timing.
# Each part is a step of its own in CI, so that it is clear where it stops.
param([Parameter(Mandatory)] [ValidateSet('install', 'inside', 'update', 'uninstall')] [string] $Part, [Parameter(Mandatory)] [string] $Msi, [string] $Old, [int] $Rounds = 1)
$ErrorActionPreference = 'Stop'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$data = "$env:LOCALAPPDATA\Feierabend\feierabend.db"

function Check([string] $what, $ok) {
    if (-not $ok) { throw "Failed: $what" }
    Write-Host "ok  $what"
}
function Until([scriptblock] $test, [int] $seconds = 30) {
    $end = (Get-Date).AddSeconds($seconds)
    do { if (& $test) { return $true }; Start-Sleep -Milliseconds 300 } while ((Get-Date) -lt $end)
    $false
}
function Msi([string] $what, [string] $file, [string] $name) {
    $file = (Resolve-Path $file).Path # msiexec takes no forward slashes
    $log = "msi-$name.log"
    $p = Start-Process msiexec -ArgumentList "$what `"$file`" /qn /norestart /l*v $log" -PassThru
    $null = $p.Handle # keeps the exit code
    $done = $p.WaitForExit(120000)
    # What Windows Installer did about running programs and restarts
    Get-Content $log | Select-String 'RESTART MANAGER|REBOOT|CloseApp|Info 1903|Feierabend (did|was) not|Return value 3' | Select-Object -First 40 | ForEach-Object { Write-Host "    $_" }
    Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 1074, 6008, 41; StartTime = (Get-Date).AddMinutes(-5) } -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "    $($_.TimeCreated) $($_.Message)" }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Microsoft-Windows-RestartManager'; StartTime = (Get-Date).AddSeconds(-30) } -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "    $($_.TimeCreated) $($_.Message)" }
    if (-not $done) {
        Get-Content $log -Tail 40 | Write-Host
        Get-Process msiexec, Feierabend -ErrorAction SilentlyContinue | Format-Table Id, Name, StartTime, MainWindowTitle | Out-String | Write-Host
    }
    Check "$name ends within two minutes" $done
    Check "$name ends without an error or a restart ($($p.ExitCode))" ($p.ExitCode -eq 0)
}
function App { Get-Process Feierabend -ErrorAction SilentlyContinue }
function Entry { Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'Feierabend' } }
# Whether the version of $Msi, such as 0.1.1.msi, is installed. Windows lists it as 0.1.1.0.
function IsNew { ([version](Entry).DisplayVersion).ToString(3) -eq [IO.Path]::GetFileNameWithoutExtension($Msi) }

$exe = "$env:ProgramFiles\Made by Otters\Feierabend\Feierabend.exe"

if ($Part -eq 'install') {
    # As if a test build had been set to start with Windows before.
    if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
    Set-ItemProperty $run Feierabend '"C:\Downloads\Feierabend.exe" --tray'

    Msi '/i' $Msi 'install'
    Check 'it starts by itself' (Until { App })
    Check "from Program Files ($((App).Path))" ((App).Path -eq $exe)
    Check 'as the same user, with its own data' (Until { Test-Path $data })
    Check 'the first start opens the window' (Until { (App).MainWindowTitle -eq 'Feierabend' })
    Check 'the Start menu has it' (Get-ChildItem "$env:ProgramData\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Feierabend*.lnk')
    Check 'Windows starts the installed one from now on' ((Get-ItemProperty $run).Feierabend -eq "`"$exe`" --tray")
    Check "Windows lists it once ($((Entry).DisplayVersion))" (@(Entry).Count -eq 1)
}

# The way a person updates: with the button in the app
if ($Part -eq 'inside') {
    & "$PSScriptRoot/../../otter-kit/scripts/update-test.ps1" -Exe $exe -First SetupSkip, SetupOpen -Data "$env:LOCALAPPDATA\Feierabend" -Msi (Resolve-Path $Msi).Path -Version ([IO.Path]::GetFileNameWithoutExtension($Msi))
    Check "only the new version is listed ($((Entry).DisplayVersion))" (@(Entry).Count -eq 1 -and (IsNew))
}

if ($Part -eq 'update') {
    foreach ($round in 1..$Rounds) {
        if (IsNew) { # the new one is there already, from the round before
            Msi '/x' $Msi 'uninstall'
            Set-ItemProperty $run Feierabend "`"$exe`" --tray"
            Msi '/i' $Old 'install'
            Check "round $round, the old version runs" (Until { App })
        }
        $before = (App).Id
        $version = (Entry).DisplayVersion
        $created = (Get-Item $data).CreationTimeUtc
        Msi '/i' $Msi 'update'
        Check 'the new version runs' (Until { (App) -and (App).Id -ne $before })
        Check "only the new version is listed ($version, now $((Entry).DisplayVersion))" (@(Entry).Count -eq 1 -and [version](Entry).DisplayVersion -gt $version)
        Check 'the exe is the new one' ((Get-Item $exe).VersionInfo.FileVersion -like "$((Entry).DisplayVersion)*")
        Check 'the data is still the same file' ((Get-Item $data).CreationTimeUtc -eq $created)
        Check 'it still starts with Windows' ((Get-ItemProperty $run).Feierabend -eq "`"$exe`" --tray")
        Start-Sleep 3
        Check 'after an update no window opens' ((App).MainWindowTitle -ne 'Feierabend')
    }
}

if ($Part -eq 'uninstall') {
    Msi '/x' $Msi 'uninstall'
    Check 'it no longer runs' (Until { -not (App) })
    Check 'the program is gone' (-not (Test-Path $exe))
    Check 'Windows no longer starts it' (-not (Get-Item $run).GetValue('Feierabend'))
    Check 'it is no longer listed' (-not (Entry))
    Check 'the times are still there' (Test-Path $data)
    $log = "$env:LOCALAPPDATA\Feierabend\error.log"
    if (Test-Path $log) { Get-Content $log | Write-Host }
    Check 'no errors were logged' (-not (Test-Path $log))
}
