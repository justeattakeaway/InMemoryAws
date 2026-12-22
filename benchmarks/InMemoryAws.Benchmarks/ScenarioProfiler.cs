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
        var dynamo = new DynamoDbScenarioBenchmarks();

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
            ["ddb-raw-create"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_CreateCloudAndTable),
            ["ddb-raw-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_GetItem),
            ["ddb-raw-put"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_PutItem),
            ["ddb-raw-update"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_UpdateItem),
            ["ddb-raw-query"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_Query),
            ["ddb-raw-scan"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_Scan),
            ["ddb-raw-batch-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_BatchGetItem),
            ["ddb-raw-batch-write"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_BatchWriteItem),
            ["ddb-raw-tx-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_TransactGetItems),
            ["ddb-raw-tx-write"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Raw_TransactWriteItems),
            ["ddb-sdk-create"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_CreateCloudAndTable),
            ["ddb-sdk-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_GetItem),
            ["ddb-sdk-put"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_PutItem),
            ["ddb-sdk-update"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_UpdateItem),
            ["ddb-sdk-query"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_Query),
            ["ddb-sdk-scan"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_Scan),
            ["ddb-sdk-batch-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_BatchGetItem),
            ["ddb-sdk-batch-write"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_BatchWriteItem),
            ["ddb-sdk-tx-get"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_TransactGetItems),
            ["ddb-sdk-tx-write"] = (dynamo.SetupAsync, dynamo.Cleanup, dynamo.Sdk_TransactWriteItems),
        };

        if (string.Equals(scenario, "ddb-all", StringComparison.OrdinalIgnoreCase))
        {
            await dynamo.SetupAsync();
            try
            {
                var ddbKeys = runners.Keys.Where(k => k.StartsWith("ddb-", StringComparison.Ordinal)).ToList();
                var allocProfile = args.Any(a => string.Equals(a, "--alloc-types", StringComparison.OrdinalIgnoreCase));
                foreach (var key in ddbKeys)
                {
                    await RunSingleAsync(key, runners[key].Step, iterations, allocProfile);
                }
            }
            finally
            {
                dynamo.Cleanup();
            }

            return 0;
        }

        if (!runners.TryGetValue(scenario, out var target))
        {
            await Console.Error.WriteLineAsync($"Unknown scenario '{scenario}'. Available: {string.Join(", ", runners.Keys)}");
            return 1;
        }

        await target.Setup();
        try
        {
            var allocProfile = args.Any(a => string.Equals(a, "--alloc-types", StringComparison.OrdinalIgnoreCase));
            await RunSingleAsync(scenario, target.Step, iterations, allocProfile);
        }
        finally
        {
            target.Cleanup();
        }

        return 0;
    }

    private static async Task RunSingleAsync(string name, Func<Task> step, int iterations, bool allocProfile)
    {
        var warmup = Math.Min(500, Math.Max(50, iterations / 10));
        for (var i = 0; i < warmup; i++)
        {
            await step();
        }

        using var listener = allocProfile ? new AllocationEventListener() : null;
        var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            await step();
        }

        sw.Stop();
        var allocAfter = GC.GetTotalAllocatedBytes(precise: true);

        var usPerOp = sw.Elapsed.TotalMicroseconds / iterations;
        var bytesPerOp = (allocAfter - allocBefore) / (double)iterations;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name,-22} {iterations,6} ops in {sw.Elapsed.TotalMilliseconds,7:F1} ms ({usPerOp,7:F2} us/op, {bytesPerOp,9:F0} B/op)"));

        if (listener is not null)
        {
            foreach (var (typeName, bytes) in listener.TopTypes(12))
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"    {bytes / (double)iterations,8:F0} B/op  {typeName}"));
            }
        }
    }

    private sealed class AllocationEventListener : System.Diagnostics.Tracing.EventListener
    {
        private readonly Dictionary<string, long> _byType = new(StringComparer.Ordinal);
        private readonly object _lock = new();

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource eventSource)
        {
            if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
            {
                // GCKeyword (0x1) at Verbose emits GCAllocationTick (event 10, ~100 KB sampling).
                EnableEvents(eventSource, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
            }
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs eventData)
        {
            if (eventData.EventId == 10 && eventData.Payload is { Count: >= 6 })
            {
                var bytes = Convert.ToInt64(eventData.Payload[3], CultureInfo.InvariantCulture);
                var typeName = eventData.Payload[5]?.ToString() ?? "<unknown>";
                lock (_lock)
                {
                    _byType[typeName] = (_byType.TryGetValue(typeName, out var existing) ? existing : 0) + bytes;
                }
            }
        }

        public List<(string TypeName, long Bytes)> TopTypes(int count)
        {
            lock (_lock)
            {
                return _byType.OrderByDescending(e => e.Value).Take(count).Select(e => (e.Key, e.Value)).ToList();
            }
        }
    }
}
