param(
    [Parameter(Mandatory=$true)][string]$Application,
    [Parameter(Mandatory=$true)][string]$Results,
    [switch]$StartupOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type -Path (Join-Path $PSScriptRoot 'DesktopSmokePointer.cs')
. (Join-Path $PSScriptRoot 'check_desktop_lyrics.ps1')
. (Join-Path $PSScriptRoot 'check_desktop_effects.ps1')
. (Join-Path $PSScriptRoot 'check_desktop_splash.ps1')
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class DesktopSmokeInput {
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Display { public int size; public Rect total, work; public uint flags; }
    [StructLayout(LayoutKind.Sequential)] private struct GuiThread {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public Rect caretBounds;
    }
    [DllImport("user32")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref Display display);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] private static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("kernel32")] private static extern int MulDiv(int number, int numerator, int denominator);

    public static int[] PanelBounds(IntPtr hwnd) {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            Rect r;
            int dpi = GetDpiForWindow(hwnd);
            if (dpi <= 0 || !GetWindowRect(hwnd,out r)) throw new InvalidOperationException("Missing panel bounds.");
            return new[] { r.left, r.top, MulDiv(r.right-r.left,96,dpi), MulDiv(r.bottom-r.top,96,dpi) };
        } finally { SetThreadDpiAwarenessContext(previous); }
    }
    public static int[] MovePanel(IntPtr hwnd) {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var monitor = new Display { size = Marshal.SizeOf(typeof(Display)) };
            if (!GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor)) throw new InvalidOperationException("Missing panel monitor.");
            var prior = PanelBounds(hwnd);
            int dpi = GetDpiForWindow(hwnd);
            int gap = prior[0] == monitor.work.left + 27 ? 41 : 27;
            int w = Math.Min(monitor.work.right-monitor.work.left-gap,MulDiv(prior[2] == 575 ? 560 : 575,dpi,96));
            int h = Math.Min(monitor.work.bottom-monitor.work.top-gap,MulDiv(365,dpi,96));
            if (!SetWindowPos(hwnd,IntPtr.Zero,monitor.work.left+gap,monitor.work.top+gap,w,h,0x14))
                throw new InvalidOperationException("Could not move panel.");
            return PanelBounds(hwnd);
        } finally { SetThreadDpiAwarenessContext(previous); }
    }

    [DllImport("user32", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder caption, int capacity);
    [DllImport("user32", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int capacity);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);

    public static void Escape(IntPtr top) { Key(top, 27, 1); }

    public static void Key(IntPtr top, int key, int scanCode) {
        uint owner, focused;
        uint thread = GetWindowThreadProcessId(top, out owner);
        var gui = new GuiThread { size = Marshal.SizeOf(typeof(GuiThread)) };
        if (thread == 0 || !GetGUIThreadInfo(thread,ref gui) || gui.focus == IntPtr.Zero ||
            GetWindowThreadProcessId(gui.focus,out focused) == 0 || focused != owner)
            throw new InvalidOperationException("The test application does not have a focused window.");
        int down = (scanCode << 16) | 1;
        if (!PostMessage(gui.focus,0x100,new IntPtr(key),new IntPtr(down)) ||
            !PostMessage(gui.focus,0x101,new IntPtr(key),new IntPtr(down | unchecked((int)0xc0000000))))
            throw new InvalidOperationException("Could not send a key to the focused WPF window.");
    }
}
"@
$resultsDir = [IO.Directory]::CreateDirectory($Results).FullName
$exe = (Resolve-Path -LiteralPath $Application).Path
$log = Join-Path $resultsDir 'player.log'
$process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -WindowStyle Hidden -PassThru -ArgumentList @(
    '-avaSmokeOutput', ('"{0}"' -f $resultsDir), '-logFile', ('"{0}"' -f $log))

function Find-Control($root, $name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $name)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Wait-For($description, [scriptblock]$read) {
    $until = [DateTime]::UtcNow.AddSeconds(12)
    do {
        if ($process.HasExited) { throw "Desktop exited while checking $description." }
        $found = & $read
        if ($found) { return $found }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $until)
    throw "Timed out waiting for $description. See $log"
}

function Invoke-Control($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Find-MainWindow {
    $hwnd = [IntPtr]::Zero
    $noClass = [System.Management.Automation.Language.NullString]::Value
    $buffer = [Text.StringBuilder]::new(256)
    while ($true) {
        $hwnd = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$hwnd,$noClass,$noClass)
        if ($hwnd -eq [IntPtr]::Zero) { return [IntPtr]::Zero }
        [uint32]$ownerPid = 0
        $null = [DesktopSmokeInput]::GetWindowThreadProcessId($hwnd,[ref]$ownerPid)
        if ($ownerPid -ne $process.Id -or ![DesktopSmokeInput]::IsWindowVisible($hwnd)) { continue }
        $buffer.Length = 0
        $null = [DesktopSmokeInput]::GetWindowText($hwnd,$buffer,$buffer.Capacity)
        if ($buffer.ToString() -ne 'AvaAvaDance' -and !$buffer.ToString().EndsWith(' ' + [char]0x2014 + ' AvaAvaDance')) { continue }
        $buffer.Length = 0
        if ([DesktopSmokeInput]::GetClassName($hwnd,$buffer,$buffer.Capacity) -gt 0 -and
            $buffer.ToString().StartsWith('HwndWrapper[')) {
            return $hwnd
        }
    }
}

