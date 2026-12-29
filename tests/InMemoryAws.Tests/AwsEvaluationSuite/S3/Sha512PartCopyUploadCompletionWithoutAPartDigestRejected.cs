// Translated from behavioral/s3/check_sha512_part_copy_upload_completion_without_a_part_digest_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sha512-part-copy-upload-completion-without-a-part-digest-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class Sha512PartCopyUploadCompletionWithoutAPartDigestRejected
{
    private const string Check = "sha512-part-copy-upload-completion-without-a-part-digest-rejected";
    private const int Lead = 5 * 1024 * 1024;
    private const int Rest = 12_289;

    /// <summary>
    /// Completing a SHA512 upload of copied parts without part 2's ChecksumSHA512 is refused with
    /// 400 InvalidRequest and creates nothing; naming every copied part's digest completes it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/mpuoverview.html
    /// </summary>
    [Test]
    [DisplayName("s3.sha512-part-copy-upload-completion-without-a-part-digest-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-pcnodig-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string origin = "raw/telemetry.bin";
        var blob = S3CopiedRanges.Blocks(Lead + Rest, n => S3Fidelity.Md5(Encoding.UTF8.GetBytes($"telemetry-frame/{n}")));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = origin, InputStream = new MemoryStream(blob) });

        const string merged = "merged/telemetry.bin";
        var uid = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = merged, ChecksumAlgorithm = ChecksumAlgorithm.SHA512 })).UploadId ?? string.Empty;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, merged, uid));
        Ensure(
            Encoding.UTF8.GetByteCount(uid) is > 0 and <= 1024,
            $"CreateMultipartUpload gave UploadId of length {uid.Length}; a 1-1024 byte string was expected");

        (int Start, int End)[] windows = [(0, Lead - 1), (Lead, blob.Length - 1)];
        var copied = new List<PartETag>();
        for (var num = 1; num <= windows.Length; num++)
        {
            var (start, end) = windows[num - 1];
            var res = await S3CopiedRanges.Copy(s3, bucket, merged, uid, num, origin, start, end);
            var digest = Convert.ToBase64String(SHA512.HashData(blob[start..(end + 1)]));
            Ensure(res.ChecksumSHA512 == digest, $"copied part {num} carried ChecksumSHA512 {Py.Repr(res.ChecksumSHA512)}, expected {Py.Repr(digest)}");
            Ensure(
                S3CopiedRanges.IsPartETag(res.ETag),
                $"copied part {num} carried ETag {Py.Repr(res.ETag)}; expected 32 lowercase hex digits in double quotes");
            copied.Add(new PartETag { PartNumber = num, ETag = res.ETag, ChecksumSHA512 = digest });
        }

        // Break exactly one thing: part 2 is named by its ETag alone.
        PartETag[] missing = [copied[0], S3Fidelity.Part(2, copied[1].ETag)];
        var got = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.Complete(s3, bucket, merged, uid, missing),
            "the completion missing a part digest was accepted");
        var want = (
            "InvalidRequest",
            "The upload was created using a sha512 checksum. The complete request must include the checksum for each part. It was missing for part 2 in the request.",
            400);
        Ensure(got == want, $"the completion without part 2's digest drew {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, merged);
        Ensure(status == 404, $"after the refusal HeadObject on the merged key answered {status}");
        var openParts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = merged, UploadId = uid })).Parts?.Select(p => p.PartNumber).Order().ToList();
        Ensure(openParts is [1, 2], $"after the refusal the upload lists parts {Py.Repr(openParts)}");

        // Positive control: the same upload completes once part 2 names its digest.
        var done = await S3Fidelity.Complete(s3, bucket, merged, uid, [.. copied]);
        Ensure(done.HttpStatusCode == HttpStatusCode.OK, $"the full completion answered {(int)done.HttpStatusCode}");
        var output = await S3Fidelity.GetBytes(s3, bucket, merged);
        Ensure(output.SequenceEqual(blob), $"the merged object is {output.Length} bytes, expected {blob.Length}");
    }
}
