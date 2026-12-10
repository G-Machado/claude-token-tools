' Starts adb-wifi.ps1 (the auto Wi-Fi adb watcher) with no console window.
' Registered at logon by adb-wifi-install.ps1; the watcher keeps itself to one instance.
Dim sh, fso, here
Set sh  = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
here = fso.GetParentFolderName(WScript.ScriptFullName)
sh.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & here & "\adb-wifi.ps1""", 0, False
