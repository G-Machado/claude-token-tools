' Runs wrap_watch.ps1 with no console flash (same pattern as ~/.claude/token-keeper.vbs).
Dim sh, fso, here, args, i
Set sh  = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
here = fso.GetParentFolderName(WScript.ScriptFullName)
args = ""
For i = 0 To WScript.Arguments.Count - 1
  args = args & " " & WScript.Arguments(i)
Next
sh.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & here & "\wrap_watch.ps1""" & args, 0, False
