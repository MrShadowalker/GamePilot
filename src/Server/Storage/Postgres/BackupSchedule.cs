using Npgsql;

namespace GamePilot.Server;

internal static class BackupSchedule
{
    public static async Task RunAsync(NpgsqlDataSource db,NpgsqlConnectionStringBuilder cfg,string[] args)
    {
        // Optional cycle count supports one-shot task runners and bounded drills.
        int cycles=0;
        if(args.Length is <4 or >5 || !Path.IsPathFullyQualified(args[1]) ||
           !int.TryParse(args[2],out int minutes) || minutes is <1 or >10080 ||
           !int.TryParse(args[3],out int keep) || keep is <2 or >365 ||
           (args.Length==5 && (!int.TryParse(args[4],out cycles) || cycles<1)))
            throw new ArgumentException();
        string folder=Path.Combine(args[1],cfg.Database!);
        Directory.CreateDirectory(folder);
        using var lease=new FileStream(Path.Combine(folder,"schedule.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        using var stop=new CancellationTokenSource();
        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
        Console.CancelKeyPress+=cancel;
        try
        {
            for(int i=0;!stop.IsCancellationRequested && (cycles==0 || i<cycles);i++)
            {
                try
                {
                    await AccessPolicy.RequireAsync(db,"gp_backup");
                    await Schema.CheckAsync(db);
                    string path=Path.Combine(folder,FormattableString.Invariant($"auto-{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}.dump"));
                    await Archives.BackupAsync(db,cfg,path);
                    await Archives.RotateAsync(folder,path,keep);
                    Console.WriteLine($"Scheduled backup verified {DateTime.UtcNow:O}");
                }
                catch(Exception e) when(cycles==0 && e is not OutOfMemoryException)
                {
                    Console.Error.WriteLine($"Scheduled backup failed {DateTime.UtcNow:O} ({e.GetType().Name})");
                }
                if(cycles!=0 && i+1>=cycles) break;
                await Task.Delay(TimeSpan.FromMinutes(minutes),stop.Token);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested) {}
        finally { Console.CancelKeyPress-=cancel; }
    }
}
