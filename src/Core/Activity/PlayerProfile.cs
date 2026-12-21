namespace GamePilot.Core.Activity;

// Transport only. Never serialize a DriverBook, local player ID or account credentials.
public sealed record PlayerProfile(long Revision,string Nickname,byte[]? Avatar,string? DriverName,string? Goal)
{
    public const int Side=40;
    public const int PixelBytes=Side*Side*3;
    static bool Clean(string? value,int max)=>value!=null && value.Length<=max &&
        value==value.Trim() && !value.Any(c=>char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069');
    public bool Valid()=>Revision>=0 && Revision<long.MaxValue && Clean(Nickname,24) && Nickname.Length>0 &&
        (Avatar==null || Avatar.Length==PixelBytes) &&
        (DriverName==null ? Goal==null : Clean(DriverName,24) && DriverName is not ("" or "待确认" or "全部玩家") && Clean(Goal,60));
}
