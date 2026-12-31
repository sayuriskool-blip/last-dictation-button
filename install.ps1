# Starts the button now and at every sign-in, and shows its icon on the taskbar. For this Windows user only.
$exe = Join-Path $PSScriptRoot 'LastDictation.exe'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Startup')) 'Last dictation.lnk'))
$link.TargetPath = $exe
$link.WorkingDirectory = $PSScriptRoot
$link.Save()
Start-Process $exe
# Windows makes this icon's own entry shortly after its first start.
foreach ($try in 1..20) {
    Start-Sleep -Milliseconds 500
    $entry = Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' | Where-Object { $_.GetValue('ExecutablePath') -eq $exe }
    if ($entry) { $entry | ForEach-Object { Set-ItemProperty $_.PSPath IsPromoted 1 -Type DWord }; 'Installed. The icon is on the taskbar.'; exit }
}
'Installed. Drag the icon from the hidden icons to the taskbar yourself.'
