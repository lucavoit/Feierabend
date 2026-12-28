# Uses the finished Feierabend.exe on a real Windows desktop: window, mouse, tray icon, mini timer, restart.
# Saves pictures of the running app in light and dark mode. Runs in CI; it takes over the mouse.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Data, [Parameter(Mandatory)] [string] $Shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Native {
  public struct Rect { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint kind);
  public struct Point { public int X, Y; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint flags, uint ms, out IntPtr result);
  public static IntPtr At(int x, int y) { return GetAncestor(WindowFromPoint(new Point { X = x, Y = y }), 2); }
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out Rect r, int size);
}
'@
[void][Native]::SetProcessDPIAware()
$auto = [System.Windows.Automation.AutomationElement]
$root = $auto::RootElement
$scope = [System.Windows.Automation.TreeScope]
$env:FEIERABEND_DATA = $Data
New-Item -ItemType Directory -Force $Shots | Out-Null

function Until([string] $what, [scriptblock] $test, [int] $seconds = 20) {
    $end = (Get-Date).AddSeconds($seconds)
    do {
        $found = try { & $test } catch { $null }
        if ($found) { return $found }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $end)
    Report
    throw "Not seen: $what"
}
# What is on the screen, for the log.
function Report {
    Picture-Screen 'failed'
    foreach ($top in $root.FindAll($scope::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
        $c = $top.Current
        Write-Host "window '$($c.Name)' $($c.ClassName) $($c.BoundingRectangle)"
        if ($c.Name -notlike 'Feierabend*' -and $c.ClassName -notmatch 'Tray|Overflow') { continue }
        foreach ($e in $top.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            $c = $e.Current
            Write-Host "    $($c.ControlType.ProgrammaticName) '$($c.Name)' id=$($c.AutomationId) $($c.ClassName) $($c.BoundingRectangle)"
        }
    }
    $log = Join-Path $Data 'error.log'
    if (Test-Path $log) { Get-Content $log | Write-Host }
}
function Check([string] $what, $ok) {
    if (-not $ok) { Report; throw "Failed: $what" }
    Write-Host "ok  $what"
}
function By($property, $value) { [System.Windows.Automation.PropertyCondition]::new($property, $value) }
function Window([string] $title) { $root.FindFirst($scope::Children, (By $auto::NameProperty $title)) }
function Part($window, [string] $id) { Until $id { $window.FindFirst($scope::Descendants, (By $auto::AutomationIdProperty $id)) } }
function Part-Class($window, [string] $class) { Until $class { $window.FindFirst($scope::Descendants, (By $auto::ClassNameProperty $class)) } }
function Texts($window) { ($window.FindAll($scope::Descendants, (By $auto::ControlTypeProperty ([System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) -join ' ' }
function Press($window, [string] $id) { (Part $window $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500 }
function Mouse([double] $x, [double] $y) { [void][Native]::SetCursorPos([int]$x, [int]$y); Start-Sleep -Milliseconds 60 }
function Click([double] $x, [double] $y) { Mouse $x $y; [Native]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [Native]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 500 }
function Center($element) { $r = $element.Current.BoundingRectangle; ($r.X + $r.Width / 2), ($r.Y + $r.Height / 2) }
function Save([int] $x, [int] $y, [int] $w, [int] $h, [string] $name) {
    $image = [System.Drawing.Bitmap]::new($w, $h)
    $graphics = [System.Drawing.Graphics]::FromImage($image)
    $graphics.CopyFromScreen($x, $y, 0, 0, $image.Size)
    $image.Save((Join-Path $Shots "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $image.Dispose()
}
function Picture-Screen([string] $name) { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; Save $b.X $b.Y $b.Width $b.Height $name }
# The share of pixels in a part of the screen that stand out clearly from the most common brightness.
function Contrast($r) {
    $image = [System.Drawing.Bitmap]::new([int]$r.Width, [int]$r.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($image)
    $graphics.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $image.Size)
    $light = foreach ($y in 4..($image.Height - 6)) { foreach ($x in 16..($image.Width - 6)) { [int]($image.GetPixel($x, $y).GetBrightness() * 20) } }
    $graphics.Dispose(); $image.Dispose()
    $most = [int]($light | Group-Object -NoElement | Sort-Object Count -Descending | Select-Object -First 1).Name
    [Math]::Round(100 * @($light | Where-Object { [Math]::Abs($_ - $most) -ge 9 }).Count / $light.Count, 1)
}
function Picture($window, [string] $name) {
    $h = [IntPtr]$window.Current.NativeWindowHandle
    [void][Native]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 700
    $r = [Native+Rect]::new()
    [void][Native]::DwmGetWindowAttribute($h, 9, [ref]$r, 16)
    Save $r.Left $r.Top ($r.Right - $r.Left) ($r.Bottom - $r.Top) $name
}
$login = @{ Authorization = 'Bearer desktop-test' }
function Api([string] $path) { Invoke-RestMethod "http://127.0.0.1:8767$path" -Headers $login }
function Day([string] $date) { Api "/days?from=$date&to=$date" }
function Start-App([string[]] $arguments = @()) {
    if ($arguments) { Start-Process $Exe -ArgumentList $arguments -PassThru } else { Start-Process $Exe -PassThru }
}

# The tray icon may be behind the arrow for hidden icons.
function Find-Tray {
    $name = [System.Windows.Automation.PropertyCondition]::TrueCondition
    foreach ($attempt in 1..2) {
        foreach ($bar in $root.FindAll($scope::Children, $name)) {
            if ($bar.Current.ClassName -notin 'Shell_TrayWnd', 'TopLevelWindowForOverflowXamlIsland', 'NotifyIconOverflowWindow') { continue }
            foreach ($e in $bar.FindAll($scope::Descendants, (By $auto::ControlTypeProperty ([System.Windows.Automation.ControlType]::Button)))) {
                if ($e.Current.Name -match 'Feierabend' -and $e.Current.ClassName -notmatch 'TaskListButton') { return $e }
            }
        }
        $bar = $root.FindFirst($scope::Children, (By $auto::ClassNameProperty 'Shell_TrayWnd'))
        $arrow = $bar.FindAll($scope::Descendants, (By $auto::ControlTypeProperty ([System.Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -match 'Hidden' -or $_.Current.AutomationId -eq 'SystemTrayIcon' } | Select-Object -First 1
        if ($arrow) { Click @(Center $arrow)[0] @(Center $arrow)[1]; Start-Sleep 1 }
    }
}

try { Set-DisplayResolution -Width 1920 -Height 1080 -Force; Start-Sleep 2 } catch { Write-Host "Resolution: $_" }
Write-Host "Screen $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds)"
$theme = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
New-Item $theme -Force | Out-Null
(New-Object -ComObject Shell.Application).MinimizeAll() # an empty desktop
Start-Sleep 1

foreach ($mode in 'light', 'dark') {
    Set-ItemProperty $theme AppsUseLightTheme ([int]($mode -eq 'light')) -Type DWord
    Set-ItemProperty $theme SystemUsesLightTheme ([int]($mode -eq 'light')) -Type DWord
    # Tells the taskbar, as the Windows settings do
    $ignored = [IntPtr]::Zero
    [void][Native]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [IntPtr]::Zero, 'ImmersiveColorSet', 2, 3000, [ref]$ignored)
    Start-Sleep 2
    $env:FEIERABEND_NOW = if ($mode -eq 'light') { '2027-01-14T14:20:12' } else { '2027-01-14T14:52:30' }
    $app = Start-App
    $w = Until 'the window' { Window 'Feierabend' } 40
    foreach ($page in 'Today', 'WhatIf', 'Projects', 'Export', 'Calendar', 'Settings') {
        Press $w "Nav$page"
        if ($page -eq 'Calendar') {
            foreach ($view in 'Month', 'Year', 'Week') { # it stays at the week for the test with the mouse
                Press $w "Show$view"
                Mouse 2 2
                Picture $w "$($view.ToLower())-$mode"
            }
            continue
        }
        Mouse 2 2
        Picture $w "$($page.ToLower())-$mode"
    }
    foreach ($section in 'DaysOff', 'Reminders', 'Display', 'App') {
        Press $w "Section_$section"
        Picture $w "settings-$($section.ToLower())-$mode"
    }
    Check "$mode window shows all pages" (-not $app.HasExited)

    if ($mode -eq 'light') {
        # The app's own title bar, with the real mouse
        $handle = [IntPtr]$w.Current.NativeWindowHandle
        function Edges { $r = [Native+Rect]::new(); [void][Native]::DwmGetWindowAttribute($handle, 9, [ref]$r, 16); $r }
        function State { $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState }
        [void][Native]::SetForegroundWindow($handle)
        $r = Edges
        $top = (Part $w 'Vital').Current.BoundingRectangle.Y - $r.Top
        Check "there is no second title bar above it ($top)" ($top -gt 30 -and $top -lt 65)
        $x = $r.Left + 500; $y = $r.Top + 18
        Mouse $x $y
        [Native]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
        foreach ($i in 1..10) { Mouse ($x + 6 * $i) ($y + 3 * $i) }
        [Native]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep 1
        $moved = Edges
        Check "the title bar moves the window ($($moved.Left - $r.Left), $($moved.Top - $r.Top))" (($moved.Left - $r.Left) -gt 40 -and ($moved.Top - $r.Top) -gt 15)
        foreach ($i in 1..2) { [Native]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Native]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80 }
        Start-Sleep 1
        Check "a double click maximizes it ($(State))" ("$(State)" -eq 'Maximized')
        Picture-Screen 'maximized'
        $big = Edges
        Click ($big.Right - 70) ($big.Top + 18)
        Check "the button in the middle makes it small again ($(State))" ("$(State)" -eq 'Normal')
        $small = Edges
        Click ($small.Right - 117) ($small.Top + 18)
        Check "it can be minimized ($(State))" ("$(State)" -eq 'Minimized')
        $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal')
        Start-Sleep 1
        $small = Edges
        Mouse ($small.Right - 23) ($small.Top + 18)
        Start-Sleep -Milliseconds 500
        Save $small.Left $small.Top ($small.Right - $small.Left) 60 'titlebar-close'
        Click ($small.Right - 23) ($small.Top + 18)
        [void](Until 'the window closed' { -not (Window 'Feierabend') })
        Check 'the X closes the window and the app keeps running' (-not $app.HasExited)
        [void](Start-App).WaitForExit(15000)
        $w = Until 'the window' { Window 'Feierabend' }
    }

    if ($mode -eq 'light') {
        # Draw an entry on Monday from 17:00 to 18:30 with the real mouse. The calendar shows 6:00 to 21:00.
        Check 'the interface answers' ((Api '/projects').Count -eq 4)
        $before = (Day '2027-01-11').duration
        Press $w 'NavCalendar'
        [void][Native]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle)
        $c = (Part $w 'Calendar').Current.BoundingRectangle
        $hour = ($c.Height - 60) / 15
        $x = $c.X + 100
        Mouse $x ($c.Y + 52 + 11 * $hour)
        [Native]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
        foreach ($i in 1..9) { Mouse $x ($c.Y + 52 + (11 + $i / 6) * $hour) }
        Picture-Screen 'drawing'
        [Native]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep 1
        Picture $w 'entry-light'
        Check 'an entry can be drawn with the mouse' ((Day '2027-01-11').duration - $before -eq 5400)
        Check 'the gap before it is a break' ((Day '2027-01-11').breaks.Count -eq 2)
        [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
        Start-Sleep -Milliseconds 500
        [System.Windows.Forms.SendKeys]::SendWait('^z')
        Start-Sleep 1
        Check 'Ctrl+Z takes it back' ((Day '2027-01-11').duration -eq $before)
    }

    # The timer in the taskbar
    $bar = Until 'the timer in the taskbar' { Window 'Feierabend in the taskbar' }
    $handle = [IntPtr]$bar.Current.NativeWindowHandle
    $at = $bar.Current.BoundingRectangle
    $shell = $root.FindFirst($scope::Children, (By $auto::ClassNameProperty 'Shell_TrayWnd'))
    $free = (Part-Class $shell 'TrayNotifyWnd').Current.BoundingRectangle
    Check "it is in the taskbar, left of the tray icons ($at, tray $free)" ($at.Top -ge $shell.Current.BoundingRectangle.Top -and $at.Bottom -le $shell.Current.BoundingRectangle.Bottom -and [Math]::Abs($at.Right - $free.Left) -le 2 -and $at.Width -gt 100)
    $middle = Center $bar
    function On-Top { [Native]::At([int]$middle[0], [int]$middle[1]) -eq $handle }
    Check 'nothing covers it' (On-Top)
    Mouse 2 2
    Start-Sleep 1
    $contrast = Contrast $at
    Check "its text stands out ($contrast % of the pixels)" ($contrast -gt 4)
    $first = Texts $bar
    Start-Sleep 2
    Check "it counts ($first)" ((Texts $bar) -ne $first)
    Click ($at.Left - 60) $middle[1] # an empty spot of the taskbar
    Start-Sleep 1
    Check 'it stays visible after a click on the taskbar' (On-Top)
    Click $middle[0] $middle[1]
    [void](Until 'the mini timer' { Window 'Feierabend timer' })
    Mouse 2 2
    Start-Sleep 1
    Picture-Screen "taskbar-$mode"
    Check 'a click opens the mini timer' $true
    Click $middle[0] $middle[1]
    [void](Until 'the mini timer closed again' { -not (Window 'Feierabend timer') })
    Check 'and another click closes it' $true
    if ($mode -eq 'light') {
        $form = [System.Windows.Forms.Form]@{ FormBorderStyle = 'None'; WindowState = 'Maximized'; TopMost = $true; BackColor = 'Black' }
        $form.Show(); $form.Activate(); [void][Native]::SetForegroundWindow($form.Handle)
        foreach ($i in 1..20) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 100 }
        Check 'it makes room for a full-screen app' (-not (Window 'Feierabend in the taskbar'))
        $form.Close(); [System.Windows.Forms.Application]::DoEvents()
        $bar = Until 'the timer in the taskbar again' { Window 'Feierabend in the taskbar' }
        Check 'and comes back' $true
    }

    if ($mode -eq 'light') {
        # The layouts from the settings, on the real taskbar
        function Switch-Check([string] $id) { (Part $w $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1 }
        Press $w 'NavSettings'
        Press $w 'Section_Display'
        $widths = foreach ($layout in 'Small', 'Time', 'Full', 'Balance') {
            Press $w "Taskbar_$layout"
            Start-Sleep 1
            $at = (Window 'Feierabend in the taskbar').Current.BoundingRectangle
            Check "$layout stays next to the tray icons ($at)" ([Math]::Abs($at.Right - $free.Left) -le 2)
            Save ($at.X - 20) $shell.Current.BoundingRectangle.Y 700 $shell.Current.BoundingRectangle.Height "taskbar-$($layout.ToLower())"
            $at.Width
        }
        Check "each layout is wider than the one before ($widths)" ($widths[0] -lt $widths[1] -and $widths[1] -lt $widths[2] -and $widths[2] -lt $widths[3])
        Switch-Check 'TaskbarOn'
        Check 'it can be switched off' (-not (Window 'Feierabend in the taskbar'))
        Switch-Check 'TaskbarOn'
        Switch-Check 'MiniOn'
        $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        [void](Until 'the window closed' { -not (Window 'Feierabend') })
        $middle = Center (Until 'the timer in the taskbar' { Window 'Feierabend in the taskbar' })
        Click $middle[0] $middle[1]
        $w = Until 'the window' { Window 'Feierabend' }
        Check 'without the mini timer a click opens the window' (-not (Window 'Feierabend timer'))
        Press $w 'NavSettings'
        Press $w 'Section_Display'
        Switch-Check 'MiniOn'
        Press $w 'Taskbar_Full'
    }

    # Tray icon and mini timer
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    [void](Until 'the window closed' { -not (Window 'Feierabend') })
    Check 'closing the window keeps the app running' (-not $app.HasExited)
    $icon = Until 'the tray icon' { Find-Tray } 30
    Write-Host "Tray icon: $($icon.Current.Name)"
    $p = Center $icon
    Click $p[0] $p[1]
    $mini = Until 'the mini timer' { Window 'Feierabend timer' }
    Mouse 2 2
    Start-Sleep 1
    Picture-Screen "desktop-$mode"
    Picture $mini "mini-$mode"
    $area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $box = $mini.Current.BoundingRectangle
    Check "the mini timer is in the corner at the tray ($box in $area)" ([Math]::Abs($box.Right - $area.Right) -le 2 -and [Math]::Abs($box.Bottom - $area.Bottom) -le 2)
    if ($mode -eq 'light') {
        Press $mini 'Mini_2'
        Check 'the mini timer switches the project' ((Api '/running').project_name -eq 'Customer portal')
        Press $mini 'MiniBreak'
        Check 'the mini timer starts a break' ($null -eq (Api '/running'))
        Press $mini 'MiniMain'
        Click ($area.Width / 2) ($area.Height / 3)
        [void](Until 'the mini timer closed after a click elsewhere' { -not (Window 'Feierabend timer') })
        Check 'the mini timer closes on its own' $true

        $second = Start-App
        Check 'a second start ends' ($second.WaitForExit(15000))
        [void](Until 'the window again' { Window 'Feierabend' })
        Check 'and opens the window of the first' (-not $app.HasExited)
        $app.Kill(); $app.WaitForExit()
        $env:FEIERABEND_NOW = '2027-01-14T14:40:00'
        $app = Start-App @('--tray')
        $running = Until 'the interface after a restart' { Api '/running' } 40
        Check 'the running project survives a crash' ($running.project_name -eq 'Customer portal')
        Check 'starting with Windows opens no window' (-not (Window 'Feierabend'))
    }
    $app.Kill(); $app.WaitForExit()
    Start-Sleep 1
}

# The first start, with an empty data folder. Settings of Windows that it changes are put back.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
$startsBefore = (Get-Item $run).GetValue('Feierabend')
$firstData = "$Data-first"
$env:FEIERABEND_DATA = $firstData
$env:FEIERABEND_NOW = '2027-01-14T08:00:00'
Set-ItemProperty $theme AppsUseLightTheme 1 -Type DWord
$app = Start-App
$w = Until 'the window' { Window 'Feierabend' } 40
Picture $w 'setup-welcome'
Press $w 'SetupStart'
Picture $w 'setup-hours'
Press $w 'SetupNext'
(Part $w 'BalancePlus').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
Start-Sleep 1
Write-Host "Focus: $([System.Windows.Automation.AutomationElement]::FocusedElement.Current.AutomationId)"
[void][Native]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle)
$p = Center (Part $w 'SetupBalance')
Click $p[0] $p[1]
[System.Windows.Forms.SendKeys]::SendWait('12:30')
Start-Sleep 1
Picture $w 'setup-numbers'
Check 'the balance shows what was typed' ((Texts $w) -match '\+12:30')
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
Start-Sleep 1
Picture $w 'setup-projects'
Press $w 'SetupNext'
Picture $w 'setup-summary'
Press $w 'SetupClockIn'
Check 'the first start ends with the running day' ((Part $w 'Headline').Current.Name -eq 'Feierabend at 16:12')
Check 'and starts with Windows from now on' ((Get-Item $run).GetValue('Feierabend') -like "*$(Split-Path $Exe -Leaf)*--tray")
$app.Kill(); $app.WaitForExit()
$app = Start-App
$w = Until 'the window' { Window 'Feierabend' } 40
Check 'it is not asked for again' (Part $w 'NavToday')
$app.Kill(); $app.WaitForExit()

# The end of that day, without a window: clocked out in the mini timer
$env:FEIERABEND_NOW = '2027-01-14T17:00:00'
$app = Start-App @('--tray')
$p = Center (Until 'the timer in the taskbar' { Window 'Feierabend in the taskbar' } 40)
Click $p[0] $p[1]
$mini = Until 'the mini timer' { Window 'Feierabend timer' }
Press $mini 'MiniMain'
$reward = Until 'the reward' { Window 'Feierabend reward' }
$at = $reward.Current.BoundingRectangle
$area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
Check "clocking out shows the sunset without a window ($(Texts $reward))" ((Texts $reward) -match 'Feierabend!' -and -not (Window 'Feierabend'))
Check "it is in the corner by the tray ($at)" ([Math]::Abs($at.Right - $area.Right) -le 2 -and [Math]::Abs($at.Bottom - $area.Bottom) -le 2)
Check 'it does not take the focus' ([Native]::GetForegroundWindow() -ne [IntPtr]$reward.Current.NativeWindowHandle)
Check 'the mini timer makes room for it' (-not (Window 'Feierabend timer'))
Mouse 2 2
Start-Sleep -Milliseconds 900
Picture-Screen 'reward-sparks'
Start-Sleep 3
Picture-Screen 'reward'
[void](Until 'the reward closed by itself' { -not (Window 'Feierabend reward') })
Check 'it closes by itself' $true
$app.Kill(); $app.WaitForExit()
if ($startsBefore) { Set-ItemProperty $run Feierabend $startsBefore } else { Remove-ItemProperty $run Feierabend }
Check 'no errors were logged in the first start' (-not (Test-Path (Join-Path $firstData 'error.log')))
Check 'no errors were logged' (-not (Test-Path (Join-Path $Data 'error.log')))
