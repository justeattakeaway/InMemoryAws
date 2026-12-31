// Translated from behavioral/s3/check_bucket_tag_condition_list_on_a_differently_tagged_twin_denied.py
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

/// <summary>s3.bucket-tag-condition-list-on-a-differently-tagged-twin-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketTagConditionListOnADifferentlyTaggedTwinDenied
{
    private const string Check = "bucket-tag-condition-list-on-a-differently-tagged-twin-denied";

    /// <summary>
    /// An s3:BucketTag condition on ListBucket admits the bucket whose tag matches and refuses its twin.
    /// Both buckets have ABAC on; only the tag value differs, so the refusal names the condition alone.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-tag-condition-list-on-a-differently-tagged-twin-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var prod = await Bucket(ctx, s3, "sim2real-tagprod-", "prod");
        var dev = await Bucket(ctx, s3, "sim2real-tagdev-", "dev");

        var role = FidelityContext.UniqueName("sim2real-taglist-");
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
        var inline = "list-prod-tagged";
        ctx.OnCleanup(Teardown(() => Unrole(iam, role, inline), "NoSuchEntity"));
        var partition = arn.Split(":").ToList()[1];
        Ensure(arn == $"arn:{partition}:iam::{ctx.Account}:role/{role}", $"role ARN has the form {Py.Repr(arn)}");
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = inline,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:ListBucket",
                    ["Resource"] = new JsonArray($"arn:{partition}:s3:::{prod}", $"arn:{partition}:s3:::{dev}"),
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["s3:BucketTag/env"] = "prod" } },
                }),
            }),
        });

        var session = FidelityContext.UniqueName("taglist-");
        var creds = await Patient(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = session })).Credentials,
            "AccessDenied");
        var lister = ctx.S3Client(credentials: creds);

        var listed = await Patient(() => lister.ListObjectsV2Async(new ListObjectsV2Request { BucketName = prod }), "AccessDenied");
        List<string> keys = ((listed.S3Objects ?? []).Select(o => o.Key)).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(["a.txt", "b.txt"]), $"listing the prod-tagged bucket returned {Py.Repr(keys)}");

        var expected = $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:ListBucket on resource: \"arn:{partition}:s3:::{dev}\" because no identity-based policy allows the s3:ListBucket action";
        var got = await Refusal(() => lister.ListObjectsV2Async(new ListObjectsV2Request { BucketName = dev }));
        Ensure(got == ("AccessDenied", expected), $"listing the dev-tagged twin should be refused; got {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var again = (((await lister.ListObjectsV2Async(new ListObjectsV2Request { BucketName = prod })).S3Objects ?? []).Select(o => o.Key)).Order(StringComparer.Ordinal).ToList();
        Ensure(again.SequenceEqual(["a.txt", "b.txt"]), $"after the refusal the prod listing returned {Py.Repr(again)}");
    }

    /// <summary>
    /// Delete the bucket's objects page by page, then the bucket.
    /// </summary>
    private static async Task Purge(AmazonS3Client s3, string bucket)
    {
        await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
        {
            foreach (var entry in (page.S3Objects ?? []))
            {
                await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = entry.Key });
            }
        }

        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    private static async Task Unrole(AmazonIdentityManagementServiceClient iam, string role, string policy)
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
    /// Retry `fn` on `code` alone, backing off, while a new grant or setting propagates.
    /// </summary>
    private static async Task<T> Patient<T>(Func<Task<T>> fn, string code, int attempts = 10)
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
    /// A bucket tagged env=&lt;env&gt; at create, with ABAC on and two objects stored.
    /// </summary>
    private static async Task<string> Bucket(FidelityContext ctx, AmazonS3Client s3, string prefix, string env)
    {
        var name = FidelityContext.UniqueName(prefix).ToLowerInvariant();
        var conf = new PutBucketConfiguration
        {
            Tags = [new S3Tag { Key = "sim2real", Value = Check }, new S3Tag { Key = "env", Value = env }],
        };
        // S3 refuses an explicit us-east-1 LocationConstraint, so it is sent only elsewhere.
        if (ctx.Region != "us-east-1")
        {
            conf.LocationConstraint = new BucketLocationConstraint(ctx.Region);
        }

        await s3.PutBucketAsync(new PutBucketRequest { BucketName = name, PutBucketConfiguration = conf });
        ctx.OnCleanup(Teardown(() => Purge(s3, name), "NoSuchBucket"));
        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = name, AbacStatus = new AbacStatus { Status = "Enabled" } });

        foreach (var key in new[] { "a.txt", "b.txt" })
        {
            await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = name,
                Key = key,
                InputStream = new MemoryStream(Encoding.UTF8.GetBytes(key)),
            });
        }

        return name;
    }
}
