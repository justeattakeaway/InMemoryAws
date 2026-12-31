// Translated from behavioral/s3/check_bucket_policy_deny_on_resource_tag_rejects_reads_from_the_frozen_bucket_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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

/// <summary>s3.bucket-policy-deny-on-resource-tag-rejects-reads-from-the-frozen-bucket-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyDenyOnResourceTagRejectsReadsFromTheFrozenBucketOnly
{
    private const string Check = "bucket-policy-deny-on-resource-tag-rejects-reads-from-the-frozen-bucket-only";

    private const string TagKey = "retention";
    private const string Key = "batches/0001.ndjson";

    /// <summary>
    /// A bucket policy Deny conditioned on aws:ResourceTag, with ABAC on, refuses a granted role's
    /// GetObject from the bucket tagged retention=frozen as an explicit resource-policy deny, while the
    /// same policy on a bucket tagged otherwise lets the role read. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-deny-on-resource-tag-rejects-reads-from-the-frozen-bucket-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;

        var caller = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var found = Py.FullMatch($@"arn:([^:]+):(?:sts|iam)::{ctx.Account}:\S+", caller);
        Ensure(found.Success, $"GetCallerIdentity returned {Py.Repr(caller)}");
        var partition = found.Groups[1].Value;
        var role = FidelityContext.UniqueName("sim2real-tagdeny-reader-");
        // The bucket policies name the role before it exists, so a fresh role's grant is in force sooner.
        var roleArn = $"arn:{partition}:iam::{ctx.Account}:role/{role}";
        var frozen = await GuardedBucket(ctx, s3, "frozen", roleArn, partition);
        var rolling = await GuardedBucket(ctx, s3, "rolling", roleArn, partition);

        var policyName = "batch-reads";
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = ctx.Account },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => DropRole(iam, role, policyName), "NoSuchEntity"));
        Ensure(created == roleArn, $"CreateRole returned {Py.Repr(created)}, not the ARN the policies name");
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = new JsonArray($"arn:{partition}:s3:::{frozen}/*", $"arn:{partition}:s3:::{rolling}/*"),
                }),
            }),
        });

        var session = FidelityContext.UniqueName("tagdeny-");
        var reader = ctx.S3Client(credentials: await Assume(ctx, created, session));
        double? left = ctx.TimeLeftSeconds;
        var budget = left is null ? 240.0 : Math.Max(20.0, Math.Min(240.0, (left!.Value - 90.0) / 2));

        // The twin under the same bucket policy proves the role's grant is in force.
        var body = await ReadWhenAllowed(reader, rolling, Key, budget);
        Ensure(Py.Equal(JsonNode.Parse(body), new JsonObject { ["retention"] = "rolling" }), $"the rolling bucket served {Py.Repr(body)}");

        var want = ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:GetObject on resource: \"arn:{partition}:s3:::{frozen}/{Key}\" with an explicit deny in a resource-based policy");
        var got = await RefusalWhenInForce(reader, frozen, Key, budget);
        Ensure(got == want, $"the role's read from the frozen bucket answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var ownerView = JsonNode.Parse((await S3Fidelity.GetBytes(s3, frozen, Key)));
        Ensure(Py.Equal(ownerView, new JsonObject { ["retention"] = "frozen" }), $"the frozen object reads {Py.Repr(ownerView)} to its owner");
        var again = await S3Fidelity.GetBytes(reader, rolling, Key);
        Ensure(Py.Equal(again, body), $"the rolling bucket stopped serving the role: {Py.Repr(again)}");
    }

    /// <summary>
    /// Delete every object in `bucket`, then the bucket itself.
    /// </summary>
    private static async Task EmptyAndDelete(AmazonS3Client s3, string bucket)
    {
        await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
        {
            foreach (var obj in (page.S3Objects ?? []))
            {
                await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
            }
        }

        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    /// <summary>
    /// Remove the inline policy, then the role.
    /// </summary>
    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string role, string policy)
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
    /// An ABAC bucket tagged `retention` holding `_KEY`, whose policy denies the role's reads from any
    /// bucket tagged retention=frozen; deleted at the end.
    /// </summary>
    private static async Task<string> GuardedBucket(FidelityContext ctx, AmazonS3Client s3, string retention, string roleArn, string partition)
    {
        var bucket = FidelityContext.UniqueName($"sim2real-tagdeny-{retention}-").ToLowerInvariant();
        var create = new PutBucketRequest { BucketName = bucket };

        if (ctx.Region != "us-east-1")
        {
            create.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(create);
        ctx.OnCleanup(Teardown(() => EmptyAndDelete(s3, bucket), "NoSuchBucket"));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [new S3Tag { Key = TagKey, Value = retention }, new S3Tag { Key = "sim2real", Value = Check }],
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes(Dumps(new JsonObject { ["retention"] = retention }))),
        });
        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "NoReadsWhileFrozen",
                    ["Effect"] = "Deny",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:{partition}:s3:::{bucket}/*",
                    ["Condition"] = new JsonObject
                    {
                        ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{TagKey}"] = "frozen" },
                        ["ArnEquals"] = new JsonObject { ["aws:PrincipalArn"] = roleArn },
                    },
                }),
            }),
        });
        return bucket;
    }

    /// <summary>
    /// Temporary credentials for `role_arn`, retrying while a new role's trust is not yet visible.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, string session)
    {
        var sts = ctx.Sts;
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session })).Credentials;
                return creds;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// GetObject body once access is granted; AccessDenied is retried until `budget_s` runs out.
    /// </summary>
    private static async Task<byte[]> ReadWhenAllowed(AmazonS3Client client, string bucket, string key, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        string? last = null;

        while (true)
        {
            try
            {
                return await S3Fidelity.GetBytes(client, bucket, key);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                last = exc.Message;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"{Py.Repr(key)} stayed AccessDenied for {budgetS:F0}s: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The refusal GetObject answers once a just-written deny is in force.
    /// </summary>
    private static async Task<(string, string)> RefusalWhenInForce(AmazonS3Client client, string bucket, string key, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            try
            {
                await S3Fidelity.GetBytes(client, bucket, key);
            }
            catch (AmazonServiceException exc)
            {
                return (exc.ErrorCode, exc.Message);
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"{Py.Repr(key)} in the frozen bucket was still readable after {budgetS:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
