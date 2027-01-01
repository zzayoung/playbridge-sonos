$ErrorActionPreference='Stop'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@("/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\System.Xaml.dll")
$csc=Join-Path $fx 'csc.exe'
Push-Location $PSScriptRoot
try {
    foreach($test in @('Native','Volume')){
        & $csc /nologo "/out:$($test)Check.exe" "/main:$($test)Check" /codepage:65001 /resource:Main.xaml,Main.xaml @refs /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "$($test)Check.cs" Program.cs WindowsAudio.cs WireAudio.cs Relay.cs Speaker.cs Checks.cs Firewall.cs Library.cs Player.cs
        if($LASTEXITCODE){throw "Build failed for $test"}
        python "$($test.ToLower())_check.py"
        if($LASTEXITCODE){throw "Test failed for $test"}
    }
}finally{Pop-Location}
