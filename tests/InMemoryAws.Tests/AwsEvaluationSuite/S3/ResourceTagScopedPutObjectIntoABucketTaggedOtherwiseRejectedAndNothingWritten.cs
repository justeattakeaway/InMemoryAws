// Translated from behavioral/s3/check_resource_tag_scoped_put_object_into_a_bucket_tagged_otherwise_rejected_and_nothing_written.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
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

/// <summary>s3.resource-tag-scoped-put-object-into-a-bucket-tagged-otherwise-rejected-and-nothing-written</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourceTagScopedPutObjectIntoABucketTaggedOtherwiseRejectedAndNothingWritten
{
    private const string Check = "resource-tag-scoped-put-object-into-a-bucket-tagged-otherwise-rejected-and-nothing-written";

    private const string TagKey = "env";
    private const string Key = "uploads/build-17.txt";
    private static readonly byte[] Body = "artifact written by a tag-scoped role\n"u8.ToArray();

    /// <summary>
    /// A role granted PutObject and ListBucket on aws:ResourceTag/env=sandbox writes and lists in the
    /// sandbox ABAC bucket; the same calls on a bucket tagged env=prod are refused with AccessDenied, and
    /// the refused write leaves no object there. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.resource-tag-scoped-put-object-into-a-bucket-tagged-otherwise-rejected-and-nothing-written")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sandbox = await EnvBucket(ctx, s3, "sandbox");
        var prod = await EnvBucket(ctx, s3, "prod");

        var role = FidelityContext.UniqueName("sim2real-tagput-writer-");
        var policyName = "sandbox-writes";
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
        JsonNode? onlySandbox = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{TagKey}"] = "sandbox" } };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:PutObject",
                        ["Condition"] = onlySandbox?.DeepClone(),
                        ["Resource"] = new JsonArray($"arn:{partition}:s3:::{sandbox}/*", $"arn:{partition}:s3:::{prod}/*"),
                    },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:ListBucket",
                        ["Condition"] = onlySandbox?.DeepClone(),
                        ["Resource"] = new JsonArray($"arn:{partition}:s3:::{sandbox}", $"arn:{partition}:s3:::{prod}"),
                    }),
            }),
        });

        var session = FidelityContext.UniqueName("tagput-");
        var writer = ctx.S3Client(credentials: await Assume(ctx, roleArn, session));
        double? left = ctx.TimeLeftSeconds;
        var budget = left is null ? 240.0 : Math.Max(20.0, Math.Min(240.0, left!.Value - 90.0));

        await WriteWhenAllowed(writer, sandbox, budget);
        var stored = await S3Fidelity.GetBytes(s3, sandbox, Key);
        Ensure(Py.Equal(stored, Body), $"the sandbox write stored {Py.Repr(stored)}");
        var listed = ((await writer.ListObjectsV2Async(new ListObjectsV2Request { BucketName = sandbox })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(listed.SequenceEqual([Key]), $"the role listed the sandbox bucket as {Py.Repr(listed)}");

        var got = await Refusal(() => writer.PutObjectAsync(new PutObjectRequest
        {
            BucketName = prod,
            Key = Key,
            InputStream = new MemoryStream(Body),
        }));
        var want = Denied(ctx, partition, role, session, "s3:PutObject", $"arn:{partition}:s3:::{prod}/{Key}");
        Ensure(got == want, $"PutObject into the prod-tagged bucket answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absent = await S3Fidelity.HeadError(s3, prod, Key);
        Ensure(absent == ("404", "Not Found"), $"after the refused write HeadObject answered {Py.Repr(absent)}");

        got = await Refusal(() => writer.ListObjectsV2Async(new ListObjectsV2Request { BucketName = prod }));
        want = Denied(ctx, partition, role, session, "s3:ListBucket", $"arn:{partition}:s3:::{prod}");
        Ensure(got == want, $"ListObjectsV2 on the prod-tagged bucket answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var ownerListing = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = prod })).KeyCount;
        Ensure(ownerListing == 0, $"the prod bucket holds {Py.Repr(ownerListing)} keys after the refusals");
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
    /// An empty ABAC bucket tagged env=`env`; deleted at the end.
    /// </summary>
    private static async Task<string> EnvBucket(FidelityContext ctx, AmazonS3Client s3, string env)
    {
        var bucket = FidelityContext.UniqueName($"sim2real-tagput-{env}-").ToLowerInvariant();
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
            TagSet = [new S3Tag { Key = TagKey, Value = env }, new S3Tag { Key = "sim2real", Value = Check }],
        });
        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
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
    /// PutObject response once the grant admits the write; AccessDenied is retried until the budget.
    /// </summary>
    private static async Task<PutObjectResponse> WriteWhenAllowed(AmazonS3Client client, string bucket, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        string? last = null;

        while (true)
        {
            try
            {
                return await client.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) });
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
                throw Fail($"PutObject stayed AccessDenied for {budgetS:F0}s: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The AccessDenied S3 answers when no identity policy statement allows `action`.
    /// </summary>
    private static (string, string) Denied(FidelityContext ctx, string partition, string role, string session, string action, string resource)
    {
        return ("AccessDenied", $"User: arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/{session} is not authorized to perform: {action} on resource: \"{resource}\" because no identity-based policy allows the {action} action");
    }
}
