using EdgeSync.SequenceGuard;
using static EdgeSync.SequenceGuard.SequenceStatus;
using System.Diagnostics;

int cases = 0;
void Check(string name, Action test)
{
    test();
    Console.WriteLine($"PASS {++cases}: {name}");
}
void Assert(bool ok)
{
    if (!ok) throw new Exception("Assertion failed");
}
void Invalid(Action test)
{
    try { test(); }
    catch (ArgumentOutOfRangeException) { return; }
    throw new Exception("Expected ArgumentOutOfRangeException");
}
var g = new SequenceGuard(4);
Check("counter bounds", () => {
    Invalid(() => new SequenceGuard(0));
    Invalid(() => new SequenceGuard(delayThreshold: TimeSpan.FromTicks(-1)));
    Invalid(() => g.Observe(-1));
});
Check("stream and gap", () => {
    Assert(g.Observe(0) == new Observation(First,0,0,null,false));
    Assert(g.Observe(1).Status == InOrder);
    Assert(g.Observe(4) == new Observation(Gap,4,2,null,false));
    Assert(g.Observe(2).Status == OutOfOrder);
    Assert(g.Observe(2).Status == Duplicate);
});
Check("inclusive lower bound and stale collision", () => {
    Assert(g.Observe(1).Status == Duplicate);
    Assert(g.Observe(0).Status == OutsideWindow);
    Assert(g.Observe(4).Status == Duplicate);
});
Check("reset and isolation", () => {
    Assert(new SequenceGuard().Observe(4).Status == First);
    g.Reset();
    Assert(g.Observe(4).Status == First);
    Assert(g.Observe(2).Status == OutOfOrder);
});
Check("large jump and maximum ID", () => {
    var single = new SequenceGuard(1);
    single.Observe(0);
    Assert(single.Observe(long.MaxValue).Skipped == long.MaxValue-1);
    Assert(single.Observe(long.MaxValue-1).Status == OutsideWindow);
    Assert(single.Observe(long.MaxValue).Status == Duplicate);
});
Check("delay threshold, duplicate and clock skew", () => {
    var now = DateTimeOffset.UnixEpoch;
    Assert(!g.Observe(5,now,now.AddSeconds(30)).IsDelayed);
    var late = g.Observe(5,now,now.AddSeconds(30).AddTicks(1));
    Assert(late.Status == Duplicate && late.IsDelayed);
    Assert(g.Observe(6,now,now.AddSeconds(-1)).IsFutureDated);
});
Check("concurrent delivery", () => {
    g.Reset();
    int first = 0, repeat = 0;
    Parallel.For(0,10000, i => {
        var result = g.Observe(42);
        if (result.Status == First) Interlocked.Increment(ref first);
        if (result.Status == Duplicate) Interlocked.Increment(ref repeat);
    });
    Assert(first == 1 && repeat == 9999);
});
Check("100,000 events vs independent full-history model", () => {
    var random = new Random(111);
    foreach (var width in new[] {1,2,7,64,1024})
    {
        var guard = new SequenceGuard(width);
        var history = new HashSet<long>();
        long high = -1;
        for (int i = 0; i < 20000; i++)
        {
            long id = Math.Max(0, high + random.Next(-width-2, 8));
            var expected = high < 0 ? First : id > high+1 ? Gap : id > high ? InOrder :
                id <= high-width ? OutsideWindow : history.Contains(id) ? Duplicate : OutOfOrder;
            var skipped = high < 0 ? 0 : Math.Max(0,id-high-1);
            high = Math.Max(id,high);
            history.Add(id);
            Assert(guard.Observe(id) == new Observation(expected,high,skipped,null,false));
        }
    }
});
if (args.Contains("--bench"))
{
    var guard = new SequenceGuard();
    for(int i=0;i<100000;i++) guard.Observe(i);
    guard.Reset();
    const int count = 2_000_000;
    long sum = 0;
    var timer = Stopwatch.StartNew();
    long start = GC.GetAllocatedBytesForCurrentThread();
    for(int i=0;i<count;i++) sum += guard.Observe(i).Highest;
    long allocated = GC.GetAllocatedBytesForCurrentThread()-start;
    timer.Stop();
    Assert(sum == (long)count*(count-1)/2);
    Console.WriteLine($"Single stream, in order: {count/timer.Elapsed.TotalSeconds:N0} observations/s, {allocated} managed bytes in loop");
}
