// Translated from behavioral/s3/check_bucket_resource_tag_grant_ignored_until_abac_is_enabled_rejected.py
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

/// <summary>s3.bucket-resource-tag-grant-ignored-until-abac-is-enabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketResourceTagGrantIgnoredUntilAbacIsEnabledRejected
{
    private const string Check = "bucket-resource-tag-grant-ignored-until-abac-is-enabled-rejected";

    private const string Team = "ledger";

    /// <summary>
    /// An identity grant keyed on the bucket's aws:ResourceTag matches only while bucket ABAC is on. With
    /// ABAC off the same role is refused GetObject; enabling it grants, disabling it refuses again.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-resource-tag-grant-ignored-until-abac-is-enabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var bucket = FidelityContext.UniqueName("sim2real-abacoff-").ToLowerInvariant();
        var conf = new PutBucketConfiguration
        {
            Tags = [new S3Tag { Key = "sim2real", Value = Check }, new S3Tag { Key = "team", Value = Team }],
        };
        // S3 refuses an explicit us-east-1 LocationConstraint, so it is sent only elsewhere.
        if (ctx.Region != "us-east-1")
        {
            conf.LocationConstraint = new BucketLocationConstraint(ctx.Region);
        }

        await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket, PutBucketConfiguration = conf });
        ctx.OnCleanup(Teardown(() => DropBucket(s3, bucket), "NoSuchBucket"));

        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "open/doc.txt",
            InputStream = new MemoryStream("open-body"u8.ToArray()),
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "gated/doc.txt",
            InputStream = new MemoryStream("gated-body"u8.ToArray()),
        });

        var status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status?.Value;
        Ensure(status != "Enabled", $"a new bucket reported ABAC {Py.Repr(status)} before it was enabled");

        var role = FidelityContext.UniqueName("sim2real-abacoff-");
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
        var policy = "read-by-bucket-tag";
        ctx.OnCleanup(Teardown(() => DropRole(iam, role, policy), "NoSuchEntity"));
        var partition = arn.Split(":").ToList()[1];
        Ensure(arn == $"arn:{partition}:iam::{ctx.Account}:role/{role}", $"role ARN has the form {Py.Repr(arn)}");
        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "Open",
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:{partition}:s3:::{bucket}/open/*",
                },
                new JsonObject
                {
                    ["Sid"] = "Gated",
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:{partition}:s3:::{bucket}/gated/*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:ResourceTag/team"] = Team } },
                }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = policy, PolicyDocument = Dumps(grant) });

        var session = FidelityContext.UniqueName("abacoff-");
        var creds = await WithBackoff(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = session })).Credentials,
            "AccessDenied");
        var reader = ctx.S3Client(credentials: creds);

        var openBody = await WithBackoff(() => S3Fidelity.GetBytes(reader, bucket, "open/doc.txt"), "AccessDenied");
        Ensure(Py.Equal(openBody, "open-body"u8.ToArray()), $"the unconditioned read returned {Py.Repr(openBody)}");

        var gatedKey = "gated/doc.txt";
        var expected = $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:GetObject on resource: \"arn:{partition}:s3:::{bucket}/{gatedKey}\" because no identity-based policy allows the s3:GetObject action";
        var got = await Refusal(() => reader.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = gatedKey }));
        Ensure(
            got == ("AccessDenied", expected),
            $"with ABAC off the bucket-tag grant should not match; got {Py.Repr(got)}, expected {Py.Repr(expected)}");

        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
        status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status.Value;
        Ensure(status == "Enabled", $"GetBucketAbac read {Py.Repr(status)} after enabling");

        var gatedBody = await WithBackoff(() => S3Fidelity.GetBytes(reader, bucket, gatedKey), "AccessDenied");
        Ensure(Py.Equal(gatedBody, "gated-body"u8.ToArray()), $"the tag-gated read returned {Py.Repr(gatedBody)} with ABAC on");

        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Disabled" } });
        status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status.Value;
        Ensure(status == "Disabled", $"GetBucketAbac read {Py.Repr(status)} after disabling");

        got = await UntilRefused(() => reader.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = gatedKey }));
        Ensure(
            got == ("AccessDenied", expected),
            $"with ABAC off again the grant should stop matching; got {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var stillOpen = await S3Fidelity.GetBytes(reader, bucket, "open/doc.txt");
        Ensure(Py.Equal(stillOpen, "open-body"u8.ToArray()), $"the unconditioned read now returned {Py.Repr(stillOpen)}");
    }

    /// <summary>
    /// Delete every object in `bucket`, then the bucket.
    /// </summary>
    private static async Task DropBucket(AmazonS3Client s3, string bucket)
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
    /// Call `fn` until it stops raising `code` (a grant still reaching S3 or STS).
    /// </summary>
    private static async Task<T> WithBackoff<T>(Func<Task<T>> fn, string code, int attempts = 10)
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

    /// <summary>
    /// Repeat `fn` until S3 refuses it, returning `(code, message)`; raise if it never does.
    /// </summary>
    private static async Task<(string, string)> UntilRefused(Func<Task> fn, int attempts = 10)
    {
        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return (exc.ErrorCode, exc.Message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail($"the call was still allowed after {attempts} attempts");
    }
}
