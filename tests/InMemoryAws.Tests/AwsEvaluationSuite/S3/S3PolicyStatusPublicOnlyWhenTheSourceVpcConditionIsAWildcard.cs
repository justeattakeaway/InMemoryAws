// Translated from behavioral/s3/check_s3_policy_status_public_only_when_the_source_vpc_condition_is_a_wildcard.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-policy-status-public-only-when-the-source-vpc-condition-is-a-wildcard</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PolicyStatusPublicOnlyWhenTheSourceVpcConditionIsAWildcard
{
    /// <summary>
    /// A Principal "*" grant conditioned on a fixed aws:SourceVpc is non-public (accepted under
    /// BlockPublicPolicy, IsPublic false), while the same grant with a wildcard SourceVpc is public:
    /// refused under the block, then accepted once it is lifted and read as IsPublic true. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/access-control-block-public-access.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-policy-status-public-only-when-the-source-vpc-condition-is-a-wildcard")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-polvpc-", "s3-policy-status-public-only-when-the-source-vpc-condition-is-a-wildcard", tagKey: "sim2real-check");
        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: true, restrict: true);

        var fixedVpc = VpcReadPolicy(bucket, "StringEquals", "vpc-1a2b3c4d");
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = fixedVpc.ToJsonString() })),
            o => o == S3Fidelity.Ok,
            "a fixed-SourceVpc grant is accepted under BlockPublicPolicy",
            timeoutSeconds: 60.0,
            intervalSeconds: 2.0);
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == false, $"a grant scoped to one fixed VPC id must read IsPublic False; got {{'IsPublic': {Py.Repr(isPublic)}}}");

        var wildcard = VpcReadPolicy(bucket, "StringLike", "vpc-*");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = wildcard.ToJsonString() }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            got == ("AccessDenied", S3Fidelity.PublicPolicyRefusal(ctx, bucket)),
            $"a wildcard SourceVpc grant is public and must be refused by BlockPublicPolicy; got {S3Fidelity.Repr(got)}");
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, fixedVpc), $"the refused put must leave the fixed-VPC policy in place; got {S3Fidelity.ReprJson(stored)}");

        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: false, restrict: true);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = wildcard.ToJsonString() })),
            o => o == S3Fidelity.Ok,
            "the wildcard grant is accepted once BlockPublicPolicy is lifted",
            intervalSeconds: 2.0);
        stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, wildcard), $"the wildcard policy must read back as written; got {S3Fidelity.ReprJson(stored)}");
        isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == true, $"a grant whose SourceVpc condition is a wildcard must read IsPublic True; got {{'IsPublic': {Py.Repr(isPublic)}}}");
    }

    /// <summary><c>_vpc_read_policy(bucket, operator, vpc)</c>: a Principal "*" GetObject grant whose only condition is aws:SourceVpc.</summary>
    private static JsonObject VpcReadPolicy(string bucket, string op, string vpc) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = "VpcRead",
            ["Effect"] = "Allow",
            ["Principal"] = "*",
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            ["Condition"] = new JsonObject { [op] = new JsonObject { ["aws:SourceVpc"] = vpc } },
        }),
    };
}
