// Translated from behavioral/s3/check_object_retention_put_with_a_crc32_of_other_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-retention-put-with-a-crc32-of-other-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectRetentionPutWithACrc32OfOtherBytesRejected
{
    private const string Check = "object-retention-put-with-a-crc32-of-other-bytes-rejected";
    private const string CrcHeader = "x-amz-checksum-crc32";
    private const string Accepted = "expected a refusal, got a success";
    private static readonly byte[] OtherBytes = "<Retention><Mode>GOVERNANCE</Mode></Retention>"u8.ToArray();

    /// <summary><c>_misstate_crc32</c>: sends the CRC32 of unrelated bytes in place of the one the SDK computed over the body.</summary>
    private static void MisstateCrc32(IRequest request)
    {
        Ensure(S3Fidelity.RequestHeader(request, CrcHeader) is not null, $"PutObjectRetention carried no {CrcHeader} header");
        Ensure(S3Fidelity.Crc32B64(S3Fidelity.RequestBody(request)) != S3Fidelity.Crc32B64(OtherBytes), "the CRC32s collide");
        S3Fidelity.SetRequestHeader(request, CrcHeader, S3Fidelity.Crc32B64(OtherBytes));
    }

    /// <summary>
    /// A PutObjectRetention body whose CRC32 header covers other bytes is refused with BadDigest
    /// and sets no retention; the true CRC32 sets GOVERNANCE retention that refuses a plain delete.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObjectRetention.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock.html
    /// </summary>
    [Test]
    [DisplayName("s3.object-retention-put-with-a-crc32-of-other-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var hook = new S3OperationHook<PutObjectRetentionRequest>(ctx);
        var s3 = hook.Client;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-retcrc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "invoices/2031-04.pdf";
        var version = (await S3BucketCompare.Put(s3, bucket, key, "%PDF-1.7 invoice 2031-04"u8.ToArray())).VersionId;
        Ensure(!string.IsNullOrEmpty(version) && version != "null", $"the lock-enabled bucket answered VersionId {Py.Repr(version)}");
        var until = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(1));

        Task<PutObjectRetentionResponse> PutRetention() => s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
        });

        var got = await S3Fidelity.RefusalWithStatus(() => hook.During(MisstateCrc32, PutRetention), Accepted);
        var want = ("BadDigest", "The CRC32 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"retention sent with a CRC32 of other bytes answered {Py.Repr(got)}, want {Py.Repr(want)}");

        var read = new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version };
        var absent = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectRetentionAsync(read), Accepted);
        var expect = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration", 404);
        Ensure(absent == expect, $"after the refusal GetObjectRetention answered {Py.Repr(absent)}, want {Py.Repr(expect)}");
        var freed = await S3Fidelity.HeadObject(s3, bucket, key, r => r.VersionId = version);
        Ensure(freed.ObjectLockMode is null, $"the refused retention still shows on HeadObject as {Py.Repr(freed.ObjectLockMode?.Value)}");

        await PutRetention();
        var stored = (await s3.GetObjectRetentionAsync(read)).Retention;
        Ensure(stored.Mode?.Value == "GOVERNANCE", $"GetObjectRetention reads Mode {Py.Repr(stored.Mode?.Value)}");
        var storedUntil = S3Fidelity.Utc(stored.RetainUntilDate);
        Ensure(storedUntil == until, $"GetObjectRetention reads RetainUntilDate {storedUntil:O}, sent {until:O}");

        var denied = await S3Fidelity.RefusalWithStatus(() => s3.DeleteObjectAsync(bucket, key, version), Accepted);
        var locked = ("AccessDenied", "Access Denied because object protected by object lock.", 403);
        Ensure(denied == locked, $"deleting the retained version answered {Py.Repr(denied)}, want {Py.Repr(locked)}");
        using var kept = await S3Fidelity.GetObject(s3, bucket, key, r => r.VersionId = version);
        var still = await S3Fidelity.ReadBody(kept);
        Ensure(still.AsSpan().SequenceEqual("%PDF-1.7 invoice 2031-04"u8), $"the retained version reads {Py.Repr(still)}");
    }
}
