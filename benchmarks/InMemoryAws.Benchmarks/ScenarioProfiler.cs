using System.Diagnostics;

namespace InMemoryAws.Benchmarks;

/// <summary>
/// Runs one SQS/SNS scenario in a tight loop after warmup, so EventPipe (<c>DOTNET_EnableEventPipe=1</c>
/// or <c>dotnet-trace</c>) captures clean CPU and allocation profiles without BenchmarkDotNet harness noise.
/// </summary>
internal static class ScenarioProfiler
{
    public static async Task<int> RunAsync(string[] args)
    {
        var scenario = args.Length > 1 ? args[1] : "all";
        var iterations = args.Length > 2 && int.TryParse(args[2], CultureInfo.InvariantCulture, out var n) ? n : 5000;

        var scenarios = new SqsSnsScenarioBenchmarks();
        var layers = new SqsSnsLayerBenchmarks();

        var runners = new Dictionary<string, (Func<Task> Setup, Action Cleanup, Func<Task> Step)>(StringComparer.OrdinalIgnoreCase)
        {
            ["sqs-standard"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.SqsStandard_SendReceiveDelete),
            ["sqs-batch10"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.SqsStandard_Batch10_SendReceiveDelete),
            ["sqs-fifo"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.SqsFifo_SendReceiveDelete),
            ["sns-publish"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.Sns_Publish_NoSubscribers),
            ["sns-envelope"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.Sns_FanOutToSqs_Envelope),
            ["sns-raw"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.Sns_FanOutToSqs_Raw),
            ["sns-filtered"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.Sns_FanOutToSqs_Filtered),
            ["sns-batch10"] = (scenarios.SetupAsync, scenarios.Cleanup, scenarios.Sns_PublishBatch10_FanOutToSqs_Raw),
            ["layer-sqs-full"] = (layers.SetupAsync, layers.Cleanup, layers.SqsRoundTrip_Full),
            ["layer-sqs-full-signed"] = (layers.SetupAsync, layers.Cleanup, layers.SqsRoundTrip_Full_Signed),
            ["layer-sqs-sdk"] = (layers.SetupAsync, layers.Cleanup, layers.SqsRoundTrip_SdkOnly),
            ["layer-sqs-sdk-signed"] = (layers.SetupAsync, layers.Cleanup, layers.SqsRoundTrip_SdkOnly_Signed),
            ["layer-sqs-inmem"] = (layers.SetupAsync, layers.Cleanup, layers.SqsRoundTrip_InMemoryAwsOnly),
            ["layer-sns-full"] = (layers.SetupAsync, layers.Cleanup, layers.SnsPublish_Full),
            ["layer-sns-sdk"] = (layers.SetupAsync, layers.Cleanup, layers.SnsPublish_SdkOnly),
            ["layer-sns-inmem"] = (layers.SetupAsync, layers.Cleanup, layers.SnsPublish_InMemoryAwsOnly),
        };

        if (!runners.TryGetValue(scenario, out var target))
        {
            await Console.Error.WriteLineAsync($"Unknown scenario '{scenario}'. Available: {string.Join(", ", runners.Keys)}");
            return 1;
        }

        await target.Setup();
        try
        {
            var warmup = Math.Min(500, Math.Max(50, iterations / 10));
            for (var i = 0; i < warmup; i++)
            {
                await target.Step();
            }

            var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++)
            {
                await target.Step();
            }

            sw.Stop();
            var allocAfter = GC.GetTotalAllocatedBytes(precise: true);

            var usPerOp = sw.Elapsed.TotalMicroseconds / iterations;
            var bytesPerOp = (allocAfter - allocBefore) / (double)iterations;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{scenario}: {iterations} ops in {sw.Elapsed.TotalMilliseconds:F1} ms ({usPerOp:F2} us/op, {bytesPerOp / 1024.0:F2} KB/op)"));
        }
        finally
        {
            target.Cleanup();
        }

        return 0;
    }
}