function Find-PanelWindow($caption = '操作パネル', $requiredControl = 'float-frame') {
    $hwnd = [IntPtr]::Zero
    while ($true) {
        $hwnd = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$hwnd,[System.Management.Automation.Language.NullString]::Value,$caption)
        if ($hwnd -eq [IntPtr]::Zero) { return }
        [uint32]$ownerPid = 0
        $null = [DesktopSmokeInput]::GetWindowThreadProcessId($hwnd,[ref]$ownerPid)
        if ($ownerPid -ne $process.Id -or ![DesktopSmokeInput]::IsWindowVisible($hwnd)) { continue }
        $window = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if (!$requiredControl -or (Find-Control $window $requiredControl)) { return $window }
    }
}

function Confirm-OpenDialogCancel {
    $before = Read-Unity 'state' @{section='document'}
    $heading = (Read-Unity 'ui' @{query='(F)'}).items | Where-Object {
        $_.type -eq 'Button' -and $_.label -match '^(ファイル|File)\(F\)$'
    } | Select-Object -First 1
    if (!$heading) { throw 'The File menu heading is missing.' }
    Invoke-Control (Find-Control $root ([string]$heading.id))
    $open = Wait-For 'Open command in the native File menu' {
        $menu = Find-WpfContextMenu $true 'WorkspaceCommandMenu'
        if ($menu) { Find-Control $menu 'Open' }
    }
    Invoke-Control $open
    $dialog = Wait-For 'file chooser owned by the WPF main window' {
        $next = [IntPtr]::Zero
        $noTitle = [System.Management.Automation.Language.NullString]::Value
        while ($true) {
            $next = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$next,'#32770',$noTitle)
            if ($next -eq [IntPtr]::Zero) { break }
            [uint32]$ownerPid = 0
            $null = [DesktopSmokeInput]::GetWindowThreadProcessId($next,[ref]$ownerPid)
            if ($ownerPid -eq $process.Id -and [DesktopSmokeInput]::IsWindowVisible($next) -and
                [DesktopSmokeInput]::GetWindow($next,4) -eq $mainHwnd) { return $next }
        }
    }
    if (![DesktopSmokeInput]::PostMessage($dialog,0x10,[IntPtr]::Zero,[IntPtr]::Zero)) { throw 'Could not cancel the file chooser.' }
    $null = Wait-For 'file chooser to close' { ![DesktopSmokeInput]::IsWindowVisible($dialog) }
    $after = Read-Unity 'state' @{section='document'}
    if ($after.document -ne $before.document -or $after.projectPath -cne $before.projectPath -or $after.modified -ne $before.modified) {
        throw 'Cancelling the native file chooser changed the document.'
    }
}

function Open-OperationPanel {
    $heading = (Read-Unity 'ui' @{query='(W)'}).items | Where-Object {
        $_.type -eq 'Button' -and $_.label -in @('ウィンドウ(W)', 'Windows(W)')
    } | Select-Object -First 1
    if (!$heading) { throw 'Native Windows menu heading is missing.' }
    Invoke-Control (Find-Control $root ([string]$heading.id))
    try {
        $row = Wait-For 'operation panel command in native Windows menu' {
            $popup = Find-WpfContextMenu $true 'WorkspaceCommandMenu'
            if ($popup) { Find-Control $popup 'OperationPanel' }
        }
    }
    catch {
        $menu = (Read-Unity 'ui' @{query='mmd-menu-row';limit=60}).items
        throw "Windows menu failed after invoking '$($heading.label)'. Visible menu rows: $($menu.name -join ', ')"
    }
    Invoke-Control $row
    try { Wait-For 'native operation window' { Find-PanelWindow } }
    catch {
        $logical = (Read-Unity 'ui' @{query='float-frame'}).items
        throw "Operation window not found. Engine field: $($logical | ConvertTo-Json -Compress). $($_.Exception.Message)"
    }
}

