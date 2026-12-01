// Translated from behavioral/s3/check_server_access_log_partitioned_key_format_round_trips_through_each_form.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.server-access-log-partitioned-key-format-round-trips-through-each-form</summary>
/// <remarks>The check reads the partition from <c>sts:GetCallerIdentity</c>'s ARN; it is <c>aws</c>.</remarks>
[Category("AwsEvaluationSuite")]
public sealed class ServerAccessLogPartitionedKeyFormatRoundTripsThroughEachForm
{
    private const string Check = "server-access-log-partitioned-key-format-round-trips-through-each-form";

    /// <summary>
    /// A log key format moves from partitioned by event time, to delivery time, to the simple form
    /// and off again; each read returns exactly the format last written and nothing of the one before.
    /// </summary>
    [Test]
    [DisplayName("s3.server-access-log-partitioned-key-format-round-trips-through-each-form")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var sink = await AclBucket(ctx, "sim2real-logsink-", Check);
        var origin = await AclBucket(ctx, "sim2real-logsrc-", Check);
        ctx.OnCleanup(() => PutLogging(s3, origin, null));
        await AllowLogDelivery(ctx, sink, origin, "access/*", "ServerAccessLogDelivery");

        var byEvent = Enabled(sink, Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "EventTime")))));
        await PutLogging(s3, origin, byEvent);
        var seen = await SettledLogging(ctx, origin, byEvent);
        Ensure(Py.Equal(seen, byEvent), $"after enabling event-time partitions the read gave {Py.Repr(seen)}");

        var byDelivery = Enabled(sink, Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "DeliveryTime")))));
        await PutLogging(s3, origin, byDelivery);
        seen = await SettledLogging(ctx, origin, byDelivery);
        Ensure(Py.Equal(seen, byDelivery), $"after switching to delivery-time partitions the read gave {Py.Repr(seen)}");

        var simple = Enabled(sink, Dict(("SimplePrefix", Dict())));
        await PutLogging(s3, origin, simple);
        seen = await SettledLogging(ctx, origin, simple);
        Ensure(Py.Equal(seen, simple), $"after switching to the simple key format the read gave {Py.Repr(seen)}");

        await PutLogging(s3, origin, null);
        seen = await SettledLogging(ctx, origin, null);
        Ensure(seen is null, $"after switching logging off the read still carried {Py.Repr(seen)}");
    }

    private static Dictionary<string, object?> Enabled(string sink, Dictionary<string, object?> keyFormat) =>
        Dict(("TargetBucket", sink), ("TargetPrefix", "access/"), ("TargetObjectKeyFormat", keyFormat));
}
