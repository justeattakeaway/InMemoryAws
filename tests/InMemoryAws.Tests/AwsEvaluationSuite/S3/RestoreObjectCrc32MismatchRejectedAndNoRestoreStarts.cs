// Translated from behavioral/s3/check_restore_object_crc32_mismatch_rejected_and_no_restore_starts.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-crc32-mismatch-rejected-and-no-restore-starts</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class RestoreObjectCrc32MismatchRejectedAndNoRestoreStarts
{
    /// <summary>
    /// RestoreObject whose x-amz-checksum-crc32 does not match its request body is refused with
    /// BadDigest and starts no restore; the same request with its true CRC32 is accepted with 202.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-crc32-mismatch-rejected-and-no-restore-starts")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstcrc-");

        const string key = "cold/journal.txt";
        await S3Fidelity.PutArchived(s3, bucket, key, "archived journal entry"u8.ToArray());
        var (before, beforeRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(before.StorageClass?.Value == "GLACIER", $"the archived object reports StorageClass={Py.Repr(before.StorageClass?.Value)}");
        Ensure(beforeRestore is null, $"a fresh archived object already reports Restore={Py.Repr(beforeRestore)}");

        // The before-sign hook swaps the CRC32 the SDK computed over the restore body for this one.
        var wrong = S3Fidelity.AnnotationChecksum("CRC32", "a different body"u8.ToArray());
        var (status, code, message) = await S3Fidelity.RestoreWithChecksum(ctx, bucket, key, S3Fidelity.RestoreRequestXml(1, "Bulk"), "CRC32", _ => wrong);
        Ensure(status >= 300, $"expected the call to be refused, but it succeeded: HTTP {status}");
        Ensure(code == "BadDigest", $"a restore with a mismatched CRC32 was refused with code {Py.Repr(code)}");
        Ensure(
            message == "The CRC32 you specified did not match the calculated checksum.",
            $"a restore with a mismatched CRC32 was refused with message {Py.Repr(message)}");
        var afterRefusal = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(afterRefusal is null, $"the refused restore left Restore={Py.Repr(afterRefusal)} on the object");

        var accepted = await S3Fidelity.RestoreStatus(s3, bucket, key, 1, "Bulk", "CRC32");
        Ensure(accepted == 202, $"the first restore with its true CRC32 answered HTTP {accepted}, expected 202");
        var (afterRestore, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(restore is not null && RestoreHeaderPattern().IsMatch(restore), $"after the accepted restore HeadObject reports Restore={Py.Repr(restore)}");
        Ensure(afterRestore.StorageClass?.Value == "GLACIER", $"the restoring object reports StorageClass={Py.Repr(afterRestore.StorageClass?.Value)}");
    }

    [GeneratedRegex("^ongoing-request=\"(true|false)\"(, expiry-date=\"[^\"]+\")?$")]
    private static partial Regex RestoreHeaderPattern();
}