function Confirm-SettingsMenus {
    $heading = (Read-Unity 'ui' @{query='(W)'}).items | Where-Object {
        $_.type -eq 'Button' -and $_.label -in @('ウィンドウ(W)', 'Windows(W)')
    } | Select-Object -First 1
    function Open-SettingsItem($id, $control) {
        Invoke-Control (Wait-For 'native Windows menu button' { Find-Control $root ([string]$heading.id) })
        $settings = Wait-For 'native Settings/Preferences submenu' {
            $popup = Find-WpfContextMenu $true 'WorkspaceCommandMenu'
            if ($popup) { Find-Control $popup 'SettingsPreferences' }
        }
        $settings.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $row = Wait-For "native settings item $id" { Find-Control $settings $id }
        Invoke-Control $row
        Wait-For "native settings control $control" { Find-Control $root $control }
    }
    $category = Open-SettingsItem 'Preferences' 'preferences-category-files'
    $picture = Read-Unity 'preview' @{surface='workspace';size=1200}
    [IO.File]::WriteAllBytes((Join-Path $resultsDir 'preferences-interface.png'), [Convert]::FromBase64String($picture))
    Invoke-Control $category
    $remember = Wait-For 'remember folder preference' { Find-Control $root 'preferences-remember-folder' }
    $toggle = $remember.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    $initial = $toggle.Current.ToggleState
    $toggle.Toggle()
    Invoke-Control (Find-Control $root 'preferences-save')
    $null = Wait-For 'saved Preferences to close' { !(Find-Control $root 'preferences-save') }
    Invoke-Control (Open-SettingsItem 'Preferences' 'preferences-category-files')
    $remember = Wait-For 'reopened remember folder preference' { Find-Control $root 'preferences-remember-folder' }
    if ($remember.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq $initial) {
        throw 'The saved file preference did not survive reopening Preferences.'
    }
    $picture = Read-Unity 'preview' @{surface='workspace';size=1200}
    [IO.File]::WriteAllBytes((Join-Path $resultsDir 'preferences.png'), [Convert]::FromBase64String($picture))
    Invoke-Control (Find-Control $root 'preferences-cancel')
    $null = Wait-For 'cancelled Preferences to close' { !(Find-Control $root 'preferences-save') }

    function Open-McpPreference {
        Invoke-Control (Open-SettingsItem 'Preferences' 'preferences-category-integrations')
        Wait-For 'MCP preference' { Find-Control $root 'preferences-mcp-enabled' }
    }
    $mcp = (Open-McpPreference).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    if ($mcp.Current.ToggleState -ne [Windows.Automation.ToggleState]::On) {
        throw 'MCP must be enabled by default.'
    }
    $mcp.Toggle()
    Invoke-Control (Wait-For 'MCP preference Cancel button' { Find-Control $root 'preferences-cancel' })
    $null = Wait-For 'cancelled MCP preference to close' { !(Find-Control $root 'preferences-save') }
    $null = Read-HostedMcp $instance

    $mcp = (Open-McpPreference).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    $mcp.Toggle()
    Invoke-Control (Wait-For 'MCP preference OK button' { Find-Control $root 'preferences-save' })
    $null = Wait-For 'disabled MCP preference to close' { !(Find-Control $root 'preferences-save') }
    $null = Wait-For 'disabled MCP registration to disappear' { !(Get-McpRegistration) }
    try {
        $null = Read-HostedMcp $instance
        throw 'The disabled MCP server still accepted a request.'
    }
    catch [TimeoutException] { }

    $mcp = (Open-McpPreference).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    if ($mcp.Current.ToggleState -ne [Windows.Automation.ToggleState]::Off) {
        throw 'Disabling MCP did not update the preference.'
    }
    $mcp.Toggle()
    Invoke-Control (Wait-For 'MCP preference OK button' { Find-Control $root 'preferences-save' })
    $null = Wait-For 'enabled MCP preference to close' { !(Find-Control $root 'preferences-save') }
    $previousToken = $instance.token
    $script:instance = Wait-For 'MCP registration after re-enabling' { Get-McpRegistration }
    if ($instance.token -eq $previousToken) { throw 'MCP must issue a new connection after re-enabling.' }
    $null = Read-HostedMcp $instance
    Write-Output 'PASS app-owned MCP startup, cancelled edit, disable and re-enable'

    $binding = Open-SettingsItem 'ShortcutPreferences' 'hotkey-binding'
    $binding.SetFocus()
    [DesktopSmokeInput]::Key($mainHwnd, 0x77, 0x42)
    $null = Wait-For 'F8 to appear in the focused hotkey field' {
        $binding.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'F8'
    }
    $picture = Read-Unity 'preview' @{surface='workspace';size=1200}
    [IO.File]::WriteAllBytes((Join-Path $resultsDir 'hotkey-editor.png'), [Convert]::FromBase64String($picture))
    Invoke-Control (Find-Control $root 'hotkey-apply')
    $null = Wait-For 'applied Hotkey Editor to close' { !(Find-Control $root 'hotkey-binding') }
    $binding = Open-SettingsItem 'ShortcutPreferences' 'hotkey-binding'
    if ($binding.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne 'F8') {
        throw 'The saved key did not survive reopening Hotkey Editor.'
    }
    $binding.SetFocus()
    [DesktopSmokeInput]::Escape($mainHwnd)
    $null = Wait-For 'Hotkey Editor to close by Escape' { !(Find-Control $root 'hotkey-binding') }
    $null = Open-SettingsItem 'PerformanceSettings' 'preferences-preview-limit'
    Invoke-Control (Find-Control $root 'performance-settings-cancel')
    $null = Wait-For 'Performance Settings to close' { !(Find-Control $root 'preferences-preview-limit') }
    Write-Output 'PASS WPF settings: Windows submenu, Preferences save and focused hotkey capture'
}

