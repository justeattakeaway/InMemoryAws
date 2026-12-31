// Translated from behavioral/iam__s3/check_list_object_versions_denied_with_only_list_bucket_grant.py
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

/// <summary>iam__s3.list-object-versions-denied-with-only-list-bucket-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectVersionsDeniedWithOnlyListBucketGrant
{
    private const string Check = "iam__s3.list-object-versions-denied-with-only-list-bucket-grant";

    /// <summary>
    /// The DEV user's s3:ListBucket grant authorizes ListObjectsV2 on the versioned bucket, but
    /// ListObjectVersions is a separate action (s3:ListBucketVersions) and is refused with exactly
    /// AccessDenied, while the owner's ListObjectVersions sees both versions of the re-seeded key.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.list-object-versions-denied-with-only-list-bucket-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = SeedKey,
            InputStream = new MemoryStream(SeedBody()),
            ContentType = "application/json",
        });
        var asDev = await est.SignInAs(est.Dev);

        var page = await Poll(
            () => Signed(() => asDev.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })),
            r => r.Code == "OK",
            timeoutS: 240,
            intervalS: 4,
            description: "the named user's ListObjectsV2 is authorized");
        var keys = (page.Result?.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([SeedKey]), $"positive control: ListObjectsV2 as the named user listed {Py.Repr(keys)}");

        var bucketArn = $"arn:aws:s3:::{bucket}";
        var expectedMessage = $"User: {est.DevArn} is not authorized to perform: s3:ListBucketVersions on resource: \"{bucketArn}\" because no identity-based policy allows the s3:ListBucketVersions action";
        var (code, _, message) = await Signed(() => asDev.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }));
        Ensure(
            (code, message) == ("AccessDenied", expectedMessage),
            $"ListObjectVersions needs s3:ListBucketVersions, which neither the identity nor the bucket policy grants; got {Py.Repr(code)} {Py.Repr(message)}, want ('AccessDenied', {Py.Repr(expectedMessage)})");
        var owner = ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket })).Versions ?? []);
        Ensure(owner.Count == 2, $"the owner must see both versions of the re-seeded key; got {Py.Repr(owner)}");
    }
}
