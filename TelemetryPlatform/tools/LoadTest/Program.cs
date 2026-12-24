using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelemetryPlatform.Application.Metrics;
using TelemetryPlatform.Domain.ValueObjects;
using TelemetryPlatform.Infrastructure;
using TelemetryPlatform.Infrastructure.Channels;
using TelemetryPlatform.Infrastructure.Persistence.Postgres;

// Pushes N packets/s for M seconds through the same channel → worker → anomaly
// detection → SignalR broadcast path the API uses (no database, no connected clients)
// and prints ingest rate, latency percentiles, channel depth and drops.
//
//   dotnet run -c Release --project tools/LoadTest -- --rate 1000 --seconds 30

var opts = LoadTestOptions.Parse(args);
if (opts is null) return 1;

var builder = Host.CreateApplicationBuilder(Array.Empty<string>());
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning);
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Worker:BroadcastSampleRate"] = "10",
    ["Worker:MetricsLogIntervalSeconds"] = "3600",
    ["TelemetryChannel:Capacity"] = "8192",
});

builder.Services.AddSignalR();
builder.Services.AddTelemetryPipeline(builder.Configuration);
builder.Services.AddTelemetryPersistence(new DatabaseConnectionInfo(null, null, null));

using var host = builder.Build();
await host.StartAsync();

var channel = host.Services.GetRequiredService<TelemetryChannelSingleton>();
var metrics = host.Services.GetRequiredService<PipelineMetrics>();

Console.WriteLine($"LoadTest: {opts.Rate:N0} packets/s for {opts.Seconds} s ({opts.Sensors} sensors, {opts.Warmup} s warm-up not counted)");
Console.WriteLine($"Machine: {Environment.ProcessorCount} logical CPUs, {RuntimeInformation.OSDescription.Trim()}, {RuntimeInformation.FrameworkDescription}");
Console.WriteLine();
Console.WriteLine("  sec   ingest/s  processed/s   p50 ms   p95 ms   p99 ms   max ms  depth  dropped");

using var cts = new CancellationTokenSource();
int totalSeconds = opts.Warmup + opts.Seconds;
long sent = 0;

var producer = new Thread(() =>
{
    var rng = new Random(42);
    var sw = Stopwatch.StartNew();
    while (!cts.IsCancellationRequested)
    {
        long target = (long)(sw.Elapsed.TotalSeconds * opts.Rate);
        while (sent < target)
        {
            short sensor = (short)(sent % opts.Sensors);
            double t = sent / (double)opts.Rate;
            double value = 2000 + 500 * Math.Sin(2 * Math.PI * 0.1 * t + sensor) + (rng.NextDouble() - 0.5) * 60;
            short flags = 0;
            if (rng.NextDouble() < 0.003) { value = 3600 + rng.NextDouble() * 400; flags = 1; }

            channel.TryWrite(TelemetryPoint.Now(sensor, value, flags));
            sent++;
        }
        Thread.Sleep(1);
    }
}) { IsBackground = true, Name = "producer", Priority = ThreadPriority.AboveNormal };

var all = new List<double>(opts.Rate * opts.Seconds);
long lastWritten = 0, lastProcessed = 0;
long writtenAtStart = 0, processedAtStart = 0, droppedAtStart = 0;
var clock = Stopwatch.StartNew();
long lastTick = clock.ElapsedTicks;

producer.Start();
metrics.TakeWindow(); // discard anything before the first second

for (int second = 1; second <= totalSeconds; second++)
{
    await Task.Delay(TimeSpan.FromSeconds(second) - clock.Elapsed);

    long nowTicks = clock.ElapsedTicks;
    double dt = (nowTicks - lastTick) / (double)Stopwatch.Frequency;
    lastTick = nowTicks;

    var window = metrics.TakeWindow();
    long written = channel.TotalWritten;
    long processed = metrics.ProcessedTotal;
    bool counted = second > opts.Warmup;

    if (second == opts.Warmup)
    {
        writtenAtStart = written; processedAtStart = processed; droppedAtStart = channel.TotalDropped;
    }
    if (counted) all.AddRange(window);

    var s = LatencyStats.FromSamples(window);
    Console.WriteLine(
        $"{(counted ? " " : "w")}{second,4} {(written - lastWritten) / dt,10:N0} {(processed - lastProcessed) / dt,12:N0} " +
        $"{s.P50Ms,8:F3} {s.P95Ms,8:F3} {s.P99Ms,8:F3} {s.MaxMs,8:F2} {channel.ApproximateCount,6} {channel.TotalDropped,8:N0}");

    lastWritten = written;
    lastProcessed = processed;
}

cts.Cancel();
producer.Join();
await host.StopAsync();

var total = LatencyStats.FromSamples(all.ToArray());
double measured = opts.Seconds;
Console.WriteLine();
Console.WriteLine("Summary (excluding warm-up)");
Console.WriteLine($"  target rate        : {opts.Rate:N0} packets/s");
Console.WriteLine($"  ingest rate        : {(channel.TotalWritten - writtenAtStart) / measured:N0} packets/s (approx., includes the final partial second)");
Console.WriteLine($"  processed          : {(metrics.ProcessedTotal - processedAtStart):N0} points");
Console.WriteLine($"  dropped            : {channel.TotalDropped - droppedAtStart:N0}");
Console.WriteLine($"  latency samples    : {total.Count:N0}");
Console.WriteLine($"  latency p50/p95/p99: {total.P50Ms:F3} / {total.P95Ms:F3} / {total.P99Ms:F3} ms (max {total.MaxMs:F2} ms)");
Console.WriteLine("  latency = channel enqueue → anomaly detection → SignalR broadcast dispatch (no network hop, no clients)");
return 0;

internal sealed record LoadTestOptions(int Rate, int Seconds, int Sensors, int Warmup)
{
    public static LoadTestOptions? Parse(string[] args)
    {
        int rate = 1000, seconds = 30, sensors = 10, warmup = 3;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a is "-h" or "--help")
            {
                Console.WriteLine("Usage: LoadTest [--rate N] [--seconds M] [--sensors S] [--warmup W]");
                return null;
            }
            if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out int v) || v < 0)
            {
                Console.Error.WriteLine($"Missing or invalid value for {a}");
                return null;
            }
            switch (a)
            {
                case "--rate": rate = Math.Max(1, v); break;
                case "--seconds": seconds = Math.Max(1, v); break;
                case "--sensors": sensors = Math.Clamp(v, 1, 1000); break;
                case "--warmup": warmup = v; break;
                default: Console.Error.WriteLine($"Unknown option {a}"); return null;
            }
            i++;
        }
        return new LoadTestOptions(rate, seconds, sensors, warmup);
    }
}
