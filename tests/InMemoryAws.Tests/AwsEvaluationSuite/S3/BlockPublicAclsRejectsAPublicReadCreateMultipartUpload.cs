// Translated from behavioral/s3/check_block_public_acls_rejects_a_public_read_create_multipart_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.block-public-acls-rejects-a-public-read-create-multipart-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class BlockPublicAclsRejectsAPublicReadCreateMultipartUpload
{
    /// <summary>
    /// Under the default BlockPublicAcls, CreateMultipartUpload with a public-read ACL is AccessDenied and
    /// opens no upload; with only BlockPublicAcls cleared the identical call opens one.
    /// </summary>
    [Test]
    [DisplayName("s3.block-public-acls-rejects-a-public-read-create-multipart-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-mpu-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        const string key = "public.csv";

        // Positive control: the same request shape with a private canned ACL is accepted.
        var privateUpload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = "private.csv", CannedACL = S3CannedACL.Private });
        await s3.AbortMultipartUploadAsync(bucket, "private.csv", privateUpload.UploadId);

        var error = await S3Fidelity.Error(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, CannedACL = S3CannedACL.PublicRead }),
            "the call succeeded where AWS refuses it");
        var err = (error.Code, (int)error.StatusCode, error.Message);
        var want = ("AccessDenied", 403, "public ACLs are prevented by the BlockPublicAcls setting in S3 Block Public Access.");
        Ensure(err == want, $"a public-read CreateMultipartUpload under BlockPublicAcls: want {Py.Repr(want)}, got {Py.Repr(err)}");
        Ensure(
            (await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).Count == 0,
            $"the refused CreateMultipartUpload must open nothing; listed {Py.Repr(await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key))}");

        // BlockPublicAcls off, the other three protections on.
        var mixed = S3Fidelity.Block(acls: false, ignoreAcls: true, policy: true, restrict: true);
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest { BucketName = bucket, PublicAccessBlockConfiguration = mixed });
        var gotPab = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        Ensure(
            gotPab.BlockPublicAcls == false && gotPab.IgnorePublicAcls == true && gotPab.BlockPublicPolicy == true && gotPab.RestrictPublicBuckets == true,
            $"the mixed configuration read back as {{'BlockPublicAcls': {Py.Repr(gotPab.BlockPublicAcls)}, 'IgnorePublicAcls': {Py.Repr(gotPab.IgnorePublicAcls)}, " +
            $"'BlockPublicPolicy': {Py.Repr(gotPab.BlockPublicPolicy)}, 'RestrictPublicBuckets': {Py.Repr(gotPab.RestrictPublicBuckets)}}}");
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, CannedACL = S3CannedACL.PublicRead })).UploadId;
        Ensure(
            (await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).SequenceEqual([upload]),
            "with BlockPublicAcls cleared the identical call must open exactly that upload; listed " +
            $"{Py.Repr(await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key))}");
        await s3.AbortMultipartUploadAsync(bucket, key, upload);
    }
}
