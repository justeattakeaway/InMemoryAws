// Translated from behavioral/s3/check_bucket_tag_condition_key_admits_reads_only_from_the_matching_tagged_bucket_rejected_elsewhere.py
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

/// <summary>s3.bucket-tag-condition-key-admits-reads-only-from-the-matching-tagged-bucket-rejected-elsewhere</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketTagConditionKeyAdmitsReadsOnlyFromTheMatchingTaggedBucketRejectedElsewhere
{
    private const string Check = "bucket-tag-condition-key-admits-reads-only-from-the-matching-tagged-bucket-rejected-elsewhere";

    private const string TagKey = "stage";
    private const string Key = "reports/q1.json";

    /// <summary>
    /// With ABAC on, an identity policy conditioned on s3:BucketTag admits GetObject from the bucket whose
    /// tag matches and refuses the same read from a bucket whose tag holds another value. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-tag-condition-key-admits-reads-only-from-the-matching-tagged-bucket-rejected-elsewhere")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var released = await TaggedBucket(ctx, s3, "released");
        var drafted = await TaggedBucket(ctx, s3, "draft");

        var role = FidelityContext.UniqueName("sim2real-bkttag-reader-");
        var policyName = "released-stage-reads";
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => DropRole(iam, role, policyName), "NoSuchEntity"));
        var found = Py.FullMatch($@"arn:([^:]+):iam::{ctx.Account}:role/{Regex.Escape(role)}", roleArn);
        Ensure(found.Success, $"CreateRole returned {Py.Repr(roleArn)}");
        var partition = found.Groups[1].Value;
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
                    ["Resource"] = new JsonArray($"arn:{partition}:s3:::{released}/*", $"arn:{partition}:s3:::{drafted}/*"),
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"s3:BucketTag/{TagKey}"] = "released" } },
                }),
            }),
        });

        var session = FidelityContext.UniqueName("bkttag-");
        var reader = ctx.S3Client(credentials: await Assume(ctx, roleArn, session));
        double? left = ctx.TimeLeftSeconds;
        var budget = left is null ? 240.0 : Math.Max(20.0, Math.Min(240.0, left!.Value - 90.0));

        var body = await ReadWhenAllowed(reader, released, Key, budget);
        Ensure(Py.Equal(JsonNode.Parse(body), new JsonObject { ["stage"] = "released" }), $"the matching bucket served {Py.Repr(body)}");

        var want = ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: s3:GetObject on resource: \"arn:{partition}:s3:::{drafted}/{Key}\" because no identity-based policy allows the s3:GetObject action");
        var got = await Refusal(() => reader.GetObjectAsync(new GetObjectRequest { BucketName = drafted, Key = Key }));
        Ensure(got == want, $"a read from the bucket tagged 'draft' answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var ownerView = JsonNode.Parse((await S3Fidelity.GetBytes(s3, drafted, Key)));
        Ensure(Py.Equal(ownerView, new JsonObject { ["stage"] = "draft" }), $"the refused bucket's object now reads {Py.Repr(ownerView)}");
        var again = await S3Fidelity.GetBytes(reader, released, Key);
        Ensure(Py.Equal(again, body), $"the matching bucket stopped serving the same bytes: {Py.Repr(again)}");
    }

    /// <summary>
    /// `(code, message)` of the ClientError `fn` raises; a call that succeeds fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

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
    /// A bucket tagged `stage`, holding `_KEY`, with ABAC enabled; deleted at the end.
    /// </summary>
    private static async Task<string> TaggedBucket(FidelityContext ctx, AmazonS3Client s3, string stage)
    {
        var bucket = FidelityContext.UniqueName($"sim2real-bkttag-{stage}-").ToLowerInvariant();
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
            TagSet = [new S3Tag { Key = TagKey, Value = stage }, new S3Tag { Key = "sim2real", Value = Check }],
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes(Dumps(new JsonObject { ["stage"] = stage }))),
        });
        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
        var status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status.Value;
        Ensure(status == "Enabled", $"GetBucketAbac read {Py.Repr(status)} after enabling ABAC on {Py.Repr(stage)}");
        return bucket;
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
}
