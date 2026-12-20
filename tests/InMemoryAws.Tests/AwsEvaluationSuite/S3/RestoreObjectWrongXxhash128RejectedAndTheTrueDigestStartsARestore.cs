// Translated from behavioral/s3/check_restore_object_wrong_xxhash128_rejected_and_the_true_digest_starts_a_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-wrong-xxhash128-rejected-and-the-true-digest-starts-a-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectWrongXxhash128RejectedAndTheTrueDigestStartsARestore
{
    private const string Check = "restore-object-wrong-xxhash128-rejected-and-the-true-digest-starts-a-restore";
    private const string Key = "vault/quarterly-report.txt";

    /// <summary>
    /// RestoreObject checks its request body against the XXHASH128 it is sent: a digest of other
    /// bytes is refused with BadDigest and starts nothing, and the body's true digest starts a restore.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RestoreObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-wrong-xxhash128-rejected-and-the-true-digest-starts-a-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xxhrestore-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.PutArchived(s3, bucket, Key, [.. Enumerable.Repeat("revenue,cost\n12,7\n"u8.ToArray(), 16).SelectMany(b => b)]);
        var (archived, _) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(archived.StorageClass?.Value == "GLACIER", $"the object was stored as {Py.Repr(archived.StorageClass?.Value)}, expected GLACIER");

        // _signed_restore(s3, bucket, digest_for): x-amz-checksum-xxhash128 is digest_for(serialized body).
        Task<(int Status, string? Code, string? Message)> SignedRestore(Func<byte[], string> digestFor) =>
            S3Fidelity.RestoreWithChecksum(ctx, bucket, Key, S3Fidelity.RestoreRequestXml(1, "Bulk"), "XXHASH128", digestFor);

        var (status, code, message) = await SignedRestore(body => Xxh128([.. body, (byte)'\n']));
        Ensure(status >= 300, $"the call was expected to be refused but succeeded: HTTP {status}");
        Ensure(
            (code, message) == ("BadDigest", "The XXHASH128 you specified did not match the calculated checksum."),
            $"RestoreObject with the XXHASH128 of its body plus a newline gave ({Py.Repr(code)}, {Py.Repr(message)})");
        Ensure(status == 400, $"the BadDigest refusal came back with HTTP {status}, expected 400");
        var untouched = await S3Fidelity.RestoreHeader(s3, bucket, Key);
        Ensure(untouched is null, $"the refused restore still left Restore={Py.Repr(untouched)} on the object");

        var (answered, _, _) = await SignedRestore(Xxh128);
        Ensure(answered == 202, $"RestoreObject with the body's true XXHASH128 answered HTTP {answered}");
        var (restoring, marker) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(
            (marker ?? string.Empty).StartsWith("ongoing-request=\"", StringComparison.Ordinal),
            $"after the accepted restore HeadObject reported Restore={Py.Repr(marker)}");
        Ensure(
            restoring.StorageClass?.Value == "GLACIER",
            $"a restore must leave the object archived, HeadObject says {Py.Repr(restoring.StorageClass?.Value)}");
    }

    private static string Xxh128(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH128", data);
}
