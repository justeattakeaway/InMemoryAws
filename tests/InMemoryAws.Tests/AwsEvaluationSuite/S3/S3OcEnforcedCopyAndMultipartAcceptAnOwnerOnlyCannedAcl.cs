// Translated from behavioral/s3/check_s3_oc_enforced_copy_and_multipart_accept_an_owner_only_canned_acl.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforced-copy-and-multipart-accept-an-owner-only-canned-acl</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcedCopyAndMultipartAcceptAnOwnerOnlyCannedAcl
{
    /// <summary>
    /// Under BucketOwnerEnforced, CopyObject and CreateMultipartUpload accept ACL=bucket-owner-read.
    /// The owner-only exemption applies to every object-creating route, not just PutObject.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforced-copy-and-multipart-accept-an-owner-only-canned-acl")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-routes-", _ => { });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "src", ContentBody = "source-bytes" });
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "src",
            DestinationBucket = bucket,
            DestinationKey = "copied",
            CannedACL = S3CannedACL.BucketOwnerRead,
        });
        var up = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = "multi", CannedACL = S3CannedACL.BucketOwnerRead });
        var part = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = "multi",
            UploadId = up.UploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes("multipart-bytes")),
        });
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = "multi",
            UploadId = up.UploadId,
            PartETags = [new PartETag { PartNumber = 1, ETag = part.ETag }],
        });
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(keys.SequenceEqual(["copied", "multi", "src"]), $"both routes must create their object; listing {Py.Repr(keys)}");
        foreach (var (key, data) in new[] { ("copied", "source-bytes"), ("multi", "multipart-bytes") })
        {
            var got = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(got.SequenceEqual(Encoding.UTF8.GetBytes(data)), $"{Py.Repr(key)} must read back {Py.Repr(Encoding.UTF8.GetBytes(data))}; got {Py.Repr(got)}");
            var grants = await S3Fidelity.LabelledObjectGrants(s3, bucket, key);
            Ensure(
                grants.SequenceEqual([("owner", "FULL_CONTROL")]),
                $"{Py.Repr(key)}, created with ACL=bucket-owner-read under BucketOwnerEnforced, must carry only the owner's FULL_CONTROL; got {Py.Repr(grants)}");
        }
    }
}
