// Translated from behavioral/iam__s3/check_presigned_get_signed_with_deleted_iam_user_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.presigned-get-signed-with-deleted-iam-user-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedGetSignedWithDeletedIamUserKeyRejected
{
    private const string Check = "presigned-get-signed-with-deleted-iam-user-key-rejected";

    /// <summary>
    /// A presigned GET whose signing access key is deleted before the URL expires is rejected with 403
    /// InvalidAccessKeyId, while the object itself stays readable. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/using-presigned-url.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3.presigned-get-signed-with-deleted-iam-user-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;

        var bucket = await NewBucket(ctx, s3);
        var keyName = "object-a.txt";
        var body = "content-of-a"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = keyName, InputStream = new MemoryStream(body) });

        var userName = FidelityContext.UniqueName("sim2real-xsvc-presign-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => DeleteUserSafely(ctx, userName));

        var policyDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{keyName}",
            }),
        });
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = "allow-get", PolicyDocument = policyDoc });
        ctx.OnCleanup(() => DeleteUserPolicySafely(ctx, userName, "allow-get"));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = accessKey.AccessKeyId;
        // The body deletes this key; this reaps it if an earlier assertion aborts first.
        ctx.OnCleanup(() => DeleteAccessKeySafely(ctx, userName, accessKeyId));

        // Positive control, same key, same URL: wait out IAM propagation and prove the live key is
        // accepted before deleting it -- otherwise a later 403 could just mean the key never worked.
        var deadline = FidelityTime.Monotonic() + 60.0;
        var url = "";
        var controlStatus = 0;
        var controlBody = ""u8.ToArray();

        while (true)
        {
            // Path-style keeps the regional host; the default global host mismatches the credential scope.
            url = S3Fidelity.Presign(ctx, "GET", bucket, keyName, expiresIn: 600, pathStyle: true, credentials: (accessKeyId, accessKey.SecretAccessKey));
            (controlStatus, _, controlBody) = await S3Fidelity.Http(ctx, "GET", url);

            if (controlStatus != 403 || FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
        }

        Ensure(
            controlStatus == 200,
            $"positive control failed: expected 200 for the live key, got {controlStatus}: {Py.Repr(controlBody.Take(200).ToArray())}");
        Ensure(Py.Equal(controlBody, body), $"positive control failed: expected {Py.Repr(body)}, got {Py.Repr(controlBody.Take(200).ToArray())}");

        // The URL's own 600 s expiry has not passed.
        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId });

        // Revocation is eventually consistent: reads right after DeleteAccessKey can still succeed.
        deadline = FidelityTime.Monotonic() + 90.0;
        var status = 0;
        var got = ""u8.ToArray();

        while (true)
        {
            (status, _, got) = await S3Fidelity.Http(ctx, "GET", url);

            if (status == 403 || FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
        }

        Ensure(status == 403, $"expected 403 for a presigned GET signed with a deleted access key, got {status}: {Py.Repr(got.Take(200).ToArray())}");
        var error = S3Fidelity.XmlCodeMessage(got);
        var expected = ("InvalidAccessKeyId", "The AWS Access Key Id you provided does not exist in our records.");
        Ensure(error == expected, $"expected the S3 error {Py.Repr(expected)}, got {Py.Repr(error)} ({Py.Repr(got.Take(300).ToArray())})");

        // Effect-absent: the deleted key cannot read the object; the object itself is unaffected.
        var direct = await S3Fidelity.GetBytes(s3, bucket, keyName);
        Ensure(Py.Equal(direct, body), $"object must be unaffected by the rejected presigned GET, got {Py.Repr(direct.Take(200).ToArray())}");
    }

    /// <summary>
    /// Empty a bucket (every version and delete marker) then delete it.
    /// </summary>
    private static async Task DeleteBucket(AmazonS3Client client, string bucket)
    {
        await S3Fidelity.EmptyAndDelete(client, bucket);
    }

    /// <summary>
    /// Create a uniquely-named bucket, register empty+delete teardown, return its name.
    /// </summary>
    private static async Task<string> NewBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var name = FidelityContext.UniqueName("sim2real-xsvc-bkt-");
        var create = new PutBucketRequest { BucketName = name };
        // us-east-1 is the one region whose CreateBucket refuses a LocationConstraint.
        if (ctx.Region != "us-east-1")
        {
            create.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(create);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new S3Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => DeleteBucket(s3, name));
        return name;
    }

    private static async Task DeleteUserPolicySafely(FidelityContext ctx, string userName, string policyName)
    {
        await Ignore(() => ctx.Iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }), "NoSuchEntity");
    }

    private static async Task DeleteAccessKeySafely(FidelityContext ctx, string userName, string accessKeyId)
    {
        await Ignore(() => ctx.Iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }), "NoSuchEntity");
    }

    private static async Task DeleteUserSafely(FidelityContext ctx, string userName)
    {
        await Ignore(() => ctx.Iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity");
    }
}
