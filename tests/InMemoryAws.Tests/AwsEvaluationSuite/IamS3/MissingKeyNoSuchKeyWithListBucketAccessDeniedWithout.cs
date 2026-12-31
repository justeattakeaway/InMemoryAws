// Translated from behavioral/iam__s3/check_missing_key_no_such_key_with_list_bucket_access_denied_without.py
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

/// <summary>iam__s3.missing-key-no-such-key-with-list-bucket-access-denied-without</summary>
[Category("AwsEvaluationSuite")]
public sealed class MissingKeyNoSuchKeyWithListBucketAccessDeniedWithout
{
    private const string Check = "iam__s3.missing-key-no-such-key-with-list-bucket-access-denied-without";

    /// <summary>
    /// GetObject of a missing key answers NoSuchKey to a caller granted s3:ListBucket, but AccessDenied to
    /// a caller granted s3:GetObject alone, since S3 hides object existence from a caller who cannot list.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.missing-key-no-such-key-with-list-bucket-access-denied-without")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;
        var (getOnly, getOnlyArn) = await MintUser(ctx, "sim2real-bap-get-", Check);
        var policy = est.Policy;
        policy["Statement"]!.AsArray().Add(new JsonObject
        {
            ["Sid"] = "AllowGetOnly",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = getOnlyArn },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        });
        await PutBucketPolicy(s3, bucket, policy);

        var asDev = await est.SignInAs(est.Dev);
        var asGet = await est.SignInAs(getOnly);

        foreach (var (who, client) in new[] { ("dev", asDev), ("get-only", asGet) })
        {
            var body = await Poll(
                () => Read(client, bucket, SeedKey),
                b => Py.Equal(b, est.Body),
                timeoutS: 240,
                intervalS: 4,
                description: $"the {who} user reads the seeded key");
            Ensure(Py.Equal(body, est.Body), $"positive control: the {who} user's read returned {Py.Repr(body)}");
        }

        var missing = "absent/" + FidelityContext.UniqueName("nokey-") + ".json";
        var withList = await Read(asDev, bucket, missing);
        Ensure(
            Py.Equal(withList, "NoSuchKey"),
            $"a caller holding s3:ListBucket learns that the key is absent: expected NoSuchKey, got {Py.Repr(withList)}");
        var withoutList = await Read(asGet, bucket, missing);
        Ensure(
            Py.Equal(withoutList, "AccessDenied"),
            $"a caller WITHOUT s3:ListBucket must not learn whether the key exists: expected exactly AccessDenied, got {Py.Repr(withoutList)}");
    }
}
