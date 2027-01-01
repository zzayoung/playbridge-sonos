param([switch]$Preview,[switch]$Bench,[string]$Destination)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
Push-Location $PSScriptRoot
try {
    if (-not $Destination) { $Destination = if ($Preview) {'Preview.exe'} else {'PlayBridge.exe'} }
    $flags = @('/nologo','/codepage:65001','/target:winexe','/platform:x64','/optimize+','/resource:Main.xaml,Main.xaml',"/out:$Destination")
    if ($Preview) { $flags += '/define:PREVIEW' }
    if ($Bench) { $flags += '/define:BENCH' }
    if (Test-Path 'PlayBridge.ico') { $flags += '/win32icon:PlayBridge.ico' }
    & "$fx\csc.exe" @flags "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\System.Xaml.dll" /r:Microsoft.CSharp.dll /r:System.Security.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Program.cs WindowsAudio.cs WireAudio.cs Relay.cs Speaker.cs Checks.cs Firewall.cs Library.cs Player.cs Cloud.cs Online.cs /r:System.Web.Extensions.dll /resource:controller/strings.js,strings.js Lang.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
} finally { Pop-Location }
