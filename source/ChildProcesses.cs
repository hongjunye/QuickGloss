using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace QuickGloss {
    // Limit lifetime to the host even if Windows terminates it before OnExit.
    // Ordinary cancellation/idle-release still explicitly stops individual jobs.
    internal static class ChildProcesses {
        [StructLayout(LayoutKind.Sequential)]
        struct Basic {
            internal long ProcessTime,JobTime;
            internal uint Flags;
            internal UIntPtr Minimum,Maximum;
            internal uint ActiveCount;
            internal UIntPtr Affinity;
            internal uint Priority,Schedule;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Limits {
            internal Basic Basic;
            internal ulong Read,Write,Other,ReadBytes,WriteBytes,OtherBytes;
            internal UIntPtr ProcessLimit,JobLimit,PeakProcess,PeakJob;
        }
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,uint size);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        static readonly Lazy<SafeFileHandle> job=new Lazy<SafeFileHandle>(Create);
        static SafeFileHandle Create() {
            var handle=CreateJobObject(IntPtr.Zero,null);
            var limits=new Limits();
            limits.Basic.Flags=0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if(!handle.IsInvalid && SetInformationJobObject(handle,9,ref limits,(uint)Marshal.SizeOf(typeof(Limits)))) return handle;
            handle.Dispose();return null;
        }
        internal static Process Start(ProcessStartInfo config,bool server=false) {
            // Neither native inference nor PDF tools need provider credentials.
            foreach(string name in config.EnvironmentVariables.Keys.Cast<string>().ToArray())
                if(Regex.IsMatch(name,"(?i)(TOKEN|SECRET|KEY|PASSWORD|PROXY|AUTHORIZATION)") && !(server && name=="LLAMA_API_KEY"))
                    config.EnvironmentVariables.Remove(name);
            var process=Process.Start(config);
            try {
                var handle=job.Value;
                // A more restrictive host job may disallow nesting. Keep the
                // normal explicit process shutdown path on those systems.
                if(handle!=null) AssignProcessToJobObject(handle,process.Handle);
            } catch(InvalidOperationException) {}
            return process;
        }
    }
}
