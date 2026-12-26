// Test-only process. ProfileChecks.py supplies only pinned application files
// and a newly created synthetic data folder. Neither WinExe is launched.
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

class ProfileChecks {
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static Assembly app;
    static string folder;
    static readonly Uri link=new Uri("https://example.invalid/read/one");
    static readonly string[] ids={"gpt-5.4-mini","deepseek-chat","fixture/text-1"};
    static readonly string[] order={"user","pharma","base","quick","cross","medicine","life","wiki","extra"};
    static Type App(string name) {return app.GetType("QuickGloss."+name,true);}
    static object New(string name,params object[] values) {
        return Activator.CreateInstance(App(name),Flags & ~BindingFlags.Static,null,values,null);
    }
    static object Call(object obj,string method,params object[] args) {
        var type=obj as Type??obj.GetType();
        return type.InvokeMember(method,Flags|BindingFlags.InvokeMethod,null,obj is Type?null:obj,args);
    }
    static object Member(object obj,string name) {
        var type=obj as Type??obj.GetType();
        return type.InvokeMember(name,Flags|BindingFlags.GetProperty|BindingFlags.GetField,null,obj is Type?null:obj,null);
    }
    static void Set(object obj,string name,object value) {
        var type=obj as Type??obj.GetType();
        type.GetField(name,Flags).SetValue(obj is Type?null:obj,value);
    }
    static IList ListOf(object value) {
        var list=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(value.GetType()));
        list.Add(value);
        return list;
    }
    static void Require(bool ok,string field) {
        if(!ok) throw new InvalidDataException(field);
    }
    static object Credential(int index) {
        return new {Service=index,BaseUrl=index==2?"https://example.invalid/v1":"",Model=ids[index],Key=Token(index)};
    }
    // Dummy values are generated only in memory and must never enter logs.
    static string Token(int n) {return (n==0?"sk-":"demo-")+new string((char)('A'+n),22);}
    static object Fixture(int tier,int service,int style) {
        var serializer=new JavaScriptSerializer();
        var data=new {Service=service,Key=Token(service),Model=ids[service],BaseUrl=service==2?"https://example.invalid/v1":"",
            Others=Enumerable.Range(0,3).Where(n=>n!=service).Select(Credential).ToArray(),Direction=(service+tier)%3,
            DefaultMode=style, CopyFallback=style==1,Local=new {
                Tier=tier,Order=order,Disabled=new[]{"wiki","life"},Private=tier==2,Capacity=368,SelectionCacheMinutes=47,
                Phonetic=style==0,General=style==1,Voice=style==2,GeneralFirst=service==1,AutoStart=tier==0,Shortcut="Ctrl+Shift+G"
            }};
        return Call(App("Options"),"Decode",serializer.Serialize(data));
    }
    static void AssertSettings(object options,int tier,int service,int style) {
        var cfg=Member(options,"Local");
        Require(Convert.ToInt32(Member(cfg,"Tier"))==tier && (bool)Member(options,"Cloud")==(tier==3),"tier");
        Require((int)Member(options,"Direction")==(service+initialTier)%3 &&
                Convert.ToInt32(Member(options,"Service"))==service && Convert.ToInt32(Member(options,"DefaultMode"))==style &&
                (bool)Member(options,"CopyFallback")==(style==1),"translation choices");
        Require((bool)Member(cfg,"Phonetic")==(style==0) && (bool)Member(cfg,"General")==(style==1) &&
                (bool)Member(cfg,"Voice")==(style==2) && (bool)Member(cfg,"GeneralFirst")==(service==1),"word switches");
        Require(((string[])Member(cfg,"Order")).SequenceEqual(order) &&
                ((string[])Member(cfg,"Disabled")).SequenceEqual(new[]{"wiki","life"}),"dictionary choices");
        Require((int)Member(cfg,"Capacity")==368 && (int)Member(cfg,"SelectionCacheMinutes")==47 &&
                (bool)Member(cfg,"Private")==(initialTier==2) && (bool)Member(cfg,"AutoStart")==(initialTier==0) &&
                (string)Member(cfg,"Shortcut")=="Ctrl+Shift+G","general preferences");
        for(int n=0;n<3;n++) {
            object profile=Call(options,"For",Enum.ToObject(App("Provider"),n));
            Require((string)Member(profile,"Key")==Token(n) && (string)Member(profile,"Model")==ids[n] &&
                    (n!=2 || (string)Member(profile,"Root")=="https://example.invalid/v1"),"provider separation");
        }
    }
    static int initialTier;
    static void TestProfiles(string phase) {
        for(int t=0;t<4;t++) {
            initialTier=t;
            for(int provider=0;provider<3;provider++) for(int style=0;style<3;style++) {
                string file=Path.Combine(folder,"item-"+t+provider+style+".dat");
                if(phase=="write")Call(Fixture(t,provider,style),"Save",file);
                string encrypted=Encoding.ASCII.GetString(File.ReadAllBytes(file));
                Require(Enumerable.Range(0,3).All(n=>!encrypted.Contains(Token(n))),"plain text in file");
                // Use the same first-read path as OnStartup in the shipping
                // executable. Re-read on both sides after changing the new
                // profile, including a 1.x fine-tier setting unknown to v2.
                var options=Call(App("Options"),"Read",file);
                AssertSettings(options,phase=="upgrade" && t==2?1:t,provider,style);
                string sandbox=Path.Combine(folder,"用户 "+t+provider+style);
                string prior=Path.Combine(sandbox,"preferences.dat");
                string next=Path.Combine(sandbox,"preferences-v2.dat");
                if(phase=="write") {
                    Directory.CreateDirectory(sandbox);
                    File.Copy(file,prior);
                }
                if(phase=="upgrade") {
                    Require(!File.Exists(next),"fresh v2 destination");
                    options=Call(App("Options"),"FirstRead",next);
                    AssertSettings(options,t==2?1:t,provider,style);
                    Require(File.ReadAllBytes(prior).SequenceEqual(File.ReadAllBytes(next)),"preserve original encrypted copy");
                    Require(t==3 || (string)Member(Member(options,"Local"),"Active")==(t==0?"mozilla":"hy3"),
                            "legacy offline mode cannot become cloud");
                    Call(options,"Save",next);
                    AssertSettings(Call(App("Options"),"FirstRead",next),t==2?1:t,provider,style);
                    Set(options,"CopyFallback",style!=1);
                    Call(options,"Save",next);
                    var v2=Call(App("Options"),"FirstRead",next);
                    Require((bool)Member(v2,"CopyFallback")==(style!=1),"do not reimport over changed v2");
                    Require(!(bool)Member(Member(v2,"Local"),"AllowFastDocuments"),"safe document default");
                }
                if(phase=="rollback") AssertSettings(Call(App("Options"),"Read",prior),t,provider,style);
                Require(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(prior)),"untouched original settings");
            }
            Console.WriteLine("PASS "+phase+" tier "+t+" across three providers and three styles");
        }
    }
    static void TestData(string phase) {
        var terms=App("Lexicon");
        var db=New("FavoriteStore",Path.Combine(folder,"Saved"));
        const string source="A quiet street.",answer="一条宁静的街道。";
        if(phase=="write") {
            var values=new[]{new[]{"affinity","自定义亲和性"},new[]{"example term","示例词条"}};
            Call(terms,"Change",(object)values,true);
            Call(terms,"Star","quiet street","宁静的街道");
            var row=New("Passage",1,source,false);
            Call(row,"Set",answer,true,null);
            var mark=New("TextMark");
            Call(mark,"Put",false,2,5);
            Call(mark,"Put",true,2,2);
            Set(mark,"Manual",true);
            Set(row,"Marks",ListOf(mark));
            var book=New("Reading","保留的文章",ListOf(row));
            Set(book,"ArticleUrl",link);
            var entry=Call(App("Favorite"),"Suggest",book);
            Set(entry,"Folder","双语阅读");
            Set(entry,"Keywords","安静 街道");
            Call(db,"Write",entry,book);
        }
        var entries=(List<string[]>)Call(terms,"Entries");
        var stars=(List<string[]>)Call(terms,"Stars");
        Require(entries.Count==2 && entries.Any(a=>a[0]=="affinity" && a[1]=="自定义亲和性") &&
                entries.Any(a=>a[0]=="example term" && a[1]=="示例词条"),"personal terminology");
        Require(stars.Count==1 && stars[0][0]=="quiet street" && stars[0][1]=="宁静的街道","starred word");
        Call(terms,"Close");
        Console.WriteLine("PASS "+phase+" personal dictionary and saved word");
        var opened=Call(db,"Read",link);
        var loaded=Member(opened,"Bookmark");
        var item=((IEnumerable)Member(opened,"AllRows")).Cast<object>().Single();
        Require((string)Member(loaded,"Folder")=="双语阅读" && (string)Member(loaded,"Keywords")=="安静 街道" &&
                (string)Member(item,"Source")==source && (string)Member(item,"Output")==answer,"saved article");
        var highlight=((IList)Member(item,"Marks"))[0];
        Require((int)Member(highlight,"Left")==2 && (int)Member(highlight,"LeftLength")==5 &&
                (int)Member(highlight,"Right")==2 && (int)Member(highlight,"RightLength")==2 &&
                (bool)Member(highlight,"Manual"),"manual highlight");
        if(phase=="upgrade") Call(db,"Write",loaded,opened);
        Console.WriteLine("PASS "+phase+" article, folder, keywords, translation and aligned highlights");
    }
        // Exercise both serialized forms with the actual assemblies. No user
        // credentials or account store are read, even for the subscription row.
        static void BetaSettings(string phase,bool revision2) {
            const string account="000000000000000000000000000000a1";
            var json=new JavaScriptSerializer();
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"beta");
            var home=App("Options");
            foreach(int tier in new[]{0,1,3}) for(int kind=0;kind<4;kind++) {
                string dir=Path.Combine(root,tier+"-"+kind);
                Directory.CreateDirectory(dir);
                string next=Path.Combine(dir,"preferences-v2.dat");
                string prior=Path.Combine(dir,"preferences.dat");
                if(phase=="beta-write") {
                    var stale=Fixture(0,1,0);
                    Call(stale,"Save",prior);
                    var plan=new {Service=3,Key="",PlanId=account,Model="fixture-plan",BaseUrl=""};
                    var list=Enumerable.Range(0,3).Select(Credential).Concat(new object[]{plan}).ToArray();
                    var fixture=new {Service=kind,Key=kind==3?"":Token(kind),Model=kind==3?"fixture-plan":ids[kind],
                        PlanId=kind==3?account:"",BaseUrl=kind==2?"https://example.invalid/v1":"",
                        Others=list.Where((x,i)=>i!=kind).ToArray(),DefaultMode=2,Direction=2,CopyFallback=true,
                        Local=new {Tier=tier,AllowFastDocuments=true,Voice=true,SelectionCacheMinutes=83}};
                    var generated=Call(home,"Decode",json.Serialize(fixture));
                    if(revision2) {
                        var settings=Member(generated,"Local");
                        Set(settings,"AllowFastDocuments",tier==0);
                        Set(settings,"AutoPrices",kind%2==0);
                        object left=Member(generated,"ReaderDefault"),right=Member(generated,"PrintDefault");
                        Set(left,"Tier",Enum.ToObject(App("Tier"),3));
                        Set(left,"Service",Enum.ToObject(App("Provider"),3));
                        Set(left,"Model","fixture-plan-reading");Set(left,"PlanId",account);
                        Set(right,"Tier",Enum.ToObject(App("Tier"),tier==0?0:3));
                        Set(right,"Service",Enum.ToObject(App("Provider"),0));
                        Set(right,"Model","gpt-6-luna");Set(right,"PlanId","");
                    }
                    Call(generated,"Save",next);
                }
                object o=Call(home,"FirstRead",next);
                var local=Member(o,"Local");
                Require(Convert.ToInt32(Member(local,"Tier"))==tier &&
                    Convert.ToInt32(Member(o,"Service"))==kind && (bool)Member(o,"CopyFallback") &&
                    (int)Member(o,"Direction")==2 && (bool)Member(local,"Voice") &&
                    (int)Member(local,"SelectionCacheMinutes")==83,"beta preferences precedence");
                for(int i=0;i<4;i++) {
                    var p=Call(o,"For",Enum.ToObject(App("Provider"),i));
                    Require((string)Member(p,"Key")== (i==3?"":Token(i)) &&
                        (string)Member(p,"Model")== (i==3?"fixture-plan":ids[i]) &&
                        (i!=3 || (string)Member(p,"PlanId")==account),"beta credential references");
                }
                if(revision2) {
                    object left=Member(o,"ReaderDefault"),right=Member(o,"PrintDefault");
                    Require((bool)Member(local,"AutoPrices")== (kind%2==0) &&
                            (bool)Member(local,"AllowFastDocuments")== (tier==0),"weekly and local risk preferences");
                    Require(Convert.ToInt32(Member(left,"Tier"))==3 && Convert.ToInt32(Member(left,"Service"))==3 &&
                            (string)Member(left,"Model")=="fixture-plan-reading" && (string)Member(left,"PlanId")==account &&
                            Convert.ToInt32(Member(right,"Tier"))==(tier==0?0:3) && Convert.ToInt32(Member(right,"Service"))==0 &&
                            (string)Member(right,"PlanId")=="" && (string)Member(right,"Model")=="gpt-6-luna","r2 scene choices");
                    if(phase=="beta-upgrade") {
                        foreach(var item in new[]{left,right,o})
                            Require((string)Member(item,"FastTier")=="","no accelerated billing on migration");
                        Set(left,"FastTier","priority");
                        if(tier!=0) Set(right,"FastTier","fast");
                        Call(o,"Save",next);
                        var again=Call(home,"Read",next);
                        Require((string)Member(Member(again,"ReaderDefault"),"FastTier")=="priority" &&
                            (string)Member(Member(again,"PrintDefault"),"FastTier")==(tier==0?"":"fast") &&
                            (string)Member(again,"FastTier")=="","model speed round trip");
                    }
                } else if(phase=="beta-upgrade") {
                    Require((bool)Member(local,"AutoPrices"),"weekly opt-out default");
                    object reader=Member(o,"ReaderDefault"), doc=Member(o,"PrintDefault");
                    foreach(var c in new[]{reader,doc}) Require(Convert.ToInt32(Member(c,"Tier"))==(tier==0?1:tier) &&
                        Convert.ToInt32(Member(c,"Service"))==kind,"preserve previous document policy");
                    Set(local,"AutoPrices",false);
                    Set(reader,"Tier",Enum.ToObject(App("Tier"),3));
                    Set(reader,"Service",Enum.ToObject(App("Provider"),3));
                    Set(reader,"PlanId",account);Set(reader,"Model","fixture-plan-other");
                    Set(doc,"Tier",Enum.ToObject(App("Tier"),1));
                    Call(o,"Save",next);
                    var again=Call(home,"Read",next);
                    Require((string)Member(Member(again,"ReaderDefault"),"Model")=="fixture-plan-other" &&
                        Convert.ToInt32(Member(Member(again,"PrintDefault"),"Tier"))==1 &&
                        !(bool)Member(Member(again,"Local"),"AutoPrices"),"preserve independent defaults");
                }
                Require(Convert.ToInt32(Member(Call(home,"Read",prior),"Service"))==1,"prior encrypted settings untouched");
            }
            Console.WriteLine("PASS "+phase+" 12 encrypted beta profiles and independent provider references");
        }

        // 1.20.2 is the last published stable version. Those profiles have
    // provider credentials and direction/style but no offline settings.
    static void StableProfiles(string phase) {
        string home=AppDomain.CurrentDomain.BaseDirectory;
        bool upgrading=phase=="stable-upgrade";
        app=Assembly.LoadFile(Path.Combine(home,upgrading?"current.exe":"prior.exe"));
        folder=Path.Combine(home,"stable");
        if(upgrading) Set(App("Catalog"),"Data",folder);
        for(int provider=0;provider<3;provider++) for(int style=0;style<2;style++) {
            string dir=Directory.CreateDirectory(Path.Combine(folder,"case-"+provider+style)).FullName;
            string original=Path.Combine(dir,"preferences.dat"),next=Path.Combine(dir,"preferences-v2.dat");
            if(phase=="stable-write") Call(Fixture(0,provider,style),"Save",original);
            Require(File.Exists(original),"stable file missing");
            var options=Call(App("Options"),upgrading?"FirstRead":"Read",upgrading?next:original);
            Require(Convert.ToInt32(Member(options,"Service"))==provider &&
                Convert.ToInt32(Member(options,"DefaultMode"))==style &&
                (int)Member(options,"Direction")==provider && (bool)Member(options,"CopyFallback")==(style==1),"stable choices");
            if(upgrading) {
                Require(File.ReadAllBytes(original).SequenceEqual(File.ReadAllBytes(next)),"stable encrypted copy");
                Require((bool)Member(options,"Migrated") && !(bool)Member(options,"Cloud"),"stable migration starts offline");
                Call(options,"Save",next);
                options=Call(App("Options"),"FirstRead",next);
                Require(!(bool)Member(options,"Cloud") && (string)Member(options,"FastTier")=="","no automatic charges on migration");
            }
            foreach(int n in Enumerable.Range(0,3)) {
                var p=Call(options,"For",Enum.ToObject(App("Provider"),n));
                Require((string)Member(p,"Key")==Token(n) && (string)Member(p,"Model")==ids[n] &&
                    (n!=2 || (string)Member(p,"Root")=="https://example.invalid/v1"),"stable credential separation");
            }
        }
        Console.WriteLine("PASS "+phase+" 6 encrypted profiles and 3 providers");
    }

    static int Main(string[] args) {
        try {Run(args);return 0;}
        catch(Exception e) {
            var root=e.GetBaseException();
            Console.Error.WriteLine(root.GetType().Name+" "+(root is InvalidDataException?root.Message:"")+" "+root.StackTrace);
            return 1;
        }
    }
    static void Run(string[] args) {
        string phase=args[0];
        if(new[]{"stable-write","stable-upgrade","stable-rollback"}.Contains(phase)) {
            StableProfiles(phase);
            return;
        }
            if(new[]{"beta-write","beta-upgrade","beta-rollback"}.Contains(phase)) {
                var baseDir=AppDomain.CurrentDomain.BaseDirectory;
                app=Assembly.LoadFile(Path.Combine(baseDir,phase=="beta-upgrade"?"current.exe":"prior.exe"));
                Set(App("Catalog"),"Data",Path.Combine(baseDir,"beta"));
                BetaSettings(phase,args.Length==2 && args[1]=="r2");
                return;
            }
        if(!new[]{"write","upgrade","rollback"}.Contains(phase))throw new ArgumentException();
        string self=AppDomain.CurrentDomain.BaseDirectory;
        folder=Path.Combine(self,"synthetic");
        if(phase=="write")Require(!Directory.Exists(folder),"fresh directory");
        Directory.CreateDirectory(folder);
        string name=phase=="upgrade"?"current.exe":"prior.exe";
        app=Assembly.LoadFile(Path.Combine(self,name));
        Set(App("Catalog"),"Data",folder);
        Require((string)Member(App("Catalog"),"Data")==folder,"isolated application data");
        TestProfiles(phase);
        TestData(phase);
        if(phase=="upgrade") {
            var fresh=Directory.CreateDirectory(Path.Combine(folder,"干净账户")).FullName;
            string prior=Path.Combine(fresh,"preferences.dat"), next=Path.Combine(fresh,"preferences-v2.dat");
            var cfg=Call(App("Options"),"FirstRead",next);
            Require(!(bool)Member(cfg,"Cloud") && (string)Member(Member(cfg,"Local"),"Active")=="mozilla" &&
                !File.Exists(next) && !File.Exists(prior),"no credentials needed at fresh start");
            byte[] invalid=Encoding.ASCII.GetBytes("synthetic unreadable fixture");
            File.WriteAllBytes(prior,invalid);
            bool refused=false;
            try {Call(App("Options"),"FirstRead",next);}
            catch(TargetInvocationException) {refused=true;}
            Require(refused && Directory.GetFiles(fresh).Length==1 && !File.Exists(next) &&
                File.ReadAllBytes(prior).SequenceEqual(invalid),"reject undecodable data without damage");
            Console.WriteLine("PASS upgrade empty profile, malformed legacy profile and first-run cleanup");
        }
    }
}
