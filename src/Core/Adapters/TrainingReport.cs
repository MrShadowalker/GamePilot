using System.Text.Json;
using GamePilot.Core.Activity;

namespace GamePilot.Core.Adapters;

public sealed record TrainingTurn(double D,string? Kind,bool Eligible,double? Peak,double? Speed,
    double? Exit,double? Brake,double? Lead,double? Release,double? Overlap);

public sealed record TrainingRun(long Start,string? Name,string? Id,string? Stage,string? StageName,string? Context,
    bool Complete,double Time,double Distance,int? Active,int? Eligible,double? Rate,double? Lead,
    double? Release,double? Large,double? High,int? Counter,double? PeakPower,TrainingTurn[]? Turns)
{
    public string Route => !string.IsNullOrWhiteSpace(StageName) ? StageName : Stage ?? "未知赛段";
    public string Key => "dr2/"+Name;
    public string Driver(DriverBook book)
    {
        if (book.Runs.TryGetValue(Key,out var drive) && drive.Started==Start &&
            (book.Overrides.ContainsKey(Key) || drive.Confirmed!=null)) return book.Owner(drive);
        return book.Drivers.Any(d=>d.Id==Id) ? Id! : DriverBook.Unknown;
    }

    public TrainingRun? Previous(IEnumerable<TrainingRun> runs,DriverBook drivers)
    {
        string who=Driver(drivers);
        if (who==DriverBook.Unknown || !Complete || string.IsNullOrWhiteSpace(Context) ||
            string.IsNullOrWhiteSpace(Stage) || Route=="未知赛段") return null;
        return runs.Where(r=>r.Start<Start && r.Complete && r.Stage==Stage && r.Route==Route &&
            r.Context==Context && r.Driver(drivers)==who).MaxBy(r=>r.Start);
    }

    public static List<TrainingRun> Load(string file)
    {
        if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if (input.Length>32*1024*1024) throw new InvalidDataException();
        var runs=JsonSerializer.Deserialize<List<TrainingRun>>(input,new JsonSerializerOptions { PropertyNameCaseInsensitive=true })
            ?? throw new InvalidDataException();
        if (runs.Any(r=>r==null || r.Start is <=0 or >253402214399999 || r.Time is <0 or >864000 ||
            r.Distance<0 || !double.IsFinite(r.Distance) || !double.IsFinite(r.Time) ||
            r.Turns?.Any(t=>t==null || t.D<0 || !double.IsFinite(t.D))==true)) throw new InvalidDataException();
        return runs.OrderByDescending(r=>r.Start).ToList();
    }
}
