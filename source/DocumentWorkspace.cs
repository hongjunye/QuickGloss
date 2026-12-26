using System;
using System.IO;
using System.Text;

namespace QuickGloss {
    // Every batch owns a new, private working tree beneath the data folder.
    // The exclusive marker distinguishes live batches from abandoned files
    // without recording paths to documents, prompts or credentials.
    internal sealed class DocumentWorkspace:IDisposable {
        const string Signature="QuickGloss PDF temporary workspace 1";
        const string Marker=".quickgloss-pdf";
        internal readonly string Folder;
        FileStream lease;
        static string Root {get {return Path.GetFullPath(Path.Combine(Catalog.Data,"DocumentJobs"));}}
        static bool DirectoryIsLocal(string folder) {
            return (File.GetAttributes(folder)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==FileAttributes.Directory;
        }
        internal DocumentWorkspace() {
            var root=Root;
            Directory.CreateDirectory(root);
            if(!DirectoryIsLocal(root)) throw new Problem("无法安全使用文档临时目录。");
            Folder=Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            lease=new FileStream(Path.Combine(Folder,Marker),FileMode.CreateNew,FileAccess.Write,FileShare.None);
            try {
                var bytes=Encoding.ASCII.GetBytes(Signature);
                lease.Write(bytes,0,bytes.Length);lease.Flush(true);
            } catch {lease.Dispose();throw;}
        }
        // Only a local GUID directory with our exact marker can be removed.
        static void DeleteOwned(string folder) {
            try {
                var root=Root;
                var path=Path.GetFullPath(folder);
                Guid id;
                if(!String.Equals(Path.GetDirectoryName(path),root,StringComparison.OrdinalIgnoreCase) ||
                    !Guid.TryParseExact(Path.GetFileName(path),"N",out id) ||
                    !DirectoryIsLocal(root) || !DirectoryIsLocal(path)) return;
                var file=Path.Combine(path,Marker);
                if(!File.Exists(file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) return;
                using(var marker=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None)) {
                    if(marker.Length!=Signature.Length) return;
                    var bytes=new byte[Signature.Length];
                    if(marker.Read(bytes,0,bytes.Length)!=bytes.Length || Encoding.ASCII.GetString(bytes)!=Signature) return;
                }
                Directory.Delete(path,true);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        internal static void Recover() {
            try {
                var root=Root;
                if(Directory.Exists(root) && DirectoryIsLocal(root))
                    foreach(var folder in Directory.EnumerateDirectories(root)) DeleteOwned(folder);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        public void Dispose() {
            if(lease==null) return;
            lease.Dispose();lease=null;
            DeleteOwned(Folder);
        }
    }
}