function Close-OperationPanel($window) {
    $hwnd = [IntPtr]$window.Current.NativeWindowHandle
    if (![DesktopSmokeInput]::PostMessage($hwnd, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)) {
        throw 'Could not request native operation window close.'
    }
    $null = Wait-For 'engine and host to close operation window' {
        !(Find-PanelWindow) -and !((Read-Unity 'ui' @{query='float-frame'}).items | Where-Object window -eq 'operations')
    }
}

function Find-WpfContextMenu([bool]$workspace, [string]$automationId = 'WorkspaceContextMenu') {
    $type = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Menu)
    $framework = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::FrameworkIdProperty, 'WPF')
    $condition = [Windows.Automation.AndCondition]::new($type,$framework)
    if ($workspace) {
        $id = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
        $condition = [Windows.Automation.AndCondition]::new($condition,$id)
    }
    $hwnd = [IntPtr]::Zero
    $noString = [System.Management.Automation.Language.NullString]::Value
    while ($true) {
        $hwnd = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$hwnd,$noString,$noString)
        if ($hwnd -eq [IntPtr]::Zero) { return }
        [uint32]$owner = 0
        $null = [DesktopSmokeInput]::GetWindowThreadProcessId($hwnd,[ref]$owner)
        if ($owner -ne $process.Id -or ![DesktopSmokeInput]::IsWindowVisible($hwnd)) { continue }
        try {
            $window = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
            $menu = $window.FindFirst([Windows.Automation.TreeScope]::Subtree, $condition)
            if ($menu -and !$menu.Current.IsOffscreen -and $menu.Current.ClassName -eq 'ContextMenu') { return $menu }
        } catch [Windows.Automation.ElementNotAvailableException] { }
    }
}

function Read-WpfMenuItems($menu) {
    $type = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::MenuItem)
    $items = @($menu.FindAll([Windows.Automation.TreeScope]::Children,$type) | Where-Object {
        $_.Current.FrameworkId -eq 'WPF' -and !$_.Current.IsOffscreen -and $_.Current.Name
    })
    if ($items.Count -lt 2) { throw 'The native WPF context menu must contain named MenuItems.' }
    $items
}

function Confirm-ContextMenuDismissal {
    $screen = $viewport.Current.BoundingRectangle
    $viewX = [int]($screen.Left + $screen.Width * 0.42)
    $viewY = [int]($screen.Top + $screen.Height * 0.32)
    $frame = (Read-Unity 'state' @{section='summary'}).frame
    [DesktopSmokePointer]::RightClick($mainHwnd, $viewX, $viewY)
    $menu = Wait-For 'WPF viewport context menu' { Find-WpfContextMenu $true }
    if (!(Read-WpfMenuItems $menu | Where-Object { $_.Current.IsEnabled })) {
        throw 'The viewport context menu has no enabled actions.'
    }
    [DesktopSmokeInput]::Escape($mainHwnd)
    $null = Wait-For 'Escape to dismiss viewport context menu' { !(Find-WpfContextMenu $true) }

    $box = (Find-Control $root 'current-frame').Current.BoundingRectangle
    [DesktopSmokePointer]::RightClick($mainHwnd, [int]($box.Left+$box.Width/2), [int]($box.Top+$box.Height/2))
    $fieldMenu = Wait-For 'WPF frame field text menu' { Find-WpfContextMenu $false }
    $null = Read-WpfMenuItems $fieldMenu
    if ($fieldMenu.Current.AutomationId -eq 'WorkspaceContextMenu') { throw 'The frame text box opened an editing-surface menu.' }
    if ($fieldMenu.Current.BoundingRectangle.Contains([double]$viewX, [double]$viewY)) {
        throw 'The outside click point is inside the frame field menu.'
    }
    [DesktopSmokePointer]::Click($mainHwnd, $viewX, $viewY)
    $null = Wait-For 'outside click to dismiss frame field context menu' { !(Find-WpfContextMenu $false) }
    if ((Read-Unity 'state' @{section='summary'}).frame -ne $frame) { throw 'Dismissing a context menu changed the current frame.' }
}

function Confirm-DetachedPreviewMenu {
    $caption = 'AvaAvaDance プレビュー'
    $null = Read-Unity 'command' @{id='core.SeparateWindow'}
    $preview = Wait-For 'detached WPF preview' { Find-PanelWindow $caption $null }
    $box = $preview.Current.BoundingRectangle
    [DesktopSmokePointer]::RightClick([IntPtr]$preview.Current.NativeWindowHandle,
        [int]($box.Left+$box.Width/2), [int]($box.Top+$box.Height/2))
    $menu = Wait-For 'context menu in the detached preview' { Find-WpfContextMenu $true }
    $close = Read-WpfMenuItems $menu | Where-Object { $_.Current.Name -in @('プレビューを閉じる', 'Close preview') }
    if (!$close -or !$close.Current.IsEnabled) { throw 'The detached preview menu is missing its close action.' }
    Invoke-Control $close
    $null = Wait-For 'context action to close the detached preview' {
        !(Find-PanelWindow $caption $null) -and !(Find-WpfContextMenu $true)
    }
}

