// Translated from behavioral/sts/check_e2e_session_tag_propagation_through_role_chain.py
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
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-session-tag-propagation-through-role-chain</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eSessionTagPropagationThroughRoleChain
{
    private static readonly (string, string)? Listed = ("ok", "ListObjectsV2 succeeded");

    /// <summary>
    /// A transitive session tag and SourceIdentity survive a two-hop role chain: the tag satisfies a
    /// bucket-policy condition and SourceIdentity is echoed at each hop, while an untagged chain gets the
    /// exact explicit-deny AccessDenied from the same condition.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-session-tag-propagation-through-role-chain")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on a session tag never refuses ListObjectsV2")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var s3 = ctx.S3;

        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleAName = FidelityContext.UniqueName("sim2real-behav-rolea-");
        var roleBName = FidelityContext.UniqueName("sim2real-behav-roleb-");
        var bucketName = FidelityContext.UniqueName("sim2real-behav-tagprop-");

        JsonNode? trustRoot = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
            }),
        };
        var roleAArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleAName, AssumeRolePolicyDocument = Dumps(trustRoot) })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleAName));

        JsonNode? trustFromA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleAArn },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
            }),
        };
        // A just-created role used as a trust principal can be rejected as MalformedPolicyDocument
        // until it propagates.
        var roleBArn = await PollUntil(
            () => TryCreateRoleWithPrincipal(iam, roleBName, Dumps(trustFromA)),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        ctx.OnCleanup(() => DeleteRole(iam, roleBName));

        JsonNode? listPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = $"arn:aws:s3:::{bucketName}",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleBName,
            PolicyName = "allow-list-bucket",
            PolicyDocument = Dumps(listPolicy),
        });

        var createKwargs = new PutBucketRequest { BucketName = bucketName };

        if (ctx.Region != "us-east-1")
        {
            createKwargs.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(createKwargs);
        ctx.OnCleanup(() => DeleteBucket(ctx.S3, bucketName));

        JsonNode? bucketPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "DenyWithoutProjectTag",
                ["Effect"] = "Deny",
                ["Principal"] = "*",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = $"arn:aws:s3:::{bucketName}",
                ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { ["aws:PrincipalTag/Project"] = "phoenix" } },
            }),
        };
        await PollUntil(() => TryPutBucketPolicy(s3, bucketName, bucketPolicy?.DeepClone()), ok => ok == true, timeoutS: 30, intervalS: 2);

        var session1 = await PollUntil(
            () => TryAssume(
                sts,
                roleAArn,
                FidelityContext.UniqueName("sess1-"),
                new AssumeRoleRequest
                {
                    Tags = [new StsTag { Key = "Project", Value = "phoenix" }],
                    TransitiveTagKeys = ["Project"],
                    SourceIdentity = "alice",
                }),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session1!.SourceIdentity == "alice",
            $"hop-1 AssumeRole must echo the SourceIdentity it set; expected 'alice', got {Py.Repr(session1?.SourceIdentity)}");
        var sts1 = ctx.StsClient(credentials: session1!.Credentials);

        var session2 = await PollUntil(
            () => TryAssume(sts1, roleBArn!, FidelityContext.UniqueName("sess2-"), new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session2!.SourceIdentity == "alice",
            $"hop-2 chained AssumeRole never re-specified SourceIdentity, so it must carry the hop-1 value 'alice' forward unchanged; got {Py.Repr(session2?.SourceIdentity)}");
        Ensure(
            session2!.AssumedRoleUser.Arn.Contains(roleBName, StringComparison.Ordinal),
            $"hop-2 session must be an assumption of role B ({Py.Repr(roleBName)}); AssumedRoleUser.Arn was {Py.Repr(session2!.AssumedRoleUser.Arn)}");
        var s32 = ctx.S3Client(credentials: session2!.Credentials);

        var okCode = await PollUntil(() => ListOutcome(s32, bucketName), r => r == Listed, timeoutS: 30, intervalS: 3);
        Ensure(
            okCode == Listed,
            $"the transitive Project=phoenix tag propagated through the chain must satisfy the bucket policy's StringNotEquals condition, allowing ListBucket; got error {Py.Repr(okCode)}");

        // Control chain: hop 1 sets no session tag.
        var session1Notag = await PollUntil(
            () => TryAssume(sts, roleAArn, FidelityContext.UniqueName("sess1b-"), new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session1Notag!.SourceIdentity is null,
            $"hop-1 of the control chain never set SourceIdentity, so the response must omit it; got {Py.Repr(session1Notag?.SourceIdentity)}");
        var sts1b = ctx.StsClient(credentials: session1Notag!.Credentials);
        var session2Notag = await PollUntil(
            () => TryAssume(sts1b, roleBArn!, FidelityContext.UniqueName("sess2b-"), new AssumeRoleRequest()),
            r => r is not null,
            timeoutS: 60,
            intervalS: 3);
        Ensure(
            session2Notag!.SourceIdentity is null,
            $"there is nothing to propagate through the control chain, so hop-2 must also omit SourceIdentity; got {Py.Repr(session2Notag?.SourceIdentity)}");
        var s32b = ctx.S3Client(credentials: session2Notag!.Credentials);

        var (deniedCode, deniedMessage) = (await PollUntil(() => ListOutcome(s32b, bucketName), r => r != Listed, timeoutS: 30, intervalS: 3))!.Value;
        Ensure(
            deniedCode == "AccessDenied",
            $"without the propagated Project tag, the same bucket policy condition must deny ListBucket with AccessDenied; got {Py.Repr(deniedCode)}");
        Ensure(
            deniedMessage == $"User: {session2Notag!.AssumedRoleUser.Arn} is not authorized to perform: s3:ListBucket on resource: \"arn:aws:s3:::{bucketName}\" with an explicit deny in a resource-based policy",
            deniedMessage);
    }

    /// <summary>
    /// (code, message) when ListObjectsV2 is refused; `_LISTED` when it succeeds.
    /// </summary>
    private static async Task<(string, string)?> ListOutcome(AmazonS3Client s3, string bucketName)
    {
        try
        {
            await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucketName });
        }
        catch (AmazonServiceException e)
        {
            var err = e;
            return (err.ErrorCode, err.Message);
        }

        return Listed;
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 60.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s; last={Py.Repr(last)}");
    }

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, AssumeRoleRequest kwargs)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(
                With(kwargs, r =>
                {
                    r.RoleArn = roleArn;
                    r.RoleSessionName = sessionName;
                }));
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "AccessDenied")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<string?> TryCreateRoleWithPrincipal(AmazonIdentityManagementServiceClient iam, string roleName, string trustDocJson)
    {
        try
        {
            return (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustDocJson })).Role.Arn;
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "MalformedPolicyDocument")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<bool?> TryPutBucketPolicy(AmazonS3Client s3, string bucketName, JsonNode? policyDoc)
    {
        try
        {
            await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucketName, Policy = Dumps(policyDoc) });
            return true;
        }
        catch (AmazonServiceException)
        {
            return false;
        }
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var policyName in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task DeleteBucket(AmazonS3Client s3, string bucketName)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucketName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }
}
