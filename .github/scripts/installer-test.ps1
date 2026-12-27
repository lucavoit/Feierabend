# Installs an old version, updates it while the app runs, and uninstalls it. Runs in CI.
param([Parameter(Mandatory)] [string] $Old, [Parameter(Mandatory)] [string] $New)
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
    $p = Start-Process msiexec -ArgumentList "$what `"$file`" /qn /norestart /l*v msi-$name.log" -Wait -PassThru
    Check "$name ends without an error or a restart ($($p.ExitCode))" ($p.ExitCode -eq 0)
}
function App { Get-Process Feierabend -ErrorAction SilentlyContinue }
function Entry { Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'Feierabend' } }

# As if a test build had been set to start with Windows before.
New-Item $run -Force | Out-Null
Set-ItemProperty $run Feierabend '"C:\Downloads\Feierabend.exe" --tray'

Msi '/i' $Old 'install'
Check 'it starts by itself' (Until { App })
$exe = (App | Select-Object -First 1).Path
Check "from Program Files ($exe)" ($exe -like "$env:ProgramFiles\*")
Check 'as the same user, with its own data' (Until { Test-Path $data })
Check 'the first start opens the window' (Until { (App).MainWindowTitle -eq 'Feierabend' })
Check 'the Start menu has it' (Get-ChildItem "$env:ProgramData\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Feierabend*.lnk')
Check 'Windows starts the installed one from now on' ((Get-ItemProperty $run).Feierabend -eq "`"$exe`" --tray")
Check 'version 0.1.0 is listed' (@(Entry).Count -eq 1 -and (Entry).DisplayVersion -eq '0.1.0')

$before = (App).Id
$created = (Get-Item $data).CreationTimeUtc
Msi '/i' $New 'update'
Check 'the new version runs' (Until { (App) -and (App).Id -ne $before })
Check 'only version 0.1.1 is listed' (@(Entry).Count -eq 1 -and (Entry).DisplayVersion -eq '0.1.1')
Check 'the exe is the new one' ((Get-Item $exe).VersionInfo.FileVersion -like '0.1.1*')
Check 'the data is still the same file' ((Get-Item $data).CreationTimeUtc -eq $created)
Check 'it still starts with Windows' ((Get-ItemProperty $run).Feierabend -eq "`"$exe`" --tray")
Start-Sleep 3
Check 'after an update no window opens' ((App).MainWindowTitle -ne 'Feierabend')

Msi '/x' $New 'uninstall'
Check 'it no longer runs' (Until { -not (App) })
Check 'the program is gone' (-not (Test-Path $exe))
Check 'Windows no longer starts it' (-not (Get-Item $run).GetValue('Feierabend'))
Check 'it is no longer listed' (-not (Entry))
Check 'the times are still there' (Test-Path $data)
Check 'no errors were logged' (-not (Test-Path "$env:LOCALAPPDATA\Feierabend\error.log"))
