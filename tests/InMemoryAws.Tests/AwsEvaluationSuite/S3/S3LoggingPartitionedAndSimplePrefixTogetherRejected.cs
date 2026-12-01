// Translated from behavioral/s3/check_s3_logging_partitioned_and_simple_prefix_together_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-logging-partitioned-and-simple-prefix-together-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LoggingPartitionedAndSimplePrefixTogetherRejected
{
    private const string Check = "s3-logging-partitioned-and-simple-prefix-together-rejected";
    private static readonly (string?, string?) Malformed =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// Server access logging accepts a PartitionedPrefix key format and reads it back, but refuses
    /// one TargetObjectKeyFormat naming both PartitionedPrefix and SimplePrefix, keeping the old one.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_TargetObjectKeyFormat.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-logging-partitioned-and-simple-prefix-together-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var target = await AclBucket(ctx, "sim2real-logdest-", Check);
        var source = await AclBucket(ctx, "sim2real-logsrc-", Check);
        await AllowLogDelivery(ctx, target, source, "access/*");
        ctx.OnCleanup(() => PutLogging(s3, source, null));
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 6));

        var delivery = Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "DeliveryTime"))));
        await PutLogging(s3, source, Enabled(target, delivery));
        var got = await KeyFormat(ctx, source, delivery, budget);
        Ensure(Py.Equal(got, delivery), $"GetBucketLogging key format {Py.Repr(got)}, expected {Py.Repr(delivery)}");

        var refused = new (string Label, Dictionary<string, object?> KeyFormat)[]
        {
            ("both formats", Dict(("SimplePrefix", Dict()), ("PartitionedPrefix", Dict(("PartitionDateSource", "EventTime"))))),
            ("an unknown date source", Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "ArrivalTime"))))),
        };
        foreach (var (label, keyFormat) in refused)
        {
            var err = await ErrorPair(
                () => PutLogging(s3, source, Enabled(target, keyFormat)),
                "the logging configuration was accepted, answering {}");
            Ensure(err == Malformed, $"{label} answered {Repr(err)}, expected {Repr(Malformed)}");
            var kept = await LoggingEnabled(ctx, source) ?? new Dictionary<string, object?>();
            Ensure(
                Py.Equal(kept.GetValueOrDefault("TargetObjectKeyFormat"), delivery),
                $"after refusing {label} the key format reads {Py.Repr(kept.GetValueOrDefault("TargetObjectKeyFormat"))}, expected the earlier {Py.Repr(delivery)}");
            Ensure(kept.GetValueOrDefault("TargetBucket") as string == target, "the refused request changed the target bucket");
        }

        // The legal neighbours of each refused body are accepted on their own.
        foreach (var keyFormat in new[] { Dict(("SimplePrefix", Dict())), Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "EventTime")))) })
        {
            await PutLogging(s3, source, Enabled(target, keyFormat));
            got = await KeyFormat(ctx, source, keyFormat, budget);
            Ensure(Py.Equal(got, keyFormat), $"GetBucketLogging key format {Py.Repr(got)}, expected {Py.Repr(keyFormat)}");
        }
    }

    private static Dictionary<string, object?> Enabled(string target, Dictionary<string, object?> keyFormat) =>
        Dict(("TargetBucket", target), ("TargetPrefix", "access/"), ("TargetObjectKeyFormat", keyFormat));

    /// <summary><c>_key_format</c>: GetBucketLogging's TargetObjectKeyFormat, polled until it equals <paramref name="want"/>.</summary>
    private static async Task<object?> KeyFormat(FidelityContext ctx, string source, Dictionary<string, object?> want, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var format = (await LoggingEnabled(ctx, source))?.GetValueOrDefault("TargetObjectKeyFormat");
            if (Py.Equal(format, want) || clock.Elapsed.TotalSeconds > budgetS)
            {
                return format;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
