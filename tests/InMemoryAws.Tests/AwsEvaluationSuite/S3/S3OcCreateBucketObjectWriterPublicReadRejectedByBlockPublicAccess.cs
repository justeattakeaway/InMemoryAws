// Translated from behavioral/s3/check_s3_oc_create_bucket_object_writer_public_read_rejected_by_block_public_access.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-object-writer-public-read-rejected-by-block-public-access</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketObjectWriterPublicReadRejectedByBlockPublicAccess
{
    private const string WantCode = "InvalidBucketAclWithBlockPublicAccessError";
    private const string WantMessage = "Bucket cannot have public ACLs set with BlockPublicAccess enabled";

    /// <summary>
    /// CreateBucket ObjectWriter + ACL=public-read is refused by Block Public Access, not by ownership.
    /// The new bucket's default Block Public Access refuses the grant, so the code is
    /// InvalidBucketAclWithBlockPublicAccessError, not the ownership code.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-object-writer-public-read-rejected-by-block-public-access")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-oc-cbbpa-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var error = await S3Fidelity.Error(
            () => S3Fidelity.CreateNamedBucket(ctx, bucket, r =>
            {
                r.ObjectOwnership = ObjectOwnership.ObjectWriter;
                r.CannedACL = S3CannedACL.PublicRead;
            }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == (WantCode, WantMessage),
            $"a public ACL with ACLs enabled must be refused by Block Public Access; got {S3Fidelity.Repr((error.Code, error.Message))}");
        Ensure(!await BucketExists(s3, bucket), "the rejected CreateBucket must not have created the bucket at all");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r =>
        {
            r.ObjectOwnership = ObjectOwnership.ObjectWriter;
            r.CannedACL = S3CannedACL.Private;
        });
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"positive control: ObjectWriter + private lands; got {Py.Repr(rules)}");
    }

    /// <summary><c>_bucket_exists(s3, bucket)</c>: whether HeadBucket finds the bucket; any other error propagates.</summary>
    private static async Task<bool> BucketExists(IAmazonS3 s3, string bucket)
    {
        try
        {
            await s3.HeadBucketAsync(new Amazon.S3.Model.HeadBucketRequest { BucketName = bucket });
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }
}
