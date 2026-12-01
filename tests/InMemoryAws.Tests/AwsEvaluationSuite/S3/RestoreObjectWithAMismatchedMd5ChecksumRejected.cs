// Translated from behavioral/s3/check_restore_object_with_a_mismatched_md5_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-with-a-mismatched-md5-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectWithAMismatchedMd5ChecksumRejected
{
    private const string Check = "restore-object-with-a-mismatched-md5-checksum-rejected";
    private static readonly byte[] RestoreXml = S3Fidelity.RestoreRequestXml(1, "Standard");

    /// <summary>
    /// RestoreObject sent with ChecksumAlgorithm MD5 checks x-amz-checksum-md5 against its body: a
    /// wrong digest is refused with BadDigest and starts no restore; the true digest starts one.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-with-a-mismatched-md5-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstmd5-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "archive/quarter-3-close.txt";
        await S3Fidelity.PutArchived(s3, bucket, key, "quarter three closing balances: 18 ledgers reconciled\n"u8.ToArray());
        var (before, beforeRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(before.StorageClass?.Value == "GLACIER", $"the archived object reports StorageClass={Py.Repr(before.StorageClass?.Value)}");
        Ensure(beforeRestore is null, $"a fresh archived object already shows {Py.Repr(beforeRestore)}");

        // The restorer's before-sign hook stamps x-amz-sdk-checksum-algorithm MD5 and this digest.
        var (status, code, message) = await S3Fidelity.RestoreWithChecksum(
            ctx, bucket, key, RestoreXml, "MD5", body => S3Fidelity.AnnotationChecksum("MD5", [.. body, (byte)' ']));
        const string context = "a RestoreObject whose x-amz-checksum-md5 is not its body's MD5";
        Ensure(status >= 300, $"{context} was accepted, expected BadDigest: HTTP {status}");
        Ensure(
            (code, message) == ("BadDigest", "The MD5 you specified did not match the calculated checksum."),
            $"{context} answered ({Py.Repr(code)}, {Py.Repr(message)}), want ('BadDigest', 'The MD5 you specified did not match the calculated checksum.')");
        var afterRefusal = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(afterRefusal is null, $"the refused restore still started one: HeadObject shows {Py.Repr(afterRefusal)}");

        var (accepted, _, _) = await S3Fidelity.RestoreWithChecksum(
            ctx, bucket, key, RestoreXml, "MD5", body => S3Fidelity.AnnotationChecksum("MD5", body));
        Ensure(accepted == 202, $"the restore carrying its body's true MD5 answered HTTP {accepted}");

        var restore = await S3Fidelity.RestoreHeader(s3, bucket, key) ?? "";
        Ensure(
            restore.StartsWith("ongoing-request=\"true\"", StringComparison.Ordinal) || restore.StartsWith("ongoing-request=\"false\"", StringComparison.Ordinal),
            $"after the accepted restore HeadObject shows Restore={Py.Repr(restore)}");
    }
}
