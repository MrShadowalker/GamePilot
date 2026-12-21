using GamePilot.Core.Analytics;

namespace GamePilot.Server;

internal interface IUsageRepository
{
    ValueTask PruneAsync(DateOnly today,CancellationToken token);
    ValueTask<string> SaveAsync(string source,UsageUpload value,DateOnly today,CancellationToken token);
    ValueTask<object> OverviewAsync(string source,DateOnly today,int days,string? version,CancellationToken token);
}
