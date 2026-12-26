using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace QuickGloss {
    // This optional, movable index only supplies paths. File names, hashes,
    // installation targets and byte limits are always taken from the app.
    internal sealed class LocalComponents {
        internal const string FileName="QuickGloss-2.0.0-beta3.qgsources";
        internal const string Header="QuickGloss local components 1";
        readonly Dictionary<string,string> entries=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal readonly string Index;
        internal readonly bool Individual;
        internal bool Has(AssetInfo item) {return entries.ContainsKey(item.Hash);}
        LocalComponents(string index,bool individual=false) {Index=index;Individual=individual;}

        internal static bool AcceptsFiles(AssetInfo[] items) {
            return items.Length>0 && items.All(x=>x.Id=="extra" || x.Id=="hy3" || x.Id=="cpu");
        }
        static bool LocalFile(string path) {
            return !String.IsNullOrEmpty(path) && Local(path) && path.Substring(3).Split('\\').All(ValidPart)
                && Ordinary(path) && (File.GetAttributes(path)&FileAttributes.Directory)==0;
        }
        // Match the outer format and exact length without reading gigabytes on
        // the window thread. Stage always checks the built-in SHA-256 before use.
        internal static LocalComponents Pick(string[] files,AssetInfo[] items) {
            if(files==null || files.Length==0) return null;
            if(files.Length==1 && (files[0]??"").EndsWith(".qgsources",StringComparison.OrdinalIgnoreCase)) {
                var index=Read(files[0]);
                return index!=null && index.Supports(items)?index:null;
            }
            if(files.Length>items.Length || !AcceptsFiles(items)) return null;
            try {
                var result=new LocalComponents(String.Join("\n",files),true);
                foreach(var file in files) {
                    if(!LocalFile(file)) return null;
                    string extension=Path.GetExtension(file);
                    long length=new FileInfo(file).Length;
                    var item=items.SingleOrDefault(p=>p.Bytes==length &&
                        String.Equals(extension,p.Id=="hy3"?".gguf":".zip",StringComparison.OrdinalIgnoreCase));
                    if(item==null || result.Has(item) ||
                       String.Equals(item.Target,file,StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(item.Partial,file,StringComparison.OrdinalIgnoreCase)) return null;
                    result.entries.Add(item.Hash,file);
                }
                return items.Any(x=>!x.Installed && result.Has(x))?result:null;
            } catch(Exception) {return null;}
        }

        static bool Local(string path) {
            if(path.Length<3 || path[1]!=':' || path[2]!='\\' || !Char.IsLetter(path[0])) return false;
            var type=new DriveInfo(path.Substring(0,3)).DriveType;
            return type==DriveType.Fixed || type==DriveType.Removable || type==DriveType.CDRom;
        }
        static bool Ordinary(string path) {
            // Reject junctions and cloud placeholders before probing children.
            string full=path.Substring(0,3);
            foreach(string part in path.Substring(3).Split('\\')) {
                full=Path.Combine(full,part);
                var flags=File.GetAttributes(full);
                if((flags & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0) return false;
            }
            return true;
        }
        static bool ValidPart(string s) {
            return s.Length>0 && s==s.Trim() && !s.EndsWith(".",StringComparison.Ordinal) &&
                s.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
                !Regex.IsMatch(s,@"^(?:con|prn|aux|nul|clock\$|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        internal static LocalComponents Read(string path) {
            try {
                if(String.IsNullOrEmpty(path) || !path.EndsWith(".qgsources",StringComparison.OrdinalIgnoreCase) ||
                    !LocalFile(path)) return null;
                var result=new LocalComponents(path);
                string folder=Path.GetDirectoryName(path);
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(stream.Length>196608) return null;
                    using(var reader=new StreamReader(stream,new UTF8Encoding(false,true))) {
                        if(reader.ReadLine()!=Header) return null;
                        string line;
                        while((line=reader.ReadLine())!=null) {
                            var t=line.Split('\t');
                            if(t.Length!=2 || !Regex.IsMatch(t[0],"^[a-fA-F0-9]{64}$") || t[1].Length>1024 ||
                               t[1].Contains("\\") || !t[1].Split('/').All(ValidPart) || result.entries.ContainsKey(t[0])) return null;
                            result.entries.Add(t[0],Path.Combine(folder,t[1].Replace('/','\\')));
                        }
                    }
                }
                return result;
            } catch(Exception) {return null;}
        }
        internal bool Supports(AssetInfo[] items) {
            return items.Length>0 && items.All(x=>x.IsGroup?x.Files.All(p=>entries.ContainsKey(p.Hash)):entries.ContainsKey(x.Hash));
        }
        internal static LocalComponents Find(string home,AssetInfo[] items) {
            if(String.IsNullOrEmpty(home) || home.Length<3 || home[1]!=':') return null;
            var folder=new DirectoryInfo(home);
            for(int i=0;i<2 && folder!=null;i++,folder=folder.Parent) {
                var candidate=Read(Path.Combine(folder.FullName,FileName));
                if(candidate!=null && candidate.Supports(items)) return candidate;
            }
            return null;
        }
        internal void Stage(AssetInfo item,Action<long> report,CancellationToken stop) {
            string origin;
            stop.ThrowIfCancellationRequested();
            if(!entries.TryGetValue(item.Hash,out origin) || !Ordinary(origin) || String.Equals(origin,item.Partial,StringComparison.OrdinalIgnoreCase))
                throw new Problem("未找到可用的本机组件文件。");
            string stage=item.Partial+"."+Guid.NewGuid().ToString("N")+".local";
            try {
                using(var input=new FileStream(origin,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var sha=SHA256.Create()) {
                    if(input.Length!=item.Bytes) throw new Problem("本机文件大小不符。");
                    var buffer=new byte[524288];
                    int n;
                    while((n=input.Read(buffer,0,buffer.Length))>0) {
                        stop.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer,0,n,buffer,0);
                        output.Write(buffer,0,n);
                        report(input.Position);
                    }
                    sha.TransformFinalBlock(buffer,0,0);
                    if(output.Length!=item.Bytes || !String.Equals(BitConverter.ToString(sha.Hash).Replace("-",""),item.Hash,StringComparison.OrdinalIgnoreCase))
                        throw new Problem("本机文件未通过完整性校验。");
                }
                stop.ThrowIfCancellationRequested();
                // Only replace a partial transfer with a completely verified file.
                LocalWrite.Commit(stage,item.Partial);
            } finally {if(File.Exists(stage)) File.Delete(stage);}
        }
    }
}
