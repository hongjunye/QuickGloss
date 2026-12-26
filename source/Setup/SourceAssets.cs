using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;

namespace QuickGloss.Distribution {
    // Both setup variants are offline. Only a build carrying a baseline
    // manifest accepts an input folder or ZIP. No old executable is loaded.
    internal sealed class SourceAssets : IDisposable {
        internal static readonly bool Needed=typeof(SourceAssets).Assembly.GetManifestResourceInfo("baseline")!=null;
        internal sealed class Mismatch : IOException {
            internal Mismatch(string message):base(message) {}
        }
        const string Invalid="旧版资源缺失或校验不符。请选择 1.30.1 r15 原目录或原始 ZIP，也可改用完整包。";
        readonly string folder;
        FileStream package;
        ZipArchive archive;
        SourceAssets(string path) {folder=path;}
        static string Local(string value) {
            string path=(value??"").Trim().Trim('"').Replace('/','\\');
            if(path.Length<4 || !Char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0)
                throw new Mismatch("请选择本地磁盘上的旧版目录或原始 ZIP。");
            string full=Path.GetFullPath(path).TrimEnd('\\');
            if(full.Length<4 || new DriveInfo(full.Substring(0,3)).DriveType==DriveType.Network)
                throw new Mismatch("请选择本地磁盘上的旧版目录或原始 ZIP。");
            return full;
        }
        internal static void NoLinks(string path) {
            for(string p=path;p!=null && p.Length>3;p=Path.GetDirectoryName(p)) {
                if(File.Exists(p) || Directory.Exists(p)) {
                    if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                        throw new Mismatch("请选择不含目录联接或符号链接的本地路径。");
                }
            }
        }
        internal static SourceAssets Open(string previous,string target) {
            if(!Needed) {
                if(previous!=null) throw new ArgumentException();
                return null;
            }
            SourceAssets assets=null;
            try {
                string origin=Local(previous);
                NoLinks(origin);
                NoLinks(Local(target));
                if(target.Equals(origin,StringComparison.OrdinalIgnoreCase) ||
                   target.StartsWith(origin+"\\",StringComparison.OrdinalIgnoreCase))
                    throw new Mismatch("请将新版放在旧目录以外的独立文件夹。");
                if(Directory.Exists(origin)) {
                    if(!Directory.Exists(Path.Combine(origin,"Resources"))) throw new Mismatch(Invalid);
                    return new SourceAssets(origin);
                }
                if(!origin.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)) throw new Mismatch(Invalid);
                using(var r=new StreamReader(typeof(SourceAssets).Assembly.GetManifestResourceStream("baseline"))) {
                    string[] baseline=r.ReadToEnd().Trim().Split('\t');
                    assets=new SourceAssets(null);
                    assets.package=new FileStream(origin,FileMode.Open,FileAccess.Read,FileShare.Read,131072);
                    if(assets.package.Length!=long.Parse(baseline[0]) || Setup.Hash(assets.package)!=baseline[1])
                        throw new Mismatch(Invalid);
                    assets.package.Position=0;
                    assets.archive=new ZipArchive(assets.package,ZipArchiveMode.Read,true);
                    return assets;
                }
            } catch(Mismatch) {if(assets!=null) assets.Dispose();throw;}
              catch(Exception) {if(assets!=null) assets.Dispose();throw new Mismatch(Invalid);}
        }
        static readonly string[] Notes={
            "Resources/Notices/Wikidata.snapshot.json","Resources/Notices/FDAproducts.json",
            "Resources/Notices/PharmaSources.json","Resources/Notices/sources.json",
            "Resources/Notices/ecdict.license","Resources/Notices/opencc.txt","Resources/Notices/mpl.txt"
        };
        static bool PatchedFile(string name) {
            return name=="QuickGloss.exe" || name=="README.txt" || name=="Resources/Notices/README.md";
        }
        Stream Input(string name,int size) {
            try {
                if(!PatchedFile(name) && Array.IndexOf(Notes,name)<0 && !name.StartsWith("Resources/Mozilla/",StringComparison.Ordinal) &&
                   !name.StartsWith("Resources/Ocr/",StringComparison.Ordinal) &&
                   !name.StartsWith("Resources/Packs/",StringComparison.Ordinal))
                    throw new Mismatch(Invalid);
                if(name.Contains("..") || name.Contains(":") || name.Contains("\\")) throw new Mismatch(Invalid);
                if(archive!=null) {
                    var entry=archive.GetEntry(name);
                    if(entry==null || entry.Length!=size) throw new Mismatch(Invalid);
                    return entry.Open();
                }
                string path=Path.GetFullPath(Path.Combine(folder,name));
                if(!path.StartsWith(folder+"\\",StringComparison.OrdinalIgnoreCase)) throw new Mismatch(Invalid);
                NoLinks(path);
                var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072);
                if(file.Length!=size) {file.Dispose();throw new Mismatch(Invalid);}
                return file;
            } catch(Exception) {throw new Mismatch(Invalid);}
        }
        internal void Restore(string name,string path,int bytes,string sha,CancellationToken stop) {
            if(PatchedFile(name)) throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var input=Input(name,bytes))
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072)) {
                var block=new byte[131072];
                int left=bytes;
                while(left>0) {
                    stop.ThrowIfCancellationRequested();
                    int n=input.Read(block,0,Math.Min(left,block.Length));
                    if(n<=0) throw new Mismatch(Invalid);
                    output.Write(block,0,n);
                    left-=n;
                }
                output.Position=0;
                if(input.ReadByte()!=-1 || Setup.Hash(output)!=sha) throw new Mismatch(Invalid);
            }
        }
        static int Size(byte[] b,int start) {
            if(start<0 || start>b.Length-36) throw new InvalidDataException();
            int n=BitConverter.ToInt32(b,start);
            if(n<1 || n>100000000) throw new InvalidDataException();
            return n;
        }
        static void Match(byte[] data,byte[] b,int start) {
            if(Setup.Hash(new MemoryStream(data,false))!=BitConverter.ToString(b,start+4,32).Replace("-","").ToLowerInvariant())
                throw new Mismatch(Invalid);
        }
        static byte[] ReadExact(Stream input,int n,CancellationToken stop) {
            byte[] dest=new byte[n];
            for(int i=0;i<n;) {
                stop.ThrowIfCancellationRequested();
                int got=input.Read(dest,i,Math.Min(n-i,131072));
                if(got<=0)throw new Mismatch(Invalid);
                i+=got;
            }
            if(input.ReadByte()!=-1) throw new Mismatch(Invalid);
            return dest;
        }
        // Read only the four exact r15 inputs and the six unchanged archives.
        // Reconstruct the same file tree as a full install, without ever
        // loading an old assembly, following a ZIP path or returning data
        // from a damaged or locally substituted executable.
        internal void Rebuild(string name,byte[] data,Stream output,int expected,CancellationToken stop) {
            int at=0;
            byte[] prior;
            if(PatchedFile(name)) {
                int n=Size(data,0);
                using(var input=Input(name,n)) prior=ReadExact(input,n,stop);
            } else {
                const string prefix="Resources/Packs/QuickGloss-";
                if(!name.StartsWith(prefix,StringComparison.Ordinal) || !name.EndsWith(".db",StringComparison.Ordinal))
                    throw new InvalidDataException();
                string id=name.Substring(prefix.Length,name.Length-prefix.Length-3);
                if(Array.IndexOf(new[]{"base","cross","life","medicine","pharma","quick","wiki"},id)<0)
                    throw new InvalidDataException();
                int n=Size(data,0);
                byte[] zip;
                using(var input=Input(prefix+id+".zip",n)) zip=ReadExact(input,n,stop);
                Match(zip,data,0);at=36;
                int count=at==data.Length?expected:Size(data,at);
                using(var db=new ZipArchive(new MemoryStream(zip,false),ZipArchiveMode.Read)) {
                    if(db.Entries.Count!=1 || db.Entries[0].FullName!=id+".db" || db.Entries[0].Length!=count)
                        throw new Mismatch(Invalid);
                    using(var dbInput=db.Entries[0].Open()) prior=ReadExact(dbInput,count,stop);
                }
                if(at==data.Length) {
                    output.Write(prior,0,prior.Length);
                    return;
                }
                if(id!="quick") throw new InvalidDataException();
            }
            Match(prior,data,at);at+=36;
            if(at>data.Length-8) throw new InvalidDataException();
            int records=BitConverter.ToInt32(data,at),size=BitConverter.ToInt32(data,at+4);
            at+=8;
            if(records<1 || records>1000000 || size<0 || size>expected ||
               (long)at+12L*records+expected!=data.Length) throw new InvalidDataException();
            int delta=at+records*12,limit=delta+size,literal=limit;
            long position=0;
            for(int row=0;row<records;row++,at+=12) {
                stop.ThrowIfCancellationRequested();
                int same=BitConverter.ToInt32(data,at),add=BitConverter.ToInt32(data,at+4),move=BitConverter.ToInt32(data,at+8);
                if(same<0 || same>limit-delta || add<0 || add>data.Length-literal || same+add==0 ||
                   position<0 || position+same>prior.Length) throw new InvalidDataException();
                for(int i=0;i<same;i++)
                    data[delta+i]=unchecked((byte)(data[delta+i]+prior[(int)position+i]));
                output.Write(data,delta,same);
                output.Write(data,literal,add);
                delta+=same;literal+=add;
                position+=same+(long)move;
            }
            if(delta!=limit || literal!=data.Length || output.Position!=expected) throw new InvalidDataException();
        }
        public void Dispose() {
            if(archive!=null) archive.Dispose();
            if(package!=null) package.Dispose();
        }
        internal static string Suggest() {
            if(!Needed) return "";
            string dir=Path.GetDirectoryName(typeof(SourceAssets).Assembly.Location);
            if(dir.Length<3 || dir[1]!=':' || new DriveInfo(dir.Substring(0,3)).DriveType==DriveType.Network) return "";
            string source=Path.Combine(dir,"QuickGloss-1.30.1-Windows-r15");
            if(Directory.Exists(Path.Combine(source,"Resources")) && File.Exists(Path.Combine(source,"QuickGloss.exe"))) return source;
            if(File.Exists(source+".zip")) return source+".zip";
            if(Directory.Exists(Path.Combine(dir,"Resources"))) return dir;
            return "";
        }
    }
}
