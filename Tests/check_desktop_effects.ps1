function Confirm-EffectWindows {
    function Find-EffectWindow($caption, $control) {
        $hwnd = [IntPtr]::Zero
        while ($true) {
            $hwnd = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$hwnd,[System.Management.Automation.Language.NullString]::Value,$caption)
            if ($hwnd -eq [IntPtr]::Zero) { return }
            [uint32]$ownerPid = 0
            $null = [DesktopSmokeInput]::GetWindowThreadProcessId($hwnd,[ref]$ownerPid)
            if ($ownerPid -ne $process.Id -or ![DesktopSmokeInput]::IsWindowVisible($hwnd)) { continue }
            $window = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
            if (Find-Control $window $control) { return $window }
        }
    }
    $assignTitle = 'AvaAvaEffect - エフェクトファイル割り当て'
    $logTitle = 'AvaAvaEffect ログ'
    $null = Read-Unity 'command' @{id='ava.mme.assign'}
    $assign = Wait-For 'WPF effect assignment' { Find-EffectWindow $assignTitle 'effect-1002' }
    $row = Wait-For 'default material visibility' { Find-Control $assign 'effect-2001' }
    $check = $row.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    $before = $check.Current.ToggleState
    $check.Toggle()
    $null = Wait-For 'visibility applied to the effect assignment' {
        $updated = Find-Control $assign 'effect-2001'
        $apply = Find-Control $assign 'effect-1005'
        $updated -and $apply.Current.IsEnabled -and
            $updated.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne $before
    }
    $null = Read-Unity 'command' @{id='ava.mme.log'}
    $logWindow = Wait-For 'WPF effect log while assignment remains open' { Find-EffectWindow $logTitle 'effect-log' }
    Invoke-Control (Find-Control $assign 'effect-2')
    $null = Wait-For 'WPF assignment close with log alive' { !(Find-EffectWindow $assignTitle 'effect-1002') }
    if (!(Find-Control $logWindow 'effect-log')) { throw 'Closing the assignment editor lost the open log.' }
    if (![DesktopSmokeInput]::PostMessage([IntPtr]$logWindow.Current.NativeWindowHandle,0x10,[IntPtr]::Zero,[IntPtr]::Zero)) {
        throw 'Could not request effect log close.'
    }
    $null = Wait-For 'WPF log close' { !(Find-EffectWindow $logTitle 'effect-log') }
    $null = Read-Unity 'command' @{id='ava.mme.assign'}
    $reopened = Wait-For 'reopen effect assignment after both windows closed' { Find-EffectWindow $assignTitle 'effect-2' }
    $restored = Find-Control $reopened 'effect-2001'
    if ($restored.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne $before) {
        throw 'Cancelling the assignment did not restore material visibility.'
    }
    Invoke-Control (Find-Control $reopened 'effect-2')
    $null = Wait-For 'reopened assignment close' { !(Find-EffectWindow $assignTitle 'effect-1002') }
    $null = Wait-For 'editor responsive after closing both extension windows' {
        (Find-Control $root 'current-frame') -and $null -ne (Read-Unity 'state' @{section='summary'}).frame
    }
}
