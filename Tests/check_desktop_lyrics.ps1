function Confirm-LyricWindow {
    $caption = -join ([char[]](0x30EA,0x30EA,0x30C3,0x30AF,0x30D3,0x30C7,0x30AA))
    function Find-Lyrics {
        $hwnd = [IntPtr]::Zero
        while ($true) {
            $hwnd = [DesktopSmokeInput]::FindWindowEx([IntPtr]::Zero,$hwnd,[System.Management.Automation.Language.NullString]::Value,$caption)
            if ($hwnd -eq [IntPtr]::Zero) { return }
            [uint32]$ownerPid = 0
            $null = [DesktopSmokeInput]::GetWindowThreadProcessId($hwnd,[ref]$ownerPid)
            if ($ownerPid -eq $process.Id -and [DesktopSmokeInput]::IsWindowVisible($hwnd)) {
                return [Windows.Automation.AutomationElement]::FromHandle($hwnd)
            }
        }
    }
    $null = Read-Unity 'command' @{id='ava.lyric-video.edit'}
    $lyrics = Wait-For 'native lyric window' { Find-Lyrics }
    $words = Wait-For 'native multiline lyric field' { Find-Control $lyrics 'lyric-31' }
    $value = ([string][char]0x5149) + "`n" + [char]0x7A7A
    $words.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($value)
    $put = Find-Control $lyrics 'lyric-1'
    Invoke-Control $put
    $undo = Wait-For 'registered lyric key' {
        $button = Find-Control $lyrics 'lyric-13'
        if ($button -and $button.Current.IsEnabled) { $button }
    }
    $stored = (Find-Control $lyrics 'lyric-31').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($stored.Replace("`r`n","`n").Replace("`r","`n") -ne $value) { throw 'Multiline lyrics changed during registration.' }
    Invoke-Control $undo
    $null = Wait-For 'shared lyric undo' {
        $button = Find-Control $lyrics 'lyric-14'
        $button -and $button.Current.IsEnabled
    }
    if (![DesktopSmokeInput]::PostMessage([IntPtr]$lyrics.Current.NativeWindowHandle, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)) {
        throw 'Could not request native lyric window close.'
    }
    $null = Wait-For 'native lyric close' { !(Find-Lyrics) }
}
