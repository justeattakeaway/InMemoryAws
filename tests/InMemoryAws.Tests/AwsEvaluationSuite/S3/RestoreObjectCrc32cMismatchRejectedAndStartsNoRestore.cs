// Translated from behavioral/s3/check_restore_object_crc32c_mismatch_rejected_and_starts_no_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-crc32c-mismatch-rejected-and-starts-no-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectCrc32cMismatchRejectedAndStartsNoRestore
{
    private const string Check = "restore-object-crc32c-mismatch-rejected-and-starts-no-restore";

    /// <summary>
    /// RestoreObject on a GLACIER object whose CRC32C does not match its body is refused with
    /// BadDigest and starts no restore; the same request with a true CRC32C starts one.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-crc32c-mismatch-rejected-and-starts-no-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rstc32c-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "cold/report-2019.csv";
        await S3Fidelity.PutArchived(s3, bucket, key, "year,total\n2019,1200\n"u8.ToArray());
        var (head, headRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"the archived object reports StorageClass {Py.Repr(head.StorageClass?.Value)}");
        Ensure(headRestore is null, $"a fresh GLACIER object already reports Restore {Py.Repr(headRestore)}");

        // _corrupt_crc32c: the before-sign hook swaps the CRC32C header for its complement.
        var (status, code, message) = await S3Fidelity.RestoreWithChecksum(
            ctx, bucket, key, S3Fidelity.RestoreRequestXml(1, "Bulk"), "CRC32C", body =>
            {
                var crc = Convert.FromBase64String(S3Fidelity.AnnotationChecksum("CRC32C", body));
                return Convert.ToBase64String([.. crc.Select(b => (byte)~b)]);
            });
        Ensure(status >= 300, $"the call was expected to fail but returned HTTP {status}");
        Ensure(code == "BadDigest", $"RestoreObject with a wrong CRC32C answered code {Py.Repr(code)}, expected BadDigest");
        const string want = "The CRC32C you specified did not match the calculated checksum.";
        Ensure(message == want, $"RestoreObject with a wrong CRC32C answered message {Py.Repr(message)}, expected {Py.Repr(want)}");
        var after = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(after is null, $"the refused RestoreObject still started a restore: Restore={Py.Repr(after)}");

        var started = await S3Fidelity.RestoreStatus(s3, bucket, key, 1, "Bulk", "CRC32C");
        Ensure(started == 202, $"RestoreObject with a true CRC32C answered HTTP {started}, expected 202");
        var state = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(
            state is not null && state.StartsWith("ongoing-request=", StringComparison.Ordinal),
            $"after the accepted RestoreObject, HeadObject reports Restore={Py.Repr(state)}, expected a restore record");
    }
}