function Confirm-ViewportRightDrags {
    $box = $viewport.Current.BoundingRectangle
    $x = [int]($box.Left + $box.Width * 0.4)
    $y = [int]($box.Top + $box.Height * 0.35)
    $track = (Read-Unity 'tracks' @{owner='scene'}).items | Where-Object channel -eq 'Camera' | Select-Object -First 1
    if (!$track) { throw 'The scene has no camera for the viewport drag test.' }
    $handle = @{owner='scene';track=$track.id}
    $null = Read-Unity 'select' $handle
    $initial = (Read-Unity 'keys' $handle).current
    [DesktopSmokePointer]::RightDrag($mainHwnd, $x, $y, $false)
    $orbit = Wait-For 'right drag after left click to rotate the camera' {
        $pose = (Read-Unity 'keys' $handle).current
        if ($pose.Euler.Y -gt $initial.Euler.Y + 1) { $pose }
    }
    if (Find-WpfContextMenu $true) { throw 'Right drag opened the viewport context menu.' }

    $view = @{surface='camera';size=240}
    $image = Wait-For 'camera image after orbit has settled' {
        $prior = Read-Unity 'preview' $view
        Start-Sleep -Milliseconds 100
        $next = Read-Unity 'preview' $view
        if ($prior -ceq $next) { return $next }
    }
    [DesktopSmokePointer]::RightDrag($mainHwnd, $x, $y, $true)
    $null = Wait-For 'Alt+right drag to dolly the working view' { (Read-Unity 'preview' $view) -cne $image }
    $after = (Read-Unity 'keys' $handle).current
    if ($after.Distance -ne $orbit.Distance -or $after.Euler.Y -ne $orbit.Euler.Y -or
        (Find-WpfContextMenu $true)) { throw 'Alt+right drag edited the animated camera or opened a context menu.' }
}

function Click-TimelineTick {
    $before = (Read-Unity 'state' @{section='summary'}).frame
    $text = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,
        [Windows.Automation.ControlType]::Text)
    $tick = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $text) | Where-Object {
        $_.Current.AutomationId -match '^timeline-tick-\d+$' -and !$_.Current.IsOffscreen -and
        $_.Current.BoundingRectangle.Width -gt 1 -and [int]$_.Current.Name -ne $before
    } | Select-Object -First 1
    if (!$tick) { throw 'No numbered tick on the native timeline ruler.' }
    $frame = [int]$tick.Current.Name
    $bounds = $tick.Current.BoundingRectangle
    $x = [int][Math]::Round($bounds.Left + 1)
    $y = [int][Math]::Round($bounds.Top + $bounds.Height / 2)
    [DesktopSmokePointer]::Click($mainHwnd, $x, $y)
    $null = Wait-For "native timeline seek to frame $frame" { (Read-Unity 'state' @{section='summary'}).frame -eq $frame }
    $null = Read-Unity 'transport' @{action='seek';frame=$before}
    [DesktopSmokePointer]::RightClick($mainHwnd, $x, $y)
    $menu = Wait-For 'WPF timeline ruler context menu' { Find-WpfContextMenu $true }
    $items = @(Read-WpfMenuItems $menu)
    $seek = $items | Where-Object { $_.Current.Name -in @("$frame F に移動", "Go to frame $frame") }
    if (!$seek -or !$seek.Current.IsEnabled) {
        throw "Native ruler menu missing seek for frame $frame. Items: $(($items | ForEach-Object { $_.Current.Name }) -join ', ')"
    }
    if ((Read-Unity 'state' @{section='summary'}).frame -ne $before) { throw 'Opening the ruler menu moved the playhead.' }
    Invoke-Control $seek
    $null = Wait-For 'native ruler menu to commit the clicked frame' {
        (Read-Unity 'state' @{section='summary'}).frame -eq $frame -and !(Find-WpfContextMenu $true)
    }
}

