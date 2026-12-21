using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GamePilot;

// The listener receives only the one-time handoff. OAuth and session secrets never enter the browser URL.
internal sealed class WechatReturn : IDisposable
{
    readonly TcpListener listener=new(IPAddress.Loopback,0){ExclusiveAddressUse=true};
    readonly CancellationTokenSource lifetime=new(TimeSpan.FromMinutes(5));
    public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
    public WechatReturn()
    {
        listener.Start(4);
        if(Port<49152){Dispose();throw new IOException("Port outside dynamic range");}
    }

    public async Task<string?> Receive(string route)
    {
        if(route.Length!=64 || !route.All(char.IsAsciiHexDigit))return null;
        var prefix=$"GET /return/{route}/";
        try
        {
            while(!lifetime.IsCancellationRequested)
            {
                using var socket=await listener.AcceptTcpClientAsync(lifetime.Token);
                using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                request.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    using var stream=socket.GetStream();
                    var bytes=new byte[4096];
                    int size=0;
                    while(size<bytes.Length)
                    {
                        var read=await stream.ReadAsync(bytes.AsMemory(size),request.Token);
                        if(read==0)break;
                        size+=read;
                        if(bytes.AsSpan(0,size).IndexOf("\r\n\r\n"u8)>=0)break;
                    }
                    var header=Encoding.ASCII.GetString(bytes,0,size);
                    if(!header.EndsWith("\r\n\r\n",StringComparison.Ordinal))continue;
                    var lines=header.Split("\r\n");
                    if(lines.Count(x=>x.StartsWith("Host:",StringComparison.OrdinalIgnoreCase))!=1 ||
                        !lines.Contains($"Host: 127.0.0.1:{Port}",StringComparer.OrdinalIgnoreCase) ||
                        !lines[0].StartsWith(prefix,StringComparison.Ordinal))continue;
                    var tail=lines[0][prefix.Length..];
                    if(tail.Length!=17 || tail[8..]!=" HTTP/1.1" || !tail[..8].All(char.IsAsciiDigit))continue;
                    var reply=Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n已交回 GamePilot，请在客户端查看结果。可关闭此页面。");
                    await stream.WriteAsync(reply,request.Token);
                    return tail[..8];
                }
                catch(Exception ex) when(ex is IOException or OperationCanceledException or SocketException){}
            }
        }
        catch(Exception ex) when(ex is ObjectDisposedException or SocketException or OperationCanceledException){}
        return null;
    }
    public void Dispose()
    {
        lifetime.Cancel();
        listener.Stop();
        lifetime.Dispose();
    }
}
