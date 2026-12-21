using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Text;

namespace GamePilot.Core;

internal sealed class PluginProcess:IDisposable
{
    readonly Process builtin=new();
    WindowsContainer? container;
    string? root;
    readonly List<AnonymousPipeServerStream> pipes=[];
    public StreamWriter StandardInput {get;private set;}=null!;
    public StreamReader StandardOutput {get;private set;}=null!;
    public bool HasExited=>container?.Exited??builtin.HasExited;
    public int ExitCode=>container?.ExitCode??builtin.ExitCode;
    public string? Report {get;private set;}

    public void Start(Plugin plugin,string? report,Func<Plugin,bool>? allowed,CancellationToken ct)
    {
        PluginPackage.BeforeLaunch(plugin);
        if(plugin.Proof!.Bundled)
        {
            builtin.StartInfo=new(plugin.Binary){
                WorkingDirectory=Path.GetDirectoryName(plugin.Binary)!,CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
            Plugins.FilterEnvironment(builtin.StartInfo);
            builtin.Start();
            StandardInput=builtin.StandardInput;
            StandardOutput=builtin.StandardOutput;
            _=Drain(builtin.StandardError.BaseStream);
            Report=report;
            return;
        }
        ct.ThrowIfCancellationRequested();
        if(allowed?.Invoke(plugin)!=true)throw new InvalidDataException("第三方插件未获准运行");
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,17763))throw new PlatformNotSupportedException("需要 Windows 10 1809 或更高版本");
        container=new();
        container.Prepare();
        root=Directory.CreateTempSubdirectory("gp-isolated-").FullName;
        var dir=new DirectoryInfo(root);
        var acl=dir.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(container.Identity,FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        dir.SetAccessControl(acl);
        var copy=Path.Combine(root,"package");
        Copy(new DirectoryInfo(Path.GetDirectoryName(plugin.Binary)!),copy);
        var verified=new PluginPackage(copy).Verify();
        if(verified.Proof!=plugin.Proof)throw new InvalidDataException("隔离副本与审核内容不一致");
        if(plugin.Info.Scope=="report" && report!=null && File.Exists(report))
        {
            using var source=File.OpenRead(report);
            if(source.Length>32*1024*1024)throw new InvalidDataException("报告超过隔离副本上限");
            Report=Path.Combine(root,"report.json");
            using var target=File.Create(Report);
            source.CopyTo(target);
        }
        var input=Pipe(PipeDirection.Out);
        var output=Pipe(PipeDirection.In);
        var error=Pipe(PipeDirection.In);
        ct.ThrowIfCancellationRequested();
        if(allowed?.Invoke(verified)!=true)throw new InvalidDataException("插件审核未通过或签名已吊销");
        container.Start(verified.Binary,input.ClientSafePipeHandle.DangerousGetHandle(),
            output.ClientSafePipeHandle.DangerousGetHandle(),error.ClientSafePipeHandle.DangerousGetHandle());
        foreach(var pipe in pipes)pipe.DisposeLocalCopyOfClientHandle();
        StandardInput=new(input,new UTF8Encoding(false)){AutoFlush=true};
        StandardOutput=new(output,Encoding.UTF8);
        _=Drain(error);
    }

    static async Task Drain(Stream stream)
    {
        try{await stream.CopyToAsync(Stream.Null);}
        catch(Exception e) when(e is IOException or ObjectDisposedException){}
    }
    static void Copy(DirectoryInfo source,string target)
    {
        Directory.CreateDirectory(target);
        foreach(var file in source.EnumerateFileSystemInfos())
        {
            if(file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("不能复制链接");
            var dest=Path.Combine(target,file.Name);
            if(file is DirectoryInfo sub)Copy(sub,dest);
            else File.Copy(file.FullName,dest);
        }
    }
    AnonymousPipeServerStream Pipe(PipeDirection direction)
    {
        var stream=new AnonymousPipeServerStream(direction,HandleInheritability.Inheritable);
        pipes.Add(stream);
        return stream;
    }
    public async Task WaitForExitAsync(CancellationToken ct=default)
    {
        if(container==null)await builtin.WaitForExitAsync(ct);
        else while(!container.Exited)await Task.Delay(20,ct);
    }
    public void Kill()
    {
        if(container!=null)container.Kill();
        else if(builtin.StartInfo.FileName.Length>0&&!builtin.HasExited)builtin.Kill(true);
    }
    public void Dispose()
    {
        try{Kill();}catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        container?.Dispose();
        foreach(var pipe in pipes)pipe.Dispose();
        builtin.Dispose();
        if(root!=null)
        {
            try{Directory.Delete(root,true);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
    }
}