function Confirm-RenderedCamera {
    Add-Type -AssemblyName System.Drawing
    $null = Wait-For 'camera to render the floor grid' {
        $png = [Convert]::FromBase64String((Read-Unity 'preview' @{surface='camera';size=320}))
        $stream = [IO.MemoryStream]::new($png)
        $bitmap = [Drawing.Bitmap]::new($stream)
        try {
            [IO.File]::WriteAllBytes((Join-Path $resultsDir 'camera.png'), $png)
            for ($y = 4; $y -lt $bitmap.Height; $y += 7) {
                $left = $bitmap.GetPixel(1,$y)
                for ($x = 4; $x -lt $bitmap.Width; $x += 3) {
                    $sample = $bitmap.GetPixel($x,$y)
                    if ([Math]::Abs([int]$left.R-$sample.R) + [Math]::Abs([int]$left.G-$sample.G) +
                        [Math]::Abs([int]$left.B-$sample.B) -ge 36) { return $true }
                }
            }
            return $false
        }
        finally { $bitmap.Dispose(); $stream.Dispose() }
    }
    $maxSize = 800
    $workspace = [Convert]::FromBase64String((Read-Unity 'preview' @{surface='workspace';size=$maxSize}))
    $workspaceFile = Join-Path $resultsDir 'workspace.png'
    [IO.File]::WriteAllBytes($workspaceFile,$workspace)
    $hostImage = [Drawing.Bitmap]::new($workspaceFile)
    $reference = [Drawing.Bitmap]::new((Join-Path $resultsDir 'camera.png'))
    try {
        if ([Math]::Max($hostImage.Width,$hostImage.Height) -gt $maxSize) {
            throw "Workspace capture $($hostImage.Width)x$($hostImage.Height) exceeds $maxSize pixels."
        }
        $client = (Read-Unity 'ui' @{all_elements=$true;limit=1}).items[0].bounds
        $view = ((Read-Unity 'ui' @{query='viewport'}).items | Where-Object name -eq 'viewport').bounds
        function Patch-Luma($picture, $px, $py) {
            $sum = 0
            for ($dy=-2; $dy -le 2; $dy++) {
                for ($dx=-2; $dx -le 2; $dx++) {
                    $pixel = $picture.GetPixel(([int]$px + $dx),([int]$py + $dy))
                    $sum += ($pixel.R + 2*$pixel.G + $pixel.B) / 4
                }
            }
            $sum/25
        }
        $matching = 0.0
        $flipped = 0.0
        foreach ($x in @(0.50,0.61,0.72,0.79)) {
            foreach ($y in @(0.19,0.32,0.41)) {
                $cx = $x*($reference.Width-1)
                $cy = $y*($reference.Height-1)
                $wx = ($view[0]+$x*$view[2]-$client[0])*$hostImage.Width/$client[2]
                $wy = ($view[1]+$y*$view[3]-$client[1])*$hostImage.Height/$client[3]
                $wyFlip = ($view[1]+(1-$y)*$view[3]-$client[1])*$hostImage.Height/$client[3]
                $refDiff = (Patch-Luma $reference $cx $cy) - (Patch-Luma $reference $cx ($reference.Height-1-$cy))
                $observed = (Patch-Luma $hostImage $wx $wy) - (Patch-Luma $hostImage $wx $wyFlip)
                $matching += [Math]::Abs($observed-$refDiff)
                $flipped += [Math]::Abs($observed+$refDiff)
            }
        }
        if ($flipped -lt 8 -or $matching -ge $flipped * 0.8) {
            throw "Native viewport does not match camera orientation (upright error $matching, flipped $flipped). See $workspaceFile."
        }
    }
    finally { $hostImage.Dispose(); $reference.Dispose() }

}

function Read-Unity($tool, $parameters) {
    $tcp = [Net.Sockets.TcpClient]::new()
    try {
        $tcp.Connect('127.0.0.1', $instance.port)
        $tcp.ReceiveTimeout = 6000
        $stream = $tcp.GetStream()
        $writer = [IO.BinaryWriter]::new($stream)
        $reader = [IO.BinaryReader]::new($stream)
        $request = [Text.Encoding]::UTF8.GetBytes((@{tool=$tool; args=$parameters} | ConvertTo-Json -Compress))
        $writer.Write([Text.Encoding]::ASCII.GetBytes($instance.token))
        $writer.Write([int]$request.Length)
        $writer.Write($request)
        $reply = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($reader.ReadInt32())) | ConvertFrom-Json
        if ($reply.error) { throw $reply.error }
        $reply.result
    }
    finally { $tcp.Dispose() }
}

function Get-McpRegistration {
    $folders = (Join-Path $env:USERPROFILE '.avaavadance/Mcp'), (Join-Path $env:LOCALAPPDATA 'AvaAvaDance/Mcp')
    foreach ($folder in $folders) {
        $file = Get-ChildItem -LiteralPath $folder -Filter "$($process.Id)-*.json" -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $process.StartTime } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($file) { return Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json }
    }
}

function Read-HostedMcp($registration) {
    if (!$registration.hosted) { throw 'The application did not publish its MCP server.' }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $id = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes($registration.token))).Replace('-', '') }
    finally { $sha.Dispose() }
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "AvaAvaDance.Mcp.$id", [IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(1000)
        $writer = [IO.BinaryWriter]::new($pipe)
        $reader = [IO.BinaryReader]::new($pipe)
        $request = [Text.Encoding]::UTF8.GetBytes('{"name":"ava_state","arguments":{}}')
        $writer.Write([int]$request.Length)
        $writer.Write($request)
        $reply = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($reader.ReadInt32())) | ConvertFrom-Json
        if ($reply.isError) { throw $reply.content[0].text }
        $state = $reply.content[0].text | ConvertFrom-Json
        if ($null -eq $state.frame) { throw 'The app-owned MCP server did not return workspace state.' }
        $state
    }
    finally { $pipe.Dispose() }
}

