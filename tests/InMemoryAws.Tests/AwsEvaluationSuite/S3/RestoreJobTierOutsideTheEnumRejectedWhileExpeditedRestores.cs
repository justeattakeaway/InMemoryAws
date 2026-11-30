// Translated from behavioral/s3/check_restore_job_tier_outside_the_enum_rejected_while_expedited_restores.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-job-tier-outside-the-enum-rejected-while-expedited-restores</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreJobTierOutsideTheEnumRejectedWhileExpeditedRestores
{
    private const string Check = "restore-job-tier-outside-the-enum-rejected-while-expedited-restores";
    private const double RestoreWaitS = 900;
    private const string SchemaMessage = "The XML you provided was not well-formed or did not validate against our published schema";
    private static readonly byte[] Payload = "flexible retrieval archive, tier enum\n"u8.ToArray();
    private static readonly (string?, string?) ArchivedRead = ("InvalidObjectState", "The operation is not valid for the object's storage class");

    /// <summary>
    /// A restore whose job Tier is outside Standard, Bulk and Expedited is refused and starts
    /// nothing, while the same request with Tier Expedited restores the archived bytes for reading.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-job-tier-outside-the-enum-rejected-while-expedited-restores")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most time_left() - 45 s, about 15 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rjob-");
        const string key = "vault/job-tier.txt";
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.PutArchived(s3, bucket, key, Payload);

        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"the object was stored as {Py.Repr(head.StorageClass?.Value)}, expected 'GLACIER'");
        Ensure(restore is null, $"a fresh archive already reports a restore: {Py.Repr(restore)}");

        var (refusedStatus, refusedCode, refusedMessage) = await S3Fidelity.RestoreRaw(ctx, bucket, key, S3Fidelity.RestoreRequestXml(1, "Instant"));
        Ensure(refusedStatus >= 300, $"expected a refusal, but the call succeeded: HTTP {refusedStatus}");
        var got = (refusedCode, refusedMessage);
        Ensure(got == ("MalformedXML", SchemaMessage), $"a restore with job Tier 'Instant' was refused with {S3Fidelity.Repr(got)}");

        var after = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(after is null, $"the refused restore still started one: x-amz-restore is {Py.Repr(after)}");
        got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, key), "expected a refusal, but the call succeeded");
        Ensure(got == ArchivedRead, $"reading the still-archived object gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(ArchivedRead)}");

        var status = await S3Fidelity.RestoreStatus(s3, bucket, key, 1, "Expedited");
        Ensure(status == 202, $"the first restore with job Tier 'Expedited' answered {status}, not 202");

        var budgetS = Math.Max(10.0, Math.Min(RestoreWaitS, ctx.TimeLeftSeconds - 45.0));
        var clock = FidelityTime.StartNew();
        string current;
        while (true)
        {
            current = await S3Fidelity.RestoreHeader(s3, bucket, key) ?? "";
            if (current.Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
            {
                break;
            }

            Ensure(current == "ongoing-request=\"true\"", $"while restoring, x-amz-restore read {Py.Repr(current)}");
            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"the expedited restore did not finish in {budgetS:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(current.Contains("expiry-date=", StringComparison.Ordinal), $"a finished restore names no expiry: {Py.Repr(current)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual(Payload), $"the restored object read back {Py.Repr(body)}, expected {Py.Repr(Payload)}");
    }
}
