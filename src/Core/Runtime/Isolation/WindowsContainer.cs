using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GamePilot.Core;

// Each launch gets a new package SID, no capabilities, and an atomic job assignment.
internal sealed class WindowsContainer:IDisposable
{
    const string Kernel="kernel32.dll";
    [StructLayout(LayoutKind.Sequential)]
    struct Startup
    {
        public int Size;
        public nint Reserved,Desktop,Title;
        public int X,Y,Width,Height,Columns,Rows,Fill,Flags;
        public short Show,ReservedBytes;
        public nint Extra,Input,Output,Error,Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child {public nint Process,Thread;public int Id,ThreadId;}
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime,JobTime;
        public uint Flags;
        public nuint Min,Max;
        public uint Count;
        public nuint Affinity;
        public uint Priority,Schedule;
        public ulong Read,Write,Other,ReadBytes,WriteBytes,OtherBytes;
        public nuint ProcessMemory,JobMemory,PeakProcess,PeakJob;
    }

    [DllImport("userenv.dll",CharSet=CharSet.Unicode)]
    static extern int CreateAppContainerProfile(string name,string display,string description,nint capabilities,int count,out nint sid);
    [DllImport("userenv.dll",CharSet=CharSet.Unicode)]
    static extern int DeleteAppContainerProfile(string name);
    [DllImport("advapi32.dll")] static extern nint FreeSid(nint sid);
    [DllImport(Kernel,SetLastError=true)] static extern SafeFileHandle CreateJobObjectW(nint attrs,nint name);
    [DllImport(Kernel,SetLastError=true)] static extern bool SetInformationJobObject(SafeFileHandle job,int type,ref Limits info,int size);
    [DllImport(Kernel,SetLastError=true)] static extern bool InitializeProcThreadAttributeList(nint list,int count,int flags,ref nuint size);
    [DllImport(Kernel,SetLastError=true)] static extern bool UpdateProcThreadAttribute(nint list,int flags,nuint key,nint value,nuint size,nint prev,nint length);
    [DllImport(Kernel)] static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport(Kernel,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string exe,StringBuilder command,nint process,nint thread,bool inherit,int flags,
        string environment,string directory,ref Startup startup,out Child child);
    [DllImport(Kernel)] static extern bool CloseHandle(nint handle);
    [DllImport(Kernel,SetLastError=true)] static extern uint WaitForSingleObject(SafeProcessHandle process,uint timeout);
    [DllImport(Kernel,SetLastError=true)] static extern bool GetExitCodeProcess(SafeProcessHandle process,out int code);

    readonly string name="GamePilot."+Guid.NewGuid().ToString("N");
    readonly SafeFileHandle job=CreateJobObjectW(0,0);
    nint sid;
    SafeProcessHandle? child;
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public SecurityIdentifier Identity=>new(sid);
    static void Check(bool ok)
    {
        if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Prepare()
    {
        Check(!job.IsInvalid);
        var limits=new Limits{Flags=0x2000|0x8|0x100,Count=1,ProcessMemory=384*1024*1024};
        Check(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf<Limits>()));
        Marshal.ThrowExceptionForHR(CreateAppContainerProfile(name,name,name,0,0,out sid));
    }
    public void Start(string exe,nint input,nint output,nint error)
    {
        nuint size=0;
        InitializeProcThreadAttributeList(0,3,0,ref size);
        var list=Marshal.AllocHGlobal(checked((int)size));
        var memory=new List<nint>();
        bool ready=false;
        void Attribute(nuint key,params nint[] values)
        {
            int bytes=values.Length*IntPtr.Size;
            var ptr=Marshal.AllocHGlobal(bytes);
            memory.Add(ptr);
            Marshal.Copy(values,0,ptr,values.Length);
            Check(UpdateProcThreadAttribute(list,0,key,ptr,(nuint)bytes,0,0));
        }
        try
        {
            Check(InitializeProcThreadAttributeList(list,3,0,ref size));
            ready=true;
            // SECURITY_CAPABILITIES, HANDLE_LIST and JOB_LIST
            var caps=new nint[2+8/IntPtr.Size];caps[0]=sid;
            Attribute(0x20009,caps);
            Attribute(0x20002,input,output,error);
            Attribute(0x2000D,job.DangerousGetHandle());
            var startup=new Startup{Size=Marshal.SizeOf<Startup>(),Flags=0x100,Input=input,Output=output,Error=error,Attributes=list};
            var windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var env=$"DOTNET_EnableDiagnostics=0\0DOTNET_PROCESSOR_COUNT=2\0LOCALAPPDATA={Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}\0SystemRoot={windows}\0WINDIR={windows}\0\0";
            Check(CreateProcessW(exe,new StringBuilder("\""+exe+"\""),0,0,true,0x08080400,env,
                Path.GetDirectoryName(exe)!,ref startup,out var result));
            child=new SafeProcessHandle(result.Process,true);
            CloseHandle(result.Thread);
        }
        finally
        {
            if(ready)DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            foreach(var ptr in memory)Marshal.FreeHGlobal(ptr);
        }
    }
    public bool Exited=>child==null||WaitForSingleObject(child,0)==0;
    public int ExitCode {get{Check(GetExitCodeProcess(child!,out var code));return code;}}
    public void Kill()=>job.Dispose();
    public void Dispose()
    {
        Kill();
        if(child!=null){WaitForSingleObject(child,1000);child.Dispose();}
        if(sid!=0){FreeSid(sid);sid=0;DeleteAppContainerProfile(name);}
    }
}
