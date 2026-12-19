' run-hidden.vbs - start a PowerShell script without any console window.
'
' Usage:
'   wscript.exe run-hidden.vbs <full-path-to-script.ps1> [--ps <powershell options>] [script args]
'
'   --ps   the following options belong to powershell.exe, not to the script.
'          Example: --ps -STA
'
' Why this is needed: powershell.exe is a console application. When Windows
' starts it from the Task Scheduler or from a shortcut, a console window is
' created and the user sees it (or it flashes and disappears).
'
' wscript.exe is a GUI application, so Windows never gives it a console.
' It starts PowerShell with window style 0 (hidden), which means the console
' is created already hidden - there is no window and no flash.
'
' ASCII-only on purpose.

Option Explicit

Dim shell, fso, scriptPath, psExe, cmd, psOpts, scriptArgs, i, arg

If WScript.Arguments.Count < 1 Then
    WScript.Echo "Usage: wscript.exe run-hidden.vbs <script.ps1> [--ps <options>] [args]"
    WScript.Quit 1
End If

scriptPath = WScript.Arguments(0)

Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")

If Not fso.FileExists(scriptPath) Then
    WScript.Echo "Script not found: " & scriptPath
    WScript.Quit 2
End If

' split the arguments: "--ps" introduces the options of powershell.exe,
' everything else is passed to the script itself
psOpts = ""
scriptArgs = ""
i = 1
Do While i < WScript.Arguments.Count
    arg = WScript.Arguments(i)
    If arg = "--ps" Then
        i = i + 1
        Do While i < WScript.Arguments.Count
            If WScript.Arguments(i) = "--" Then
                i = i + 1
                Exit Do
            End If
            psOpts = psOpts & " " & WScript.Arguments(i)
            i = i + 1
        Loop
    Else
        ' The arguments of the script are put in quotes again, otherwise a
        ' path with spaces would be cut into pieces by powershell.exe.
        ' Quotes that are already there (from Start-Process) are removed
        ' first, so that the argument does not end up doubly quoted.
        If Len(arg) >= 2 Then
            If Left(arg, 1) = Chr(34) And Right(arg, 1) = Chr(34) Then
                arg = Mid(arg, 2, Len(arg) - 2)
            End If
        End If
        scriptArgs = scriptArgs & " " & Chr(34) & arg & Chr(34)
        i = i + 1
    End If
Loop

psExe = shell.ExpandEnvironmentStrings("%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe")

cmd = """" & psExe & """ -NoProfile -ExecutionPolicy Bypass" & psOpts & _
    " -WindowStyle Hidden -File """ & scriptPath & """" & scriptArgs

' window style 0 = hidden
' The call waits for PowerShell and returns its exit code, so the Task
' Scheduler keeps control over the process: it can restart it when it fails
' and reports the correct result.
Dim rc
rc = shell.Run(cmd, 0, True)
WScript.Quit rc