function Confirm-FieldLifetime {
    $frameField = Find-Control $root 'current-frame'
    $frameField.SetFocus()
    $null = Read-Unity 'transport' @{action='seek';frame=29}
    $tab.SetFocus()
    $null = Wait-For 'external seek surviving focus loss' {
        (Read-Unity 'state' @{section='summary'}).frame -eq 29 -and
            $frameField.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq '29'
    }

    $before = (Read-Unity 'state' @{section='summary'}).document
    $frameField.SetFocus()
    $frameField.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('83')
    $null = Read-Unity 'command' @{id='core.New'}
    $discard = (Read-Unity 'ui' @{query='保存しない'}).items | Where-Object type -eq 'Button' | Select-Object -First 1
    if ($discard) { Invoke-Control (Wait-For 'discard test document' { Find-Control $root ([string]$discard.id) }) }
    $null = Wait-For 'new project to keep its own frame' {
        $state = Read-Unity 'state' @{section='summary'}
        $native = Find-Control $root 'current-frame'
        $state.document -gt $before -and $state.frame -eq 0 -and $native -and
            $native.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq '0'
    }

    $null = Read-Unity 'command' @{id='core.OutputSize'}
    $width = Wait-For 'native output width' { Find-Control $root 'output-width' }
    $width.SetFocus()
    $width.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('666')
    if (![DesktopSmokeInput]::PostMessage($mainHwnd,0x10,[IntPtr]::Zero,[IntPtr]::Zero)) {
        throw 'Could not send the close request while editing.'
    }
    $null = Wait-For 'pending width to commit before window close' {
        $logical = (Read-Unity 'ui' @{query='output-width'}).items | Where-Object name -eq 'output-width'
        $logical.value -eq 666
    }
    $cancel = (Read-Unity 'ui' @{query='キャンセル'}).items | Where-Object type -eq 'Button' | Select-Object -First 1
    Invoke-Control (Find-Control $root ([string]$cancel.id))
    $null = Wait-For 'output size to close' { !(Find-Control $root 'output-width') }
}

