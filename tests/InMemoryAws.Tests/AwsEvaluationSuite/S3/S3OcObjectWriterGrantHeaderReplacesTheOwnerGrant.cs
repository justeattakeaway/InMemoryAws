// Translated from behavioral/s3/check_s3_oc_object_writer_grant_header_replaces_the_owner_grant.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-object-writer-grant-header-replaces-the-owner-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcObjectWriterGrantHeaderReplacesTheOwnerGrant
{
    /// <summary>
    /// Under ObjectWriter, an x-amz-grant-read header is the whole object ACL: no owner grant. A
    /// control object written with no header keeps the default owner grant.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-object-writer-grant-header-replaces-the-owner-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-ow-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "granted",
            ContentBody = "x",
            Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
        });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "plain", ContentBody = "x" });
        var granted = await S3Fidelity.LabelledObjectGrants(s3, bucket, "granted");
        Ensure(
            granted.SequenceEqual([("group:LogDelivery", "READ")]),
            $"a grant-read header must become the object's entire ACL; got {Py.Repr(granted)}");
        var plain = await S3Fidelity.LabelledObjectGrants(s3, bucket, "plain");
        Ensure(
            plain.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"control: an object written with no ACL header carries the owner's FULL_CONTROL; got {Py.Repr(plain)}");
    }
}
