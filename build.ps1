# Builds LangFix.exe with the C# compiler that ships with Windows, after running the tests.
$ErrorActionPreference = 'Stop'
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
Set-Location $PSScriptRoot
$common = '/nologo', '/codepage:65001', '/platform:x64', '/optimize+'
& "$fx\csc.exe" @common /out:Tests.exe src\Converter.cs src\Native.cs src\Tests.cs
if ($LASTEXITCODE) { exit 1 }
.\Tests.exe
if ($LASTEXITCODE) { exit 1 }
Remove-Item Tests.exe
& "$fx\csc.exe" @common /target:winexe /out:LangFix.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" "/r:$fx\WPF\WindowsBase.dll" src\Converter.cs src\Native.cs src\Program.cs
exit $LASTEXITCODE
