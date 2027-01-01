using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using System.Security;
using System.Windows;
using System.Windows.Markup;
namespace PlayBridge {
static class Lang {
    internal static readonly string[] Codes={"zh-CN","zh-TW","en","ja","ko","de","fr","es","pt-BR"};
    internal static readonly string[] Names={"简体中文","繁體中文","English","日本語","한국어","Deutsch","Français","Español","Português (BR)"};
    static readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PlayBridge","language.txt");
    static readonly Dictionary<string,string[]> catalog;
    static int index;
    static Lang(){
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("strings.js"))){
            var src=r.ReadToEnd();
            catalog=new JavaScriptSerializer().Deserialize<Dictionary<string,string[]>>(src.Substring(src.IndexOf('{')).TrimEnd('\n','\r',';'));
        }
        var code=CultureInfo.CurrentUICulture.Name;
        try{if(File.Exists(file))code=File.ReadAllText(file).Trim();}catch(IOException){}catch(UnauthorizedAccessException){}
        var check=Environment.GetEnvironmentVariable("PLAYBRIDGE_TEST_LANG");
        if(!String.IsNullOrWhiteSpace(check))code=check;
        index=code.StartsWith("zh")?(code.Contains("TW") || code.Contains("HK") || code.Contains("MO") || code.Contains("Hant")?1:0):
            Array.FindIndex(Codes,x=>x.Split('-')[0]==code.Split('-')[0]);
        if(index<0)index=2;
    }
    internal static int Index {get{return index;}}
    internal static void Choose(int next){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file,Codes[next]);index=next;
    }
    internal static string T(string value){
        string[] row;
        return index>0 && catalog.TryGetValue(value,out row)?row[index-1]:value;
    }
    internal static Window Layout(Stream input){
        var doc=XDocument.Load(input);
        foreach(var el in doc.Descendants())foreach(var a in el.Attributes()){
            var n=a.Name.LocalName;
            if(n=="Text" || n=="Content" || n=="ToolTip" || n=="AutomationProperties.Name")a.Value=T(a.Value);
        }
        return (Window)XamlReader.Parse(doc.ToString(SaveOptions.DisableFormatting));
    }
}
}
