using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using EdgeSync;
using EdgeSync.SequenceGuard;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Polly;
using Polly.IoT;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
var token = timeout.Token;
var factory = new MqttFactory();
using var reservation = new TcpListener(IPAddress.Loopback, 0);
reservation.Start();
var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
reservation.Stop();
var options = new MqttServerOptionsBuilder().WithDefaultEndpoint()
    .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
    .WithDefaultEndpointBoundIPV6Address(IPAddress.IPv6Loopback)
    .WithDefaultEndpointPort(port).Build();
using var broker = factory.CreateMqttServer(options);
using var publisher = factory.CreateMqttClient();
using var receiver = factory.CreateMqttClient();
const string topic = "demo/gateway-1/session-1";
var events = Channel.CreateUnbounded<Reading>();
receiver.ApplicationMessageReceivedAsync += args =>
{
    var payload = args.ApplicationMessage.PayloadSegment;
    events.Writer.TryWrite(JsonSerializer.Deserialize<Reading>(payload.AsSpan())!);
    return Task.CompletedTask;
};
MqttClientOptions Client(string id) => new MqttClientOptionsBuilder()
    .WithClientId(id).WithTcpServer("127.0.0.1", port).Build();

async Task<SyncResult> Publish(IEnumerable<Reading> batch, CancellationToken ct)
{
    foreach (var reading in batch)
    {
        ct.ThrowIfCancellationRequested();
        var message = new MqttApplicationMessageBuilder().WithTopic(topic)
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(reading))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();
        var ack = await publisher.PublishAsync(message, token);
        if (!ack.IsSuccess) throw new IOException("Publish failed.");
    }
    return SyncResult.Ok();
}

await using var buffer = new EdgeSyncBuffer<Reading>(
    new EdgeSyncOptions { MaxCapacity = 20, BatchSize = 2 }, Publish);
buffer.OnConnectivityLost();
int[] ids = [100, 101, 104, 102, 102, 103, 100];
var now = DateTimeOffset.UtcNow;
foreach (var id in ids)
    await buffer.WriteAsync(new Reading(id, id == 102 ? now.AddMinutes(-5) : now));
if (buffer.PendingCount != ids.Length || events.Reader.TryPeek(out _))
    throw new InvalidOperationException("Unexpected offline state.");

int attempts = 0;
var pipeline = new ResiliencePipelineBuilder().AddMqttReconnect(new MqttReconnectOptions
{
    MaxAttempts = 2,
    DeviceCount = 1,
    OnReconnectAttempt = retry =>
    {
        Console.WriteLine($"Broker unavailable. Scheduling retry {retry + 1}.");
        return ValueTask.CompletedTask;
    }
}).Build();

await pipeline.ExecuteAsync(async ct =>
{
    // Leave the port closed for the first attempt, then bring the broker online.
    if (++attempts == 2) await broker.StartAsync();
    await publisher.ConnectAsync(Client("publisher"), ct);
}, token);

try
{
    if (attempts != 2) throw new InvalidOperationException("Expected one failed connection.");
    await receiver.ConnectAsync(Client("receiver"), token);
    await receiver.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
        .WithTopicFilter(f => f.WithTopic(topic).WithAtLeastOnceQoS()).Build(), token);
    await buffer.OnConnectivityRestoredAsync().WaitAsync(token);
    var guard = new SequenceGuard(4, TimeSpan.FromMinutes(2));
    SequenceStatus[] expected = [SequenceStatus.First, SequenceStatus.InOrder, SequenceStatus.Gap,
        SequenceStatus.OutOfOrder, SequenceStatus.Duplicate, SequenceStatus.OutOfOrder,
        SequenceStatus.OutsideWindow];
    for (int i = 0; i < ids.Length; i++)
    {
        var item = await events.Reader.ReadAsync(token);
        var result = guard.Observe(item.Id, item.Timestamp, DateTimeOffset.UtcNow);
        Console.WriteLine($"{item.Id} {result.Status} delayed={result.IsDelayed}");
        if (item.Id != ids[i] || result.Status != expected[i] ||
            result.Skipped != (i == 2 ? 2 : 0) || result.IsDelayed != (item.Id == 102))
            throw new InvalidOperationException($"Incorrect delivery at index {i}.");
    }
    if (buffer.PendingCount != 0) throw new InvalidOperationException("Replay incomplete.");
    Console.WriteLine("PASS: MQTT retry, seven deliveries, expected classifications, zero pending.");
}
finally
{
    await broker.StopAsync();
}

record Reading(int Id, DateTimeOffset Timestamp) : ITimestamped;
