using GamePilot.Core.Adapters;
using System.Net;
using System.Net.Sockets;

namespace GamePilot.Core;

// Single writer per game. UI and plugins only read immutable snapshots.
public sealed class DrivingCapture : IDisposable
{
    public record Snapshot(Packet? Frame, long Tick, string State);
    readonly UdpClient socket = new(AddressFamily.InterNetwork);
    readonly CancellationTokenSource stop = new();
    readonly Task pump;
    volatile Snapshot current = new(null, 0, "等待游戏发送数据");
    public int Port { get; }
    public Snapshot Latest
    {
        get
        {
            var value = current;
            return value.Frame != null && Environment.TickCount64 - value.Tick > 1500
                ? new(null, 0, "遥测已断流") : value;
        }
    }

    public DrivingCapture(DrivingSource source, string folder, Action<string> onClosed, int? port = null)
    {
        try
        {
            socket.ExclusiveAddressUse = true;
            socket.Client.Bind(new IPEndPoint(IPAddress.Loopback, port ?? source.Port));
            Port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
            pump = Task.Run(() => Receive(source, folder, onClosed));
        }
        catch { socket.Dispose(); stop.Dispose(); throw; }
    }

    async Task Receive(DrivingSource source, string folder, Action<string> onClosed)
    {
        FileStream? output = null;
        Packet? last = null;
        long tick = 0;
        void Finish()
        {
            last = null;
            if (output == null) return;
            var file = output.Name;
            output.Dispose();
            output = null;
            var ready = Path.ChangeExtension(file, source.Extension);
            File.Move(file, ready);
            onClosed(ready);
        }
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var data = await socket.ReceiveAsync(stop.Token);
                Packet? packet;
                try { packet = source.Decode(data.Buffer); }
                catch (InvalidDataException) { current = new(null, 0, "请检查游戏输出格式"); continue; }
                long now = Environment.TickCount64;
                if (packet == null) { Finish(); current = new(null, 0, "等待进入驾驶"); continue; }
                if (last != null && now - tick > 5000) Finish();
                if (last != null && packet.Sequence <= last.Sequence) continue;
                if (last != null && (packet.Length != last.Length || packet.Ms < last.Ms)) Finish();
                if (output?.Length + source.Size > 64 * 1024 * 1024) Finish();
                if (output == null)
                {
                    Directory.CreateDirectory(folder);
                    var path = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.partial");
                    output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
                }
                output.Write(data.Buffer);
                last = packet;
                tick = now;
                current = new(packet, now, "正在采集");
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or SocketException or UnauthorizedAccessException)
        { current = new(null, 0, "采集失败，请检查磁盘和端口"); }
        finally
        {
            socket.Dispose();
            try { Finish(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { current = new(null, 0, "保存失败，请检查采集目录"); }
        }
    }
    public void Dispose()
    {
        stop.Cancel();
        pump.GetAwaiter().GetResult();
        stop.Dispose();
    }
}
