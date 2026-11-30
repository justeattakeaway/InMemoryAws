// Translated from behavioral/s3/check_server_access_log_key_format_naming_both_forms_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.server-access-log-key-format-naming-both-forms-rejected</summary>
/// <remarks>The check reads the partition from <c>sts:GetCallerIdentity</c>'s ARN; it is <c>aws</c>.</remarks>
[Category("AwsEvaluationSuite")]
public sealed class ServerAccessLogKeyFormatNamingBothFormsRejected
{
    private const string Check = "server-access-log-key-format-naming-both-forms-rejected";

    /// <summary>
    /// A log key format may name only one of SimplePrefix and PartitionedPrefix: a request with
    /// both is refused and the partitioned format already in force stays exactly as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.server-access-log-key-format-naming-both-forms-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var target = await AclBucket(ctx, "sim2real-lkfdst-", Check);
        var source = await AclBucket(ctx, "sim2real-lkfsrc-", Check);
        ctx.OnCleanup(() => PutLogging(s3, source, null));
        await AllowLogDelivery(ctx, target, source, "server/*");

        // The legal neighbour: the partitioned form on its own is accepted and read back.
        var partitioned = Dict(
            ("TargetBucket", target),
            ("TargetPrefix", "server/"),
            ("TargetObjectKeyFormat", Dict(("PartitionedPrefix", Dict(("PartitionDateSource", "EventTime"))))));
        await PutLogging(s3, source, partitioned);
        var current = await SettledLogging(ctx, source, partitioned);
        Ensure(Py.Equal(current, partitioned), $"the partitioned key format alone read back as {Py.Repr(current)}");

        var both = Dict(
            ("TargetBucket", target),
            ("TargetPrefix", "server/"),
            ("TargetObjectKeyFormat", Dict(("SimplePrefix", Dict()), ("PartitionedPrefix", Dict(("PartitionDateSource", "DeliveryTime"))))));
        var error = await ExpectError(
            () => PutLogging(s3, source, both),
            "the request was accepted although it names two key formats: {}");
        var got = ((int)error.StatusCode, error.Code, error.Message);
        Ensure(
            got == (400, "MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a key format naming both forms was answered ({got.Item1}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");

        var after = await LoggingEnabled(ctx, source);
        Ensure(Py.Equal(after, partitioned), $"the refused request changed the stored logging configuration to {Py.Repr(after)}");
    }
}
