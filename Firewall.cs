using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;

namespace PlayBridge {
static class Firewall {
    const string RuleName="PlayBridge - Sonos (TCP 51965)";
    static readonly string exe=Assembly.GetExecutingAssembly().Location;
    public static string Status(IPAddress ip) {
        try {
            dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            bool matched=false;
            foreach(dynamic rule in policy.Rules) {
                if(!string.Equals((string)rule.ApplicationName,exe,StringComparison.OrdinalIgnoreCase)
                    || !rule.Enabled || rule.Direction!=1 || rule.Protocol!=6)continue;
                if(rule.Action==0)return Lang.T("Windows 已阻止音箱回连。点「连接授权」只允许这台音箱访问。");
                string remote=rule.RemoteAddresses;
                string host=ip.ToString();
                if((remote==host || remote==host+"-"+host || remote==host+"/255.255.255.255" || remote==host+"/32")
                    && (string)rule.LocalPorts==Relay.Port.ToString())matched=true;
            }
            if(matched)return null;
        } catch(Exception) {}
        return Lang.T("首次使用请点「连接授权」，只允许所选音箱访问本程序。");
    }

    // Run only on an explicit user request. Match this binary and its automatic TCP
    // rule. If Windows has also granted unrestricted UDP, narrow it to Sonos SSDP.
    public static bool Grant(IPAddress ip) {
        if(!Speaker.Home(ip))throw new Exception(Lang.T("请重新搜索局域网音箱。"));
        string command=@"$ErrorActionPreference='Stop'
$exe='"+exe.Replace("'","''")+@"'
$name='"+RuleName+@"'
$params=@{Program=$exe;Protocol='TCP';LocalPort="+Relay.Port+@";Direction='Inbound';RemoteAddress='"+ip+@"';Profile=@('Private','Public');Action='Allow';Enabled='True';EdgeTraversalPolicy='Block'}
$all=@(Get-NetFirewallApplicationFilter -Program $exe -ErrorAction SilentlyContinue | Get-NetFirewallRule | Where-Object { $_.Direction -eq 'Inbound' })
$rules=@($all | Where-Object { $_.Name.StartsWith('TCP Query User{') -or $_.DisplayName -eq $name })
if($rules.Count -eq 0) {New-NetFirewallRule -DisplayName $name @params | Out-Null}
else {foreach($r in $rules) {Set-NetFirewallRule -Name $r.Name -NewDisplayName $name @params}}
foreach($r in ($all | Where-Object { $_.Name.StartsWith('UDP Query User{') -and $_.Action -eq 'Allow' })){ Set-NetFirewallRule -InputObject $r -NewDisplayName 'PlayBridge - Sonos (SSDP)' -EdgeTraversalPolicy Block -RemoteAddress '"+ip+@"' -Protocol UDP -RemotePort 1900 }
";
        string shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        var psi=new ProcessStartInfo(shell,"-NoProfile -NonInteractive -Command \""+command+"\""){
            UseShellExecute=true, Verb="runas", WindowStyle=ProcessWindowStyle.Hidden
        };
        using(var child=Process.Start(psi)){child.WaitForExit();return child.ExitCode==0;}
    }
}
}
