// Translated from behavioral/iam__s3/check_policy_named_user_reads_and_lists_with_no_identity_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ProfileEstate;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.policy-named-user-reads-and-lists-with-no-identity-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyNamedUserReadsAndListsWithNoIdentityPolicy
{
    private const string Check = "iam__s3.policy-named-user-reads-and-lists-with-no-identity-policy";

    /// <summary>
    /// The DEV user holds no identity policy at all, yet reads the object's exact bytes, lists the bucket,
    /// and heads both -- because the bucket policy's AllowDevProfileRead statement grants its ARN
    /// s3:GetObject and s3:ListBucket, and HeadObject/HeadBucket enforce those same two actions.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.policy-named-user-reads-and-lists-with-no-identity-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;

        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = est.Dev })).AttachedPolicies ?? []);
        var inline = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = est.Dev })).PolicyNames ?? []);
        var groups = ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = est.Dev })).Groups ?? []);
        Ensure(
            Py.Equal((attached, inline, groups), (new List<AttachedPolicyType>(), new List<string>(), new List<Group>())),
            $"the named user must hold NO identity grant for this to prove the resource policy suffices; attached={Py.Repr(attached)} inline={Py.Repr(inline)} groups={Py.Repr(groups)}");

        var asDev = await est.SignInAs(est.Dev);
        var body = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, est.Body),
            timeoutS: 240,
            intervalS: 4,
            description: "the bucket policy alone authorizes the named user's GetObject");
        Ensure(Py.Equal(body, est.Body), $"GetObject as the named user returned {Py.Repr(body)}");
        var doc = JsonNode.Parse((byte[])body);
        Ensure(
            Py.Equal(doc!["testData"], new JsonObject { ["id"] = 1, ["status"] = "active" }),
            $"the bytes read back do not parse to the seeded document: {Py.Repr(doc)}");

        var (code, page, _) = await Signed(() => asDev.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(code == "OK", $"s3:ListBucket is granted on the bucket ARN, yet ListObjectsV2 got {Py.Repr(code)}");
        List<(string, long)> rows = (page?.S3Objects ?? []).Select(o => (o.Key, o.Size!.Value)).ToList();
        Ensure(
            rows.SequenceEqual([(SeedKey, est.Body.Length)]),
            $"the named user's listing must show exactly the one seeded key at its real size; got {Py.Repr(rows)}");

        // Neighbouring surface: HeadObject enforces the same s3:GetObject action as GetObject, and
        // HeadBucket enforces the same s3:ListBucket action as ListObjectsV2 -- the resource policy
        // names neither operation, so this proves the grant is per-ACTION, not per-API-call.
        var (headCode, head, _) = await Signed(() => asDev.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = SeedKey }));
        Ensure(headCode == "OK", $"s3:GetObject is granted on the object ARN, yet HeadObject got {Py.Repr(headCode)}");
        Ensure(
            head!.ContentLength == est.Body.Length,
            $"HeadObject's ContentLength must match the seeded object's real size ({est.Body.Length}); got {Py.Repr(head!.ContentLength)}");
        Ensure(head!.ContentType == "application/json", $"HeadObject must report the ContentType PutObject set; got {Py.Repr(head!.ContentType)}");

        var (bucketHeadCode, _, _) = await Signed(() => asDev.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        Ensure(bucketHeadCode == "OK", $"s3:ListBucket is granted on the bucket ARN, yet HeadBucket got {Py.Repr(bucketHeadCode)}");
    }
}
