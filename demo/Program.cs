using EdgeSync.SequenceGuard;

var guard = new SequenceGuard(windowSize: 4, delayThreshold: TimeSpan.FromSeconds(10));
var now = DateTimeOffset.UtcNow;
Console.WriteLine("  ID   Classification   Skipped   Delayed");
foreach (var (id, age) in new[] { (100,1), (101,1), (104,2), (102,45), (102,46), (103,5), (100,60) })
{
    var result = guard.Observe(id, now.AddSeconds(-age), now);
    Console.WriteLine($"{id,4}   {result.Status,-15}  {result.Skipped,5}     {result.IsDelayed}");
}
