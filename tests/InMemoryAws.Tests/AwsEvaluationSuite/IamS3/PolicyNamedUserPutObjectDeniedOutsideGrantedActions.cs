// Translated from behavioral/iam__s3/check_policy_named_user_put_object_denied_outside_granted_actions.py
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

/// <summary>iam__s3.policy-named-user-put-object-denied-outside-granted-actions</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyNamedUserPutObjectDeniedOutsideGrantedActions
{
    private const string Check = "iam__s3.policy-named-user-put-object-denied-outside-granted-actions";

    /// <summary>
    /// The bucket policy grants the DEV user only s3:GetObject and s3:ListBucket. Signing as that user,
    /// PutObject and DeleteObject on the seeded key are each refused with exactly AccessDenied, leaving the
    /// object's one version and original bytes unchanged, while GetObject still succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.policy-named-user-put-object-denied-outside-granted-actions")]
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
            description: "the named user's granted read works");
        Ensure(Py.Equal(body, est.Body), $"positive control: the named user's GetObject returned {Py.Repr(body)}");

        var (put, _, _) = await Signed(async () => await asDev.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            InputStream = new MemoryStream("overwritten"u8.ToArray()),
        }));
        Ensure(
            put == "AccessDenied",
            $"s3:PutObject is not among the granted actions; the named user's PutObject must be refused with exactly AccessDenied, got {Py.Repr(put)}");
        var (dele, _, _) = await Signed(async () => await asDev.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = SeedKey }));
        Ensure(
            dele == "AccessDenied",
            $"s3:DeleteObject is not granted; the named user's DeleteObject must be refused with exactly AccessDenied, got {Py.Repr(dele)}");

        var versions = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = SeedKey });
        List<string> vids = (versions.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => v.VersionId).ToList();
        var markers = (versions.Versions ?? []).Where(v => v.IsDeleteMarker == true).ToList();
        Ensure(
            vids.SequenceEqual([est.Version!]) && Py.Equal(markers, Array.Empty<object>()),
            $"the refused writes must leave no trace: expected the single original version {Py.Repr(est.Version)} and no delete marker, got versions={Py.Repr(vids)} markers={Py.Repr(markers)}");
        var owner = await S3Fidelity.GetBytes(s3, bucket, SeedKey);
        Ensure(Py.Equal(owner, est.Body), $"the object's bytes changed after refused writes: {Py.Repr(owner)}");
    }
}
