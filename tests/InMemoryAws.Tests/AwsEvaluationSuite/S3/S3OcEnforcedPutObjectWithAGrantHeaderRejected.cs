// Translated from behavioral/s3/check_s3_oc_enforced_put_object_with_a_grant_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforced-put-object-with-a-grant-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcedPutObjectWithAGrantHeaderRejected
{
    /// <summary>
    /// Under BucketOwnerEnforced, PutObject with an x-amz-grant-read header is
    /// AccessControlListNotSupported. The refused write stores nothing while a header-free control
    /// write lands, and the identical call succeeds once ownership switches to ObjectWriter.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforced-put-object-with-a-grant-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-grant-", _ => { });
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(GrantedPut(bucket)),
            "the call succeeded where real AWS rejects it");
        Ensure(
            code == "AccessControlListNotSupported",
            $"an explicit grant header on an ACL-disabled bucket must be AccessControlListNotSupported; got {Py.Repr(code)}");
        Ensure(
            message == "The bucket does not allow ACLs",
            $"AccessControlListNotSupported must carry S3's own message; got {Py.Repr(message)}");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "control", ContentBody = "x" });
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(
            keys.SequenceEqual(["control"]),
            $"the refused write must store nothing while the control write lands; listing shows {Py.Repr(keys)}");
        await S3Fidelity.PutOwnership(s3, bucket, "ObjectWriter");
        await s3.PutObjectAsync(GrantedPut(bucket));
        var grants = await S3Fidelity.LabelledObjectGrants(s3, bucket, "granted");
        Ensure(
            grants.SequenceEqual([("group:LogDelivery", "READ")]),
            $"positive control: once ObjectWriter, the identical grant header must be stored; got {Py.Repr(grants)}");
    }

    /// <summary><c>s3.put_object(Bucket=bucket, Key="granted", Body=b"x", GrantRead='uri="...LogDelivery"')</c>.</summary>
    private static PutObjectRequest GrantedPut(string bucket) => new()
    {
        BucketName = bucket,
        Key = "granted",
        ContentBody = "x",
        Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
    };
}
