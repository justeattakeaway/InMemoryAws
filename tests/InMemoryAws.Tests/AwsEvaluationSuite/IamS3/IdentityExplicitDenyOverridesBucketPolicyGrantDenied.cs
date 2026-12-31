// Translated from behavioral/iam__s3/check_identity_explicit_deny_overrides_bucket_policy_grant_denied.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.identity-explicit-deny-overrides-bucket-policy-grant-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityExplicitDenyOverridesBucketPolicyGrantDenied
{
    private const string Check = "iam__s3.identity-explicit-deny-overrides-bucket-policy-grant-denied";

    /// <summary>
    /// An inline identity-policy explicit Deny on s3:GetObject overrides the bucket policy's Allow for the
    /// same user: the identical GetObject now fails with exactly AccessDenied, while ListObjectsV2 -- which
    /// the Deny does not name -- still succeeds, and removing the Deny restores the read.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.identity-explicit-deny-overrides-bucket-policy-grant-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;
        var asDev = await est.SignInAs(est.Dev);

        var body = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, est.Body),
            timeoutS: 240,
            intervalS: 4,
            description: "the bucket-policy grant authorizes the read");
        Ensure(Py.Equal(body, est.Body), $"positive control: the named user's read returned {Py.Repr(body)}");

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = est.Dev,
            PolicyName = "deny-get",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                }),
            }),
        });
        var denied = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, "AccessDenied"),
            timeoutS: 240,
            intervalS: 5,
            description: "the identity-policy Deny overrides the bucket-policy Allow");
        Ensure(
            Py.Equal(denied, "AccessDenied"),
            $"an explicit Deny must override the bucket policy's Allow with exactly AccessDenied; got {Py.Repr(denied)}");
        var (code, page, _) = await Signed(() => asDev.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(code == "OK", $"the Deny names only s3:GetObject, yet ListObjectsV2 was refused {Py.Repr(code)}");
        List<string> keys = (page?.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([SeedKey]), $"ListObjectsV2 under the Deny listed {Py.Repr(keys)}");
        var stored = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy);
        Ensure(Py.Equal(stored, est.Policy), "the bucket policy changed; the refusal must come from the Deny alone");

        await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = est.Dev, PolicyName = "deny-get" });
        var restored = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, est.Body),
            timeoutS: 240,
            intervalS: 4,
            description: "removing the identity Deny restores the bucket-policy grant");
        Ensure(Py.Equal(restored, est.Body), $"the identical read must succeed again once the Deny is gone; got {Py.Repr(restored)}");
    }
}
