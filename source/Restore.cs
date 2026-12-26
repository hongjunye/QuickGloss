// Build-time only. Pin both the package versions and the bytes we extract from NuGet.
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;

static class Restore {
    static StreamWriter references;
    static void Package(string id, string version, string digest, string directory, params string[] files) {
        string package=id+"."+version;
        string path=Path.Combine("lib",package+".nupkg");
        if (!File.Exists(path)) {
            Console.WriteLine("Downloading "+package+" from NuGet...");
            using(var client=new WebClient())
                client.DownloadFile("https://api.nuget.org/v3-flatcontainer/"+id+"/"+version+"/"+package+".nupkg",path+".tmp");
            File.Move(path+".tmp",path);
        }
        using(var stream=File.OpenRead(path))
        using(var sha=SHA256.Create()) {
            if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=digest)
                throw new InvalidDataException("Unexpected package contents. Check "+path);
            stream.Position=0;
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            foreach(string name in files) {
                string target=Path.Combine("lib",name);
                bool loader=name=="WebView2Loader.dll";
                if(loader) target=Path.Combine("lib",Path.GetFileName(directory)+"."+name);
                var entry=zip.GetEntry(directory+"/"+name);
                // Reuse byte-identical assemblies if another local build has them open.
                bool cached=false;
                if(File.Exists(target) && new FileInfo(target).Length==entry.Length)
                    using(var input=entry.Open()) using(var prior=File.OpenRead(target))
                        cached=BitConverter.ToString(sha.ComputeHash(input))==BitConverter.ToString(sha.ComputeHash(prior));
                if(!cached) using(var input=entry.Open())
                    using(var output=File.Create(target)) input.CopyTo(output);
                if(loader) { references.WriteLine("/res:"+target+","+Path.GetFileName(target)); continue; }
                references.WriteLine("/r:"+target);
                if(name.EndsWith(".dll")) references.WriteLine("/res:"+target+","+name);
            }
        }
    }
    static int Main(string[] args) {
        try {
            Directory.CreateDirectory("lib");
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            using(references=File.CreateText(args[0])) {
                const string sdk="1.0.4402.50";
                const string hash="CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B";
                Package("microsoft.web.webview2",sdk,hash,"lib/net462","Microsoft.Web.WebView2.Core.dll","Microsoft.Web.WebView2.Wpf.dll");
                foreach(var arch in new[]{"x86","x64","arm64"})
                    Package("microsoft.web.webview2",sdk,hash,"build/native/"+arch,"WebView2Loader.dll");
                Package("pdfpig","0.1.16","D67171846EA8C28F50359137065FEC4514266D7A32B23EAE6C5F2EBED8FFCFC4","lib/net471",
                    "UglyToad.PdfPig.dll","UglyToad.PdfPig.Core.dll","UglyToad.PdfPig.DocumentLayoutAnalysis.dll",
                    "UglyToad.PdfPig.Fonts.dll","UglyToad.PdfPig.Tokenization.dll","UglyToad.PdfPig.Tokens.dll");
                Package("htmlagilitypack","1.13.1","FC3F549E1C86EFF1EE6E7AD872A7C0F5AC21CEE093D0F606F8270B3E937AFCCE","lib/Net45","HtmlAgilityPack.dll");
                Package("microsoft.bcl.hashcode","6.0.0","F3B9B2BAB0BF8CC717D5FDF6D7AEE3EC54E36D9E85BD41347ACAE161319CBD6B","lib/net462","Microsoft.Bcl.HashCode.dll");
                Package("system.memory","4.6.0","3A10042B350CE9E11A1FDF4370668CCF6A452C6FEAFCDE0A556AAA881614385A","lib/net462","System.Memory.dll");
                Package("system.buffers","4.6.0","736425805075E8895F066B3960BB1308543F41E2A84BAA61D5AF6675192AFC97","lib/net462","System.Buffers.dll");
                Package("system.numerics.vectors","4.6.0","7CA4B7B964361E647AF6F3610C7A8F2D834EB77AA98E25903976431EF444D475","lib/net462","System.Numerics.Vectors.dll");
                Package("system.runtime.compilerservices.unsafe","6.1.0","372AAAA51707BA6CD2C69B2044382E0F9486C1D50D1C16E8D0E39DCCB4C8CC25","lib/net462","System.Runtime.CompilerServices.Unsafe.dll");
                Package("microsoft.windows.sdk.contracts","10.0.19041.1","7DC674587605F02B0B22266071834DD6E23EFAEED0D615C2A7F1C2601C18698D",
                    "ref/netstandard2.0","Windows.WinMD","Windows.Foundation.UniversalApiContract.winmd","Windows.Foundation.FoundationContract.winmd");
            }
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
