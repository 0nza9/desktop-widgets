# Builds PhotoFrame.exe with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
Set-Location $PSScriptRoot
Get-Process PhotoFrame -ErrorAction SilentlyContinue | Stop-Process -Force
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /out:PhotoFrame.exe /win32manifest:app.manifest `
    /r:"$wpf\PresentationFramework.dll" /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.dll /r:System.Core.dll `
    /r:System.Security.dll /r:"$fw\System.Runtime.dll" `
    /r:"$env:WINDIR\System32\WinMetadata\Windows.Security.winmd" /r:"$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd" `
    (Get-ChildItem src\*.cs | ForEach-Object FullName)
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $PSScriptRoot\PhotoFrame.exe"
