// Translated from behavioral/iam__s3/check_get_object_version_id_denied_without_s3_get_object_version.py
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

/// <summary>iam__s3.get-object-version-id-denied-without-s3-get-object-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectVersionIdDeniedWithoutS3GetObjectVersion
{
    private const string Check = "iam__s3.get-object-version-id-denied-without-s3-get-object-version";

    /// <summary>
    /// A user granted only s3:GetObject on a versioned bucket reads the current object by key, but is
    /// refused exactly AccessDenied for a read naming a VersionId -- the prior version's, or even the
    /// current version's -- because naming a version is the separate action s3:GetObjectVersion.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.get-object-version-id-denied-without-s3-get-object-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;
        var oldVid = est.Version;
        byte[] newBody = [.. SeedBody(), (byte)'\n'];
        var newVid = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            InputStream = new MemoryStream(newBody),
            ContentType = "application/json",
        })).VersionId;
        Ensure(
            !string.IsNullOrEmpty(oldVid) && !string.IsNullOrEmpty(newVid) && oldVid != newVid,
            $"a versioned bucket must mint a distinct version id per write; got {Py.Repr(oldVid)} and {Py.Repr(newVid)}");
        var asDev = await est.SignInAs(est.Dev);

        var cur = await Poll(
            () => Read(asDev, bucket, SeedKey),
            b => Py.Equal(b, newBody),
            timeoutS: 240,
            intervalS: 4,
            description: "the named user reads the current version");
        Ensure(Py.Equal(cur, newBody), $"positive control: the current-version read returned {Py.Repr(cur)}");

        var want = ("AccessDenied", $"User: {est.DevArn} is not authorized to perform: s3:GetObjectVersion on resource: \"arn:aws:s3:::{bucket}/{SeedKey}\" because no identity-based policy allows the s3:GetObjectVersion action");
        var old = await ReadVersion(asDev, bucket, oldVid);
        Ensure(
            Py.Equal(old, want),
            $"naming the prior version's id requires s3:GetObjectVersion, which the policy does not grant; expected {Py.Repr(want)}, got {Py.Repr(old)}");
        var namedCur = await ReadVersion(asDev, bucket, newVid);
        Ensure(
            Py.Equal(namedCur, want),
            $"the action follows the request's form: naming even the CURRENT version's id is still s3:GetObjectVersion; expected {Py.Repr(want)}, got {Py.Repr(namedCur)}");
        var ownerOld = await S3Fidelity.ReadBody(await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            VersionId = oldVid,
        }));
        Ensure(Py.Equal(ownerOld, est.Body), $"the owner's read of the prior version must return the original bytes; got {Py.Repr(ownerOld)}");
    }

    /// <summary>The version's bytes, or the (code, message) of the refusal.</summary>
    private static async Task<object> ReadVersion(AmazonS3Client client, string bucket, string versionId)
    {
        var (code, body, message) = await Signed(async () => await S3Fidelity.ReadBody(
            await client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = SeedKey, VersionId = versionId })));
        return body ?? (object)(code, message);
    }
}
