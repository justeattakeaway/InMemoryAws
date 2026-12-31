// Translated from behavioral/s3/check_bucket_namespace_condition_key_denied_global_create.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-namespace-condition-key-denied-global-create</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketNamespaceConditionKeyDeniedGlobalCreate
{
    private const string Check = "bucket-namespace-condition-key-denied-global-create";

    /// <summary>
    /// A policy denying s3:CreateBucket unless s3:x-amz-bucket-namespace is account-regional lets the
    /// principal create an account-regional bucket and refuses its global-namespace create. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/gpbucketnamespaces.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-namespace-condition-key-denied-global-create")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var prefix = FidelityContext.UniqueName("sim2real-nscond-").ToLowerInvariant();
        var regional = $"{prefix}-{ctx.Account}-{ctx.Region}-an";
        var plain = $"{prefix}-g";

        var roleName = FidelityContext.UniqueName("sim2real-nscond-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Principal"] = new JsonObject
                {
                    ["AWS"] = $"arn:{(await sts.GetCallerIdentityAsync(
                        new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1]}:iam::{ctx.Account}:root",
                },
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var partition = role.Arn.Split(":").ToList()[1];
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:CreateBucket", ["Resource"] = $"arn:{partition}:s3:::{prefix}-*" },
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = "s3:CreateBucket",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { ["s3:x-amz-bucket-namespace"] = "account-regional" } },
                }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "namespace-guard",
            PolicyDocument = Dumps(policy),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "namespace-guard" }),
            "NoSuchEntity"));

        var granted = await UntilAllowed(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = "namespace-guard" })).Credentials);
        var creds = granted;
        var guarded = ctx.S3Client(credentials: creds);
        var caller = (await ctx.StsClient(credentials: creds).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;

        // Both deletes registered before either create, so an unexpected acceptance is removed too.
        ctx.OnCleanup(Teardown(() => s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = plain }), "NoSuchBucket"));
        ctx.OnCleanup(Teardown(() => s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = regional }), "NoSuchBucket"));
        await UntilAllowed(() => guarded.PutBucketAsync(CreateArgs(ctx, regional, "account-regional")));
        var made = await Poll(() => HeadStatus(s3, regional), v => v == "200", $"HeadBucket on {regional}", ctx);
        Ensure(made == "200", $"the account-regional bucket the policy allows reads HeadBucket {Py.Repr(made)}");

        var got = await Refused(() => guarded.PutBucketAsync(CreateArgs(ctx, plain)));
        var want = ("AccessDenied", $"User: {caller} is not authorized to perform: s3:CreateBucket on resource: \"arn:{partition}:s3:::{plain}\" with an explicit deny in an identity-based policy");
        Ensure(got == want, $"the global-namespace create answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absent = await HeadStatus(s3, plain);
        Ensure(absent == "404", $"after the denied create HeadBucket gave {Py.Repr(absent)}, expected 404");
    }

    /// <summary>
    /// Read until `done(value)` holds, within the check's budget; raise naming the last value.
    /// </summary>
    private static async Task<string> Poll(Func<Task<string>> read, Func<string, bool> done, string what, FidelityContext ctx, double cap = 60.0)
    {
        double? left = ctx.TimeLeftSeconds;
        var limit = left is null ? cap : Math.Max(5.0, Math.Min(cap, left!.Value - 30.0));
        var deadline = FidelityTime.Monotonic() + limit;

        while (true)
        {
            var value = await read();

            if (done(value))
            {
                return value;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"{what} never settled; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>
    /// (code, message) of the refusal `call` raises; an accepted call fails the check.
    /// </summary>
    private static async Task<(string, string)> Refused(Func<Task<PutBucketResponse>> call)
    {
        PutBucketResponse answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message);
        }

        var status = (int)answer.HttpStatusCode;
        throw Fail($"the request was accepted with HTTP {Py.Repr(status)}");
    }

    /// <summary>
    /// Run `call`, retrying only AccessDenied while a new role and its policy propagate.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> call, int attempts = 10)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1)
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
    /// The HTTP status HeadBucket answers for `bucket`, as a string.
    /// </summary>
    private static async Task<string> HeadStatus(AmazonS3Client s3, string bucket)
    {
        try
        {
            return $"{(int)(await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket })).HttpStatusCode}";
        }
        catch (AmazonServiceException exc)
        {
            // S3 answers HEAD with no body, so boto3 reports its status as the code.
            return $"{(int)exc.StatusCode}";
        }
    }

    private static PutBucketRequest CreateArgs(FidelityContext ctx, string bucket, string? bucketNamespace = null)
    {
        var args = new PutBucketRequest { BucketName = bucket, BucketNamespace = bucketNamespace };

        if (ctx.Region != "us-east-1")
        {
            args.BucketRegionName = ctx.Region;
        }

        return args;
    }
}
