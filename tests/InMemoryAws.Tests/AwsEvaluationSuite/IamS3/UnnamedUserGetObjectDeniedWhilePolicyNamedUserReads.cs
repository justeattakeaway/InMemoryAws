// Translated from behavioral/iam__s3/check_unnamed_user_get_object_denied_while_policy_named_user_reads.py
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

/// <summary>iam__s3.unnamed-user-get-object-denied-while-policy-named-user-reads</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnnamedUserGetObjectDeniedWhilePolicyNamedUserReads
{
    private const string Check = "iam__s3.unnamed-user-get-object-denied-while-policy-named-user-reads";

    /// <summary>
    /// Two IAM users hold no identity policy; the bucket policy names exactly one. Signing as the unnamed
    /// user, GetObject and ListObjectsV2 are each refused with exactly AccessDenied, while in the same
    /// estate the named user lists the one seeded key and reads its exact bytes.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.unnamed-user-get-object-denied-while-policy-named-user-reads")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;

        var asStg = await est.SignInAs(est.Stg);
        var asDev = await est.SignInAs(est.Dev);

        // Positive control first: the named user's reads converge to the real bytes, so the estate,
        // the policy and key propagation are all proven before the refusal is attributed to policy.
        var body = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, est.Body),
            timeoutS: 240,
            intervalS: 4,
            description: "the policy-named user reads the seeded object");
        Ensure(Py.Equal(body, est.Body), $"named user read {Py.Repr(body)}, expected {Py.Repr(est.Body)}");
        var (code, page, _) = await Signed(() => asDev.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(code == "OK", $"the named user's ListObjectsV2 was refused with {Py.Repr(code)}");
        List<string> listed = (page?.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(listed.SequenceEqual([SeedKey]), $"the named user's ListObjectsV2 returned {Py.Repr(listed)}");

        var (first, _, _) = await Signed(async () => await asStg.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = SeedKey }));
        Ensure(
            first == "AccessDenied",
            $"the bucket policy does not name this user and it holds no identity policy, so its signed GetObject must be refused with exactly AccessDenied; got {Py.Repr(first)}");
        var (lst, _, _) = await Signed(async () => await asStg.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(
            lst == "AccessDenied",
            $"s3:ListBucket is granted only to the named user; the unnamed user's ListObjectsV2 must be refused with exactly AccessDenied, got {Py.Repr(lst)}");
        // The control again AFTER the refusals, so the refusal is not a window in which nobody could read.
        var again = await Read(asDev, bucket, SeedKey);
        Ensure(Py.Equal(again, est.Body), $"the named user's read after the refusals returned {Py.Repr(again)}");
    }
}
