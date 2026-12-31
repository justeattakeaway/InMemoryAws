// Translated from behavioral/s3/check_bucket_policy_resource_tag_deny_put_object_denied_once_abac_is_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-resource-tag-deny-put-object-denied-once-abac-is-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyResourceTagDenyPutObjectDeniedOnceAbacIsEnabled
{
    private const string Check = "bucket-policy-resource-tag-deny-put-object-denied-once-abac-is-enabled";

    private const string Stage = "frozen";

    /// <summary>
    /// A bucket-policy Deny conditioned on the bucket's aws:ResourceTag stays inert while ABAC is off. Once
    /// ABAC is on, PutObject is refused as an explicit deny and writes nothing; turning it off lets writes
    /// in. Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-resource-tag-deny-put-object-denied-once-abac-is-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var bucket = FidelityContext.UniqueName("sim2real-abacdeny-").ToLowerInvariant();
        var conf = new PutBucketConfiguration
        {
            Tags = [new S3Tag { Key = "sim2real", Value = Check }, new S3Tag { Key = "stage", Value = Stage }],
        };
        // S3 refuses an explicit us-east-1 LocationConstraint, so it is sent only elsewhere.
        if (ctx.Region != "us-east-1")
        {
            conf.LocationConstraint = new BucketLocationConstraint(ctx.Region);
        }

        await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket, PutBucketConfiguration = conf });
        ctx.OnCleanup(Teardown(() => EmptyThenDelete(s3, bucket), "NoSuchBucket"));

        var role = FidelityContext.UniqueName("sim2real-abacdeny-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            }),
        };
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        var inline = "write-objects";
        ctx.OnCleanup(Teardown(() => RemoveRole(iam, role, inline), "NoSuchEntity"));
        var partition = arn.Split(":").ToList()[1];
        Ensure(arn == $"arn:{partition}:iam::{ctx.Account}:role/{role}", $"role ARN has the form {Py.Repr(arn)}");
        var objects = $"arn:{partition}:s3:::{bucket}/*";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = inline,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:PutObject", ["Resource"] = objects }),
            }),
        });

        JsonNode? deny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "FreezeTaggedBucket",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = arn },
                ["Action"] = "s3:PutObject",
                ["Resource"] = objects,
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:ResourceTag/stage"] = Stage } },
            }),
        };
        // A bucket policy naming a role created moments ago is refused until IAM publishes it.
        await Retrying(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(deny) }), "MalformedPolicy");

        var session = FidelityContext.UniqueName("abacdeny-");
        var creds = await Retrying(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = session })).Credentials,
            "AccessDenied");
        var writer = ctx.S3Client(credentials: creds);

        await Retrying(
            () => writer.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = "before.txt",
                InputStream = new MemoryStream("b"u8.ToArray()),
            }),
            "AccessDenied");
        Ensure(await Status(s3, bucket, "before.txt") == 200, "the write made while ABAC was off is not stored");

        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
        var status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status.Value;
        Ensure(status == "Enabled", $"GetBucketAbac read {Py.Repr(status)} after enabling");

        string? refusedKey = null;
        (string, string)? got = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            var key = $"during-{attempt}.txt";

            try
            {
                await writer.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream("d"u8.ToArray()) });
            }
            catch (AmazonServiceException exc)
            {
                refusedKey = key;
                got = (exc.ErrorCode, exc.Message);
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        Ensure(refusedKey is not null, "PutObject was still allowed 10 times after ABAC was enabled");
        var expected = $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:PutObject on resource: \"arn:{partition}:s3:::{bucket}/{refusedKey}\" with an explicit deny in a resource-based policy";
        Ensure(got == ("AccessDenied", expected), $"expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var absent = await Status(s3, bucket, refusedKey!);
        Ensure(absent == 404, $"the refused write left {Py.Repr(refusedKey)} readable (HeadObject {absent})");

        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Disabled" } });
        await Retrying(
            () => writer.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = refusedKey,
                InputStream = new MemoryStream("a"u8.ToArray()),
            }),
            "AccessDenied");
        var body = await S3Fidelity.GetBytes(s3, bucket, refusedKey);
        Ensure(Py.Equal(body, "a"u8.ToArray()), $"the write after ABAC was disabled stored {Py.Repr(body)}");
    }

    /// <summary>
    /// Remove each stored object, then the bucket itself.
    /// </summary>
    private static async Task EmptyThenDelete(AmazonS3Client s3, string bucket)
    {
        await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
        {
            foreach (var item in (page.S3Objects ?? []))
            {
                await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = item.Key });
            }
        }

        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    private static async Task RemoveRole(AmazonIdentityManagementServiceClient iam, string role, string policy)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
    }

    /// <summary>
    /// Call `fn`, retrying only `code` while a new role reaches its reader, with backoff.
    /// </summary>
    private static async Task<T> Retrying<T>(Func<Task<T>> fn, string code, int attempts = 10)
    {
        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt == attempts - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// HTTP status of HeadObject on `key`: 200 when stored, 404 when absent.
    /// </summary>
    private static async Task<int> Status(AmazonS3Client s3, string bucket, string key)
    {
        try
        {
            await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key });
        }
        catch (AmazonServiceException exc)
        {
            return (int)exc.StatusCode;
        }

        return 200;
    }
}
