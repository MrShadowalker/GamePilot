using GamePilot.Sdk;

namespace GamePilot.Core.Players;

public enum DuelResult { ConsentRequired, Incompatible, Incomplete, First, Second, Tie }

// Local preview only. Host grants are scoped to one pair and immutable samples.
// A plugin may propose a sample, but cannot supply a host's permission in a score payload.
public sealed class LocalDuel(PerformanceSample first,PerformanceSample second)
{
    bool left,right;
    public void AllowFirst(bool allowed)=>left=allowed;
    public void AllowSecond(bool allowed)=>right=allowed;
    static bool Valid(CompetitionRule rule)=>rule!=null && Enum.IsDefined(rule.Ranking) &&
        new[]{rule.Game,rule.Mode,rule.Conditions,rule.RulesVersion,rule.Metric,rule.Unit}
            .All(v=>v is {Length:>0 and <=80} && v.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.'));

    public DuelResult Compare()
    {
        if(!left||!right)return DuelResult.ConsentRequired;
        if(!Valid(first.Rule)||first.Rule!=second.Rule)return DuelResult.Incompatible;
        if(!first.Complete||!second.Complete||first.Quality!=SampleQuality.Measured||second.Quality!=SampleQuality.Measured)
            return DuelResult.Incomplete;
        if(first.Value==second.Value)return DuelResult.Tie;
        return (first.Value<second.Value)==(first.Rule.Ranking==Ranking.LowerWins)?DuelResult.First:DuelResult.Second;
    }
}
