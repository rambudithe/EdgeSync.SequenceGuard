# EdgeSync.SequenceGuard

A .NET 8 receiver can use SequenceGuard to spot gaps, duplicates and late readings from an IoT device. It keeps a fixed window of sequence IDs in memory and requires no external packages.

**Example:** a sensor sends 101, 104, 102, 102. The jump to 104 exposes a gap of two. The first 102 fills one position. The second 102 is a duplicate. Only 103 is still missing. The receiver decides how long to wait before treating a gap as a loss.

## Install from [NuGet](https://www.nuget.org/packages/EdgeSync.SequenceGuard/1.0.0)

Run this from a .NET 8 project directory.

```sh
dotnet add package EdgeSync.SequenceGuard --version 1.0.0
```

## Try the demo from source

With the .NET 8 SDK, run these commands to build a local package and replay a sample stream. No MQTT broker or cloud credentials are required.

```sh
git clone https://github.com/rambudithe/EdgeSync.SequenceGuard.git
cd EdgeSync.SequenceGuard
dotnet pack src -c Release -o packages
dotnet run --project demo -c Release
```

## Run a receiver

Replace Program.cs with the following example and run `dotnet run`. The sample uses a fixed clock so the result is repeatable.

```csharp
using System;
using EdgeSync.SequenceGuard;

var guard = new SequenceGuard(windowSize: 4, delayThreshold: TimeSpan.FromSeconds(10));
var now = DateTimeOffset.UnixEpoch;
foreach (var (id, age) in new[] { (101, 0), (104, 2), (102, 45), (102, 46), (103, 5), (100, 60) })
{
    var result = guard.Observe(id, now.AddSeconds(-age), now);
    Console.WriteLine($"{id} {result.Status} skipped={result.Skipped} delayed={result.IsDelayed}");
}
```

Expected output:

```text
101 First skipped=0 delayed=False
104 Gap skipped=2 delayed=False
102 OutOfOrder skipped=0 delayed=True
102 Duplicate skipped=0 delayed=True
103 OutOfOrder skipped=0 delayed=False
100 OutsideWindow skipped=0 delayed=True
```

At 104 the four-ID window covers 101–104. The receiver cannot tell whether it saw 100 before. The delay flag remains available even for old IDs.

## How to interpret a result

| Status | Meaning |
| --- | --- |
| First | First observation after creation or reset |
| InOrder | Exactly one above the previous maximum |
| Gap | Advanced by more than one. Skipped counts newly bypassed IDs, which may still arrive |
| OutOfOrder | Previously unseen lower ID in the window, possibly before the first reading |
| Duplicate | Already seen in the window |
| OutsideWindow | Too old to classify reliably. Leaves state unchanged |

Highest is the largest observed sequence. The window includes Highest and the preceding WindowSize minus one IDs. A gap is provisional. Skipped is zero on subsequent arrivals and does not track outstanding losses.

Delay equals receivedAt minus producedAt. IsDelayed uses a strict greater-than comparison with the threshold (default 30 seconds). A negative delay flags IsFutureDated. Without timestamps Delay is null and both flags are false. Device clock skew can distort measured delay.

## Choose a window and handle gaps

- To recognize duplicates up to 200 sequence positions behind the highest ID, choose at least 201 slots. At 20 readings per second this covers about ten seconds of steady traffic. Bursts or jumps can age out old IDs sooner.
- When `Skipped > 0`, the newly skipped range runs from `Highest - Skipped` through `Highest - 1`. Track open ranges separately if you need to clear alerts as late data arrives.
- To measure arrival order only, call `Observe(sequence)`. To measure age as well, call `Observe(sequence, producedAt, receivedAt)` using comparable clocks. A future timestamp warrants checking the device clock.
- Negative IDs, nonpositive window sizes and negative delay thresholds throw `ArgumentOutOfRangeException`. On the first call any nonnegative ID establishes the baseline.

## Operational boundaries

Use one instance per device, stream and boot session. Supply a stable nonnegative Int64 sequence assigned at the source before buffering or retry. Count consecutive IDs only within a single numbering scheme. Switch instances on reboot or wraparound. Reset only when old traffic cannot re-enter the new session. Bound the number of active instances in your application.

Each call is synchronized in lock acquisition order. Tracking takes constant work per call, with eight bytes per slot plus object overhead (default 1,024 slots). Reset clears the full array. State lives in one process and disappears on restart. The caller decides whether to keep, drop or reconcile readings. Observation records receipt before downstream processing, so a duplicate does not prove successful processing.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| A device reboot produces many old IDs | Route by device, stream and boot ID. Use a new guard for the new boot. |
| Two devices appear to duplicate one another | Check whether they share a guard or mix counters on one topic. |
| Redelivery after a crash looks new | Use durable idempotency keys at the destination when side effects must survive restarts. |
| A rebuilt package still shows older results | Run the verification script to refresh the local demo and test caches. |

## Rebuild and verify

Use a .NET 8 SDK from the source root. After repacking the same version, clear demo/obj and tests/obj to remove cached packages before rerunning.

    dotnet pack src -c Release -o packages
    dotnet run --project tests -c Release -- --bench
    dotnet run --project demo -c Release

The console checks exit with a failure on any mismatch. The optional benchmark measures one warmed-up, in-order stream without timestamps or I/O. Performance varies by machine and workload.


## MQTT integration

Run `bash verify.sh` to pack, test, run the demo and check MQTT delivery. The integration project requires NuGet.org access on first restore and an available loopback port. Its dependencies are isolated from the library.

1. [EdgeSync.Buffer 1.0.3](https://github.com/rambudithe/EdgeSyncBuffer) holds seven readings during an outage.
2. [EdgeSync.Polly 1.0.1](https://github.com/rambudithe/EdgeSync.Polly) retries a refused connection. The test starts an MQTTnet broker on loopback for the second attempt.
3. After the subscriber is ready, the publisher drains batches at MQTT QoS 1. The receiver checks the device IDs, statuses, delays and gap size.
4. The test fails on an unexpected classification or a nonempty buffer. The duplicate is intentional input. MQTT redelivery and persistent broker recovery are outside this test.

For example, 101 to 104 flags two skipped IDs. The first 102 is late and out of order. A second 102 is late and duplicated. With a four-ID window, 100 is now too old to classify.
