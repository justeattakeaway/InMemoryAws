// Translated from behavioral/s3/check_restore_object_tier_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-tier-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectTierOutsideEnumRejected
{
    private const string Check = "restore-object-tier-outside-enum-rejected";
    private const string SchemaMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// RestoreObject's retrieval tier is one of Expedited, Standard or Bulk, matched exactly. An
    /// unknown tier or a lower-cased one is refused and starts no restore; Bulk then starts one.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-tier-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rtier-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "archive/ledger.txt";
        await S3Fidelity.PutArchived(s3, bucket, key, "archived ledger line\n"u8.ToArray());

        var (head, _) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"the archived object reports storage class {Py.Repr(head.StorageClass?.Value)}, not 'GLACIER'");

        foreach (var tier in new[] { "Instant", "bulk" })
        {
            var (status0, code, message) = await S3Fidelity.RestoreRaw(ctx, bucket, key, S3Fidelity.RestoreRequestXml(1, tier));
            Ensure(status0 >= 300, $"the call was expected to be refused but returned HTTP {status0}");
            var got = (code, message);
            Ensure(
                got == ("MalformedXML", SchemaMessage),
                $"RestoreObject with Tier {Py.Repr(tier)} answered {S3Fidelity.Repr(got)}; expected MalformedXML with the schema-validation message");
            var after = await S3Fidelity.RestoreHeader(s3, bucket, key);
            Ensure(after is null, $"a refused restore with Tier {Py.Repr(tier)} still left a Restore header: {Py.Repr(after)}");
        }

        var status = await S3Fidelity.RestoreStatus(s3, bucket, key, 1, "Bulk");
        Ensure(status == 202, $"a Bulk restore of an archived object answered HTTP {status}, not 202");

        // The restore may still be running or already done; either way HeadObject now reports it.
        var restore = await S3Fidelity.RestoreHeader(s3, bucket, key) ?? "";
        Ensure(
            restore.StartsWith("ongoing-request=\"", StringComparison.Ordinal),
            $"after the Bulk restore was accepted the object's Restore header is {Py.Repr(restore)}, expected an ongoing-request record");
    }
}
