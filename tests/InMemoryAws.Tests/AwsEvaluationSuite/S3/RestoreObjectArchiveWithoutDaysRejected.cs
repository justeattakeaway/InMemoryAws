// Translated from behavioral/s3/check_restore_object_archive_without_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-archive-without-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectArchiveWithoutDaysRejected
{
    private const string Check = "restore-object-archive-without-days-rejected";
    private const string Key = "archive/ledger-2019.csv";
    private static readonly byte[] Body = "period,total\n2019-q4,4410\n"u8.ToArray();
    private static readonly (string?, string?) Refused = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");
    private static readonly (string?, string?) Archived = ("InvalidObjectState", "The operation is not valid for the object's storage class");

    /// <summary>
    /// RestoreObject on a GLACIER object with no Days is refused and starts no restore, while the
    /// same request carrying Days=1 is accepted and marks the restore as ongoing.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-archive-without-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-nodays-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.PutArchived(s3, bucket, Key, Body);
        var (head, _) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"the archived object reports storage class {Py.Repr(head.StorageClass?.Value)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.RestoreStatus(s3, bucket, Key, days: null, "Bulk"), "the request was accepted");
        Ensure(got == Refused, $"a restore with no Days gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refused)}");

        var restore = await S3Fidelity.RestoreHeader(s3, bucket, Key);
        Ensure(restore is null, $"the refused restore left a Restore header {Py.Repr(restore)}");
        var read = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), "the request was accepted");
        Ensure(read == Archived, $"reading the still-archived object gave {S3Fidelity.Repr(read)}, expected {S3Fidelity.Repr(Archived)}");

        var status = await S3Fidelity.RestoreStatus(s3, bucket, Key, 1, "Bulk");
        Ensure(status == 202, $"the restore carrying Days=1 answered HTTP {status}, expected 202");
        restore = await S3Fidelity.RestoreHeader(s3, bucket, Key);
        Ensure(restore == "ongoing-request=\"true\"", $"after the accepted restore HeadObject reports Restore={Py.Repr(restore)}");
    }
}
