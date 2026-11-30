// Translated from behavioral/s3/check_server_access_log_partition_date_source_outside_its_values_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.server-access-log-partition-date-source-outside-its-values-rejected</summary>
/// <remarks>The check reads the partition from <c>sts:GetCallerIdentity</c>'s ARN; it is <c>aws</c>.</remarks>
[Category("AwsEvaluationSuite")]
public sealed class ServerAccessLogPartitionDateSourceOutsideItsValuesRejected
{
    private const string Check = "server-access-log-partition-date-source-outside-its-values-rejected";

    /// <summary>
    /// PartitionDateSource takes only EventTime or DeliveryTime: any other value is refused and
    /// the delivery-time partitioning already configured is left untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.server-access-log-partition-date-source-outside-its-values-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var store = await AclBucket(ctx, "sim2real-pdsdst-", Check);
        var watched = await AclBucket(ctx, "sim2real-pdssrc-", Check);
        ctx.OnCleanup(() => PutLogging(s3, watched, null));
        await AllowLogDelivery(ctx, store, watched, "requests/*");

        // DeliveryTime is the legal neighbour of the refused value.
        var delivery = Dict(
            ("TargetBucket", store),
            ("TargetPrefix", "requests/"),
            ("TargetObjectKeyFormat", Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "DeliveryTime"))))));
        await PutLogging(s3, watched, delivery);
        var block = await SettledLogging(ctx, watched, delivery);
        Ensure(Py.Equal(block, delivery), $"delivery-time partitioning read back as {Py.Repr(block)}");

        var unknown = Dict(
            ("TargetBucket", store),
            ("TargetPrefix", "requests/"),
            ("TargetObjectKeyFormat", Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "ArrivalTime"))))));
        var error = await ExpectError(
            () => PutLogging(s3, watched, unknown),
            "an unknown partition date source was accepted: {}");
        var got = ((int)error.StatusCode, error.Code, error.Message);
        Ensure(
            got == (400, "MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"PartitionDateSource ArrivalTime was answered ({got.Item1}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");

        var kept = await LoggingEnabled(ctx, watched);
        Ensure(Py.Equal(kept, delivery), $"after the refusal the logging configuration reads {Py.Repr(kept)}");
    }
}