try {
    $deadline = [DateTime]::UtcNow.AddSeconds(50)
    $field = $null
    $mainHwnd = [IntPtr]::Zero
    $incompletePaints = 0
    $capturedSplash = $false
    $capturedNative = $false
    $firstDrawing = $null
    $lastDrawing = $null
    while (!$field -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 50
        $process.Refresh()
        if ($process.HasExited) { throw "Desktop startup exited ($($process.ExitCode)). See $log" }
        $mainHwnd = Find-MainWindow
        if ($mainHwnd -eq [IntPtr]::Zero) { continue }
        $renderer = [DesktopSplashCapture]::Renderer($mainHwnd)
        if (!$capturedNative) {
            $probe = $renderer
            if ($probe -eq [IntPtr]::Zero) { $probe = [DesktopSplashCapture]::PrivateRenderer($process.Id) }
            if ($probe -ne [IntPtr]::Zero -and [DesktopSplashCapture]::PlayerState($probe) -eq 1) {
                $lastDrawing = [DateTime]::UtcNow
                if (!$firstDrawing) { $firstDrawing = $lastDrawing }
                if ($renderer -ne [IntPtr]::Zero) {
                    $capturedNative = [DesktopSplashCapture]::SaveNative($renderer,(Join-Path $resultsDir 'startup-unity-player.png'))
                }
            }
        }
        $root = [Windows.Automation.AutomationElement]::FromHandle($mainHwnd)
        if (!$capturedSplash) {
            $splash = Find-Control $root 'StartupSplash'
            if ($splash -and !$splash.Current.IsOffscreen) {
                try {
                    $capturedSplash = Save-StartupArtwork $mainHwnd $splash (Join-Path $resultsDir 'startup-splash.png')
                    if (!$capturedSplash -and (Find-Control $root 'StartupSplash')) { $incompletePaints++ }
                }
                catch [Windows.Automation.ElementNotAvailableException] { }
            }
        }
        $field = Find-Control $root 'current-frame'
        if ($field -and (Find-Control $root 'StartupSplash')) { $field = $null }
    }
    if (!$field) { throw "WPF frame field did not appear. See $log" }
    if (Find-Control $root 'StartupSplash') { throw 'Startup artwork still covers the usable workspace.' }
    if ($incompletePaints -gt 1 -and !$capturedSplash) { throw 'The WPF startup icon did not paint.' }
    if (!$capturedNative -and $firstDrawing -and ($lastDrawing-$firstDrawing).TotalMilliseconds -ge 250) {
        throw 'The live Unity splash was drawing but no visible Player artwork was captured.'
    }
    $renderer = [DesktopSplashCapture]::PrivateRenderer($process.Id)
    if ($renderer -eq [IntPtr]::Zero -or [DesktopSmokeInput]::IsWindowVisible($renderer) -or
        [DesktopSplashCapture]::Renderer($mainHwnd) -ne [IntPtr]::Zero -or
        ([DesktopSplashCapture]::PlayerState($renderer) -band 2) -eq 0) {
        throw 'The completed Unity Player splash was not parked under the private engine window.'
    }
    Write-Output "Startup capture: WPF icon=$capturedSplash, native Unity splash=$capturedNative"
    if ($StartupOnly) {
        if (![DesktopSmokeInput]::PostMessage($mainHwnd,0x10,[IntPtr]::Zero,[IntPtr]::Zero) -or !$process.WaitForExit(20000) -or $process.ExitCode -ne 0) {
            throw 'Desktop shutdown did not complete.'
        }
        Confirm-FailedStartup
        Write-Output 'PASS WPF startup: native Player retirement, workspace handoff, error replacement and close'
        return
    }
    $names = @($process.Modules | ForEach-Object ModuleName)
    if ('UnityPlayer.dll' -notin $names -or 'wpfgfx_cor3.dll' -notin $names) {
        throw 'The desktop process must contain WPF and the Unity runtime.'
    }
    $instance = Wait-For 'MCP registration on ordinary app startup' { Get-McpRegistration }
    if ((Read-HostedMcp $instance).frame -ne (Read-Unity 'state' @{section='summary'}).frame) {
        throw 'MCP state did not match the running desktop.'
    }
    Confirm-OpenDialogCancel
    Confirm-SettingsMenus
    $tab = Find-Control $root 'dock-tab-scene'
    $viewport = Find-Control $root 'viewport'
    if (!$tab -or !$viewport) { throw 'Native inspector or viewport is missing.' }
    $v = $viewport.Current.BoundingRectangle
    $f = $field.Current.BoundingRectangle
    $d = $tab.Current.BoundingRectangle
    if ($v.Width -lt 100 -or $v.Height -lt 80 -or $d.Left -lt $v.Right-2 -or $f.Top -lt $v.Bottom-2) {
        throw "Unexpected viewport, transport, or dock layout: $v / $f / $d"
    }
    $field.SetFocus()
    $field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('37')
    $tab.SetFocus()
    $tab.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $state = Read-Unity 'state' @{section='summary'}
        if ($state.frame -eq 37) { break }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($state.frame -ne 37) { throw "Native field edit did not reach the timeline. Frame = $($state.frame)" }
    $null = Wait-For 'native inspector to open the Scene / Render page' {
        (Read-Unity 'ui' @{query='tab-scene'}).items | Where-Object name -eq 'tab-scene'
    }
    $aux = Open-OperationPanel
    $auxField = Find-Control $aux 'float-frame'
    $auxField.SetFocus()
    $auxField.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('42')
    $nav = (Read-Unity 'ui' @{query='frame-tools'}).items | Where-Object window -eq 'operations' | Select-Object -First 1
    $moveName = '移動'
    $move = (Read-Unity 'ui' @{query=$moveName;limit=200}).items | Where-Object { $_.window -eq 'operations' -and $_.parent -eq $nav.id -and $_.label -eq $moveName }
    if (!$move) { throw 'Native operation window frame navigation is missing.' }
    $moveButton = Find-Control $aux ([string]$move.id)
    $moveButton.SetFocus()
    Invoke-Control $moveButton
    $null = Wait-For 'native floating panel frame edit' { (Read-Unity 'state' @{section='summary'}).frame -eq 42 }
    $firstId = ((Read-Unity 'ui' @{query='float-frame'}).items | Where-Object window -eq 'operations').id
    $box = [DesktopSmokeInput]::MovePanel([IntPtr]$aux.Current.NativeWindowHandle)
    Close-OperationPanel $aux
    $panelFile = Join-Path $resultsDir 'settings/Windows/window-操作パネル.txt'
    $saved = [IO.File]::ReadAllLines($panelFile)
    if ($saved.Count -ne 4 -or ($saved -join ',') -ne ($box -join ',')) {
        throw "Saved operation panel bounds differ from the classic four-line format. Expected $box, got $saved."
    }
    $aux = Open-OperationPanel
    $restored = [DesktopSmokeInput]::PanelBounds([IntPtr]$aux.Current.NativeWindowHandle)
    if (($restored -join ',') -ne ($box -join ',')) { throw "Panel geometry after reopen was $restored. Expected $box." }
    $nextId = ((Read-Unity 'ui' @{query='float-frame'}).items | Where-Object window -eq 'operations').id
    if (!$nextId -or $firstId -eq $nextId) { throw 'Reopened native panel reused stale control identities.' }
    Close-OperationPanel $aux
    Confirm-ContextMenuDismissal
    Click-TimelineTick
    Confirm-DetachedPreviewMenu
    Confirm-EffectWindows
    Confirm-LyricWindow
    Confirm-RenderedCamera
    Confirm-ViewportRightDrags
    Confirm-FieldLifetime
    if (![DesktopSmokeInput]::PostMessage($mainHwnd,0x10,[IntPtr]::Zero,[IntPtr]::Zero) -or !$process.WaitForExit(20000) -or $process.ExitCode -ne 0) {
        throw 'Desktop shutdown did not complete.'
    }
    $settings = Join-Path $resultsDir 'settings/Windows/MainWindow.json'
    if (!(Test-Path -LiteralPath $settings)) { throw 'Desktop shutdown did not save window placement.' }
    Confirm-FailedStartup
    Write-Output 'PASS WPF: in-process Unity, layout, pointer seek, native context menus, file chooser cancellation, fields, inspector, menus, floating windows, extension controls, viewport orientation and shutdown'
}
finally {
    if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    $process.Dispose()
}
