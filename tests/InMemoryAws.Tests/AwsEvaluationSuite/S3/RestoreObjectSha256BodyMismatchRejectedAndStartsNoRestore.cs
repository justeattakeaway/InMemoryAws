// Translated from behavioral/s3/check_restore_object_sha256_body_mismatch_rejected_and_starts_no_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-sha256-body-mismatch-rejected-and-starts-no-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectSha256BodyMismatchRejectedAndStartsNoRestore
{
    private const string Check = "restore-object-sha256-body-mismatch-rejected-and-starts-no-restore";
    private static readonly string Wrong = Convert.ToBase64String(SHA256.HashData("some other restore request"u8));

    /// <summary>
    /// RestoreObject whose x-amz-checksum-sha256 does not match its XML body is refused with
    /// BadDigest and leaves the GLACIER object unrestored; the true body SHA256 starts the restore.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-sha256-body-mismatch-rejected-and-starts-no-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstsha-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string control = "vault/control.txt", target = "vault/target.txt";
        foreach (var key in new[] { control, target })
        {
            await S3Fidelity.PutArchived(s3, bucket, key, System.Text.Encoding.UTF8.GetBytes($"archived {key}"));
        }

        // Bulk keeps the restore ongoing for hours, so no copy becomes available within the check.
        var started = await S3Fidelity.RestoreStatus(s3, bucket, control, 1, "Bulk", "SHA256");
        Ensure(started == 202, $"the control restore answered {started}, expected 202");

        var replaced = new List<string?>();
        var (status, code, message) = await S3Fidelity.RestoreWithChecksum(ctx, bucket, target, S3Fidelity.RestoreRequestXml(1, "Bulk"), "SHA256", body =>
        {
            replaced.Add(S3Fidelity.AnnotationChecksum("SHA256", body));
            return Wrong;
        });
        Ensure(
            replaced.Count > 0 && replaced[^1] is { } original && original != Wrong,
            $"the request carried no SDK-computed x-amz-checksum-sha256 to replace: {Py.Repr(replaced)}");
        Ensure(
            (status, code, message) == (400, "BadDigest", "The SHA256 you specified did not match the calculated checksum."),
            $"a mismatched RestoreObject body SHA256 was answered ({status}, {Py.Repr(code)}, {Py.Repr(message)})");

        var (untouched, untouchedRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, target);
        Ensure(untouchedRestore is null, $"the refused restore still left x-amz-restore {Py.Repr(untouchedRestore)} on the object");
        Ensure(untouched.StorageClass?.Value == "GLACIER", $"the target's StorageClass is {Py.Repr(untouched.StorageClass?.Value)}, expected 'GLACIER'");

        var retried = await S3Fidelity.RestoreStatus(s3, bucket, target, 1, "Bulk", "SHA256");
        Ensure(retried == 202, $"the corrected restore answered {retried}, expected 202");
        foreach (var key in new[] { control, target })
        {
            var restore = await S3Fidelity.RestoreHeader(s3, bucket, key);
            Ensure(
                restore == "ongoing-request=\"true\"",
                $"{key} reports x-amz-restore {Py.Repr(restore)} after an accepted Bulk restore, expected an ongoing restore");
        }
    }
}
