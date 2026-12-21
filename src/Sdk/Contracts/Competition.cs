namespace GamePilot.Sdk;

// Stable catalog identifiers only. Display text, avatars and player IDs are not comparison keys.
public enum Ranking { LowerWins, HigherWins }
public sealed record CompetitionRule(string Game,string Mode,string Conditions,string RulesVersion,
    string Metric,string Unit,Ranking Ranking);
public sealed record PerformanceSample(CompetitionRule Rule,decimal Value,SampleQuality Quality,bool Complete);
