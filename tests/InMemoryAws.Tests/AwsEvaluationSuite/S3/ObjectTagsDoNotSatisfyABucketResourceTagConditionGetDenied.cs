// Translated from behavioral/s3/check_object_tags_do_not_satisfy_a_bucket_resource_tag_condition_get_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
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

/// <summary>s3.object-tags-do-not-satisfy-a-bucket-resource-tag-condition-get-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectTagsDoNotSatisfyABucketResourceTagConditionGetDenied
{
    private const string Check = "object-tags-do-not-satisfy-a-bucket-resource-tag-condition-get-denied";

    private const string BucketOwnerTeam = "ops";
    private const string ObjectTeam = "ledger";

    /// <summary>
    /// Under bucket ABAC, aws:ResourceTag on GetObject reads the bucket's tags, not the object's. An object
    /// tag equal to the condition does not grant; s3:ExistingObjectTag and the bucket's own tag do.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.object-tags-do-not-satisfy-a-bucket-resource-tag-condition-get-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var bucket = FidelityContext.UniqueName("sim2real-objtagabac-").ToLowerInvariant();
        var conf = new PutBucketConfiguration
        {
            Tags = [new S3Tag { Key = "sim2real", Value = Check }, new S3Tag { Key = "team", Value = BucketOwnerTeam }],
        };
        // S3 refuses an explicit us-east-1 LocationConstraint, so it is sent only elsewhere.
        if (ctx.Region != "us-east-1")
        {
            conf.LocationConstraint = new BucketLocationConstraint(ctx.Region);
        }

        await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket, PutBucketConfiguration = conf });
        ctx.OnCleanup(Teardown(() => ClearBucket(s3, bucket), "NoSuchBucket"));
        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });

        foreach (var prefix in new[] { "by-bucket", "by-object-key", "by-resource-tag" })
        {
            await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = $"{prefix}/item.txt",
                InputStream = new MemoryStream(Encoding.UTF8.GetBytes(prefix)),
                TagSet = [new S3Tag { Key = "team", Value = ObjectTeam }],
            });
        }

        var stored = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = "by-resource-tag/item.txt" })).Tagging;
        Ensure(
            stored is [{ Key: "team", Value: ObjectTeam }],
            $"the object holds tags {Py.Repr(stored.Select(t => (t.Key, t.Value)).ToList())}");

        var role = FidelityContext.UniqueName("sim2real-objtagabac-");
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
        var inline = "read-by-tag-source";
        ctx.OnCleanup(Teardown(() => ClearRole(iam, role, inline), "NoSuchEntity"));
        var partition = arn.Split(":").ToList()[1];
        Ensure(arn == $"arn:{partition}:iam::{ctx.Account}:role/{role}", $"role ARN has the form {Py.Repr(arn)}");
        var baseValue = $"arn:{partition}:s3:::{bucket}";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = inline,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Sid"] = "BucketTag",
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:GetObject",
                        ["Resource"] = $"{baseValue}/by-bucket/*",
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:ResourceTag/team"] = BucketOwnerTeam } },
                    },
                    new JsonObject
                    {
                        ["Sid"] = "ObjectTag",
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:GetObject",
                        ["Resource"] = $"{baseValue}/by-object-key/*",
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["s3:ExistingObjectTag/team"] = ObjectTeam } },
                    },
                    new JsonObject
                    {
                        ["Sid"] = "ObjectValueAsResourceTag",
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:GetObject",
                        ["Resource"] = $"{baseValue}/by-resource-tag/*",
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:ResourceTag/team"] = ObjectTeam } },
                    }),
            }),
        });

        var session = FidelityContext.UniqueName("objtagabac-");
        var creds = await Settled(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = session })).Credentials,
            "AccessDenied");
        var reader = ctx.S3Client(credentials: creds);

        var byBucket = await Settled(() => S3Fidelity.GetBytes(reader, bucket, "by-bucket/item.txt"), "AccessDenied");
        Ensure(Py.Equal(byBucket, "by-bucket"u8.ToArray()), $"the bucket-tag grant read {Py.Repr(byBucket)}");
        var byObject = await S3Fidelity.GetBytes(reader, bucket, "by-object-key/item.txt");
        Ensure(Py.Equal(byObject, "by-object-key"u8.ToArray()), $"the existing-object-tag grant read {Py.Repr(byObject)}");

        var key = "by-resource-tag/item.txt";
        var expected = $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:GetObject on resource: \"{baseValue}/{key}\" because no identity-based policy allows the s3:GetObject action";
        var got = await Refusal(() => reader.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }));
        Ensure(
            got == ("AccessDenied", expected),
            $"the object's own tag should not satisfy aws:ResourceTag; got {Py.Repr(got)}, expected {Py.Repr(expected)}");
    }

    /// <summary>
    /// Delete each object the bucket holds, then the bucket.
    /// </summary>
    private static async Task ClearBucket(AmazonS3Client s3, string bucket)
    {
        await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
        {
            foreach (var row in (page.S3Objects ?? []))
            {
                await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = row.Key });
            }
        }

        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    private static async Task ClearRole(AmazonIdentityManagementServiceClient iam, string role, string policy)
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
    /// Call `fn`, retrying only `code` with backoff while a new role or setting propagates.
    /// </summary>
    private static async Task<T> Settled<T>(Func<Task<T>> fn, string code, int attempts = 10)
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
    /// `(code, message)` of the refusal `fn` raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");
}
