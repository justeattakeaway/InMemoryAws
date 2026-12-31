// Translated from behavioral/s3/check_abac_policy_enforcement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using S3Tag = Amazon.S3.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.abac-policy-enforcement</summary>
[Category("AwsEvaluationSuite")]
public sealed class AbacPolicyEnforcement
{
    /// <summary>
    /// With bucket ABAC on, a policy matching aws:PrincipalTag to aws:ResourceTag gates GetObject. A
    /// session whose tag mismatches the bucket's is denied; a matching session is allowed.
    /// </summary>
    [Test]
    [DisplayName("s3.abac-policy-enforcement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, s3);
        var key = "tagged-object.txt";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream("finance-only-data"u8.ToArray()),
        });

        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new S3Tag { Key = "Team", Value = "Finance" }] });

        await s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = "Enabled" } });
        var status = (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus;
        Ensure(status.Status.Value == "Enabled", $"expected ABAC Enabled, got {Py.Repr(status)}");

        var roleArn = await CreateAssumableRole(
            ctx,
            ctx.Iam,
            ctx.Sts,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:ResourceTag/Team"] = "${aws:PrincipalTag/Team}" } },
                }),
            });

        var roleName = Py.RSplit(roleArn, "/", 1)[1];
        var mismatchedSession = FidelityContext.UniqueName("sess-");
        var mismatched = await AssumeRoleClient(
            ctx,
            roleArn,
            sessionTags: [new StsTag { Key = "Team", Value = "Marketing" }],
            sessionName: mismatchedSession);
        var (code, message) = await ClientError(() => mismatched.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }));
        Ensure(code == "AccessDenied", $"expected AccessDenied for a tag-mismatched ABAC principal, got {code}");
        var expected = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{mismatchedSession} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{key}\" because no identity-based policy allows the s3:GetObject action";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var matched = await AssumeRoleClient(
            ctx,
            roleArn,
            sessionTags: [new StsTag { Key = "Team", Value = "Finance" }],
            sessionName: FidelityContext.UniqueName("sess-"));
        var resp = await matched.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        Ensure(Py.Equal(await S3Fidelity.ReadBody(resp), "finance-only-data"u8.ToArray()), "expected a tag-matched ABAC principal to succeed");
    }

    /// <summary>
    /// Empty a bucket (objects + versions + delete markers) then delete it; best-effort teardown.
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
        var name = FidelityContext.UniqueName("sim2real-behav-bkt-");
        var paramsValue = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => DeleteBucket(s3, name));
        return name;
    }

    /// <summary>
    /// Call fn(); return the ClientError's (Code, Message). An unexpected SUCCESS raises, so a target that
    /// accepts a call real AWS refuses cannot read as a code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Create an IAM role trusted by this account's root with an inline permission policy. Returns the role
    /// ARN; teardown is registered.
    /// </summary>
    private static async Task<string> CreateAssumableRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts, JsonNode? permissionPolicy)
    {
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var resp = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust) });
        var roleArn = resp.Role.Arn;
        var policyName = $"{roleName}-perms";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(permissionPolicy),
        });
        ctx.OnCleanup(() => DeleteRole(iam, roleName, policyName));
        return roleArn;
    }

    /// <summary>
    /// AssumeRole as `session_name` (retrying while IAM propagates) and return a `service` client from the
    /// temp credentials. Also verifies the credentials with a throwaway STS GetCallerIdentity so a
    /// subsequent call doesn't fail with a transient InvalidClientTokenId.
    /// </summary>
    private static async Task<AmazonS3Client> AssumeRoleClient(FidelityContext ctx, string roleArn, List<StsTag> sessionTags, string sessionName, int maxAttempts = 12)
    {
        var sts = ctx.Sts;
        Credentials? creds = null;
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                var kwargs = new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName };

                if (sessionTags.Count > 0)
                {
                    kwargs.Tags = sessionTags;
                }

                creds = (await sts.AssumeRoleAsync(kwargs)).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (creds is null)
        {
            Ensure(lastExc is not null, "AssumeRole exhausted its retries with no captured exception");
            throw lastExc;
        }

        var credKwargs = creds!;
        var probe = ctx.StsClient(credentials: credKwargs);
        AmazonServiceException? probeExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                probeExc = null;
                break;
            }
            catch (AmazonServiceException exc)
            {
                probeExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (probeExc is not null)
        {
            throw probeExc;
        }

        return ctx.S3Client(credentials: credKwargs);
    }
}
