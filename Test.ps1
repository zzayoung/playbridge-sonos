$ErrorActionPreference='Stop'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@("/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\System.Xaml.dll")
$csc=Join-Path $fx 'csc.exe'
Push-Location $PSScriptRoot
try {
    $env:PLAYBRIDGE_TEST_LANG='zh-CN'
    foreach($test in @('Native','Volume')){
        & $csc /nologo "/out:$($test)Check.exe" "/main:$($test)Check" /codepage:65001 /resource:Main.xaml,Main.xaml @refs /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "$($test)Check.cs" Program.cs WindowsAudio.cs WireAudio.cs Relay.cs Speaker.cs Checks.cs Firewall.cs Library.cs Player.cs Cloud.cs Online.cs /r:System.Web.Extensions.dll /resource:controller/strings.js,strings.js Lang.cs /r:System.Security.dll
        if($LASTEXITCODE){throw "Build failed for $test"}
        python "$($test.ToLower())_check.py"
        if($LASTEXITCODE){throw "Test failed for $test"}
    }
}finally{Remove-Item Env:PLAYBRIDGE_TEST_LANG -ErrorAction SilentlyContinue;Pop-Location}
