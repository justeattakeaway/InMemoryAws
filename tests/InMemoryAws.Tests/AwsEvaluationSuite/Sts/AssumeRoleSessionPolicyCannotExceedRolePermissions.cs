// Translated from behavioral/sts/check_assume_role_session_policy_cannot_exceed_role_permissions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-policy-cannot-exceed-role-permissions</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyCannotExceedRolePermissions
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// An allow-all session policy cannot broaden a role that only grants sts:GetCallerIdentity: that call
    /// still succeeds but s3:ListAllMyBuckets is AccessDenied, because effective permissions are the
    /// intersection of the role policy and the session policy.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-cannot-exceed-role-permissions")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a session reaches buckets its role's policy does not grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        async Task<string?> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }

            return Ok;
        }

        async Task<string?> StableErrorCode<T>(Func<Task<T>> fn, List<string?>? transient = null, int attempts = 8, double intervalS = 3.0)
        {
            transient ??= [];
            string? last = null;

            foreach (var _ in Enumerable.Range(0, attempts))
            {
                last = await ErrorCode(fn);

                if (!transient.Contains(last))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            return last;
        }

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 1.0, string description = "condition")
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

            throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // Freshly-issued temp creds are eventually consistent; poll on every target.
            var probe = ctx.StsClient(credentials: creds);
            await PollUntil(
                async () => await ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())) == Ok,
                ok => ok == true,
                timeoutS: 60,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> DefaultTrustPolicy()
        {
            // Trust the current account root for the three session actions we exercise.
            var accountId = await AccountId();
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
                }),
            };
        }

        async Task WaitRoleAssumable(string roleArn, int timeoutS = 120, double intervalS = 3.0)
        {
            async Task<bool?> Probe()
            {
                try
                {
                    await sts.AssumeRoleAsync(new AssumeRoleRequest
                    {
                        RoleArn = roleArn,
                        RoleSessionName = FidelityContext.UniqueName("sim2real-behav-probe-"),
                    });
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            await PollUntil(Probe, v => v == true, timeoutS, intervalS, $"role {roleArn} became assumable");
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string)> CreateAssumableRole(JsonNode? trustPolicy = null, int maxSessionDuration = 3600, JsonNode? inlinePolicy = null)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            JsonNode? policy = trustPolicy ?? await DefaultTrustPolicy();
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(policy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            });

            async Task DropRole()
            {
                // NoSuchEntity means the role or policy is already gone; anything else is a real failure.
                try
                {
                    foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
                    {
                        try
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                        }
                        catch (NoSuchEntityException){  }
                    }

                    await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
                }
                catch (NoSuchEntityException){  }
            }

            ctx.OnCleanup(DropRole);
            var roleArn = resp.Role.Arn;

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            await WaitRoleAssumable(roleArn);
            return (roleName, roleArn);
        }

        JsonNode? AllowAllPolicy()
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
            };
        }

        iam = ctx.Iam;

        JsonNode? narrow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray((JsonNode?)"sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        var (roleName, roleArn) = await CreateAssumableRole(inlinePolicy: narrow?.DeepClone());

        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            Policy = Dumps(AllowAllPolicy()),
        });
        var creds = resp.Credentials;
        await WaitCredsActive(creds);

        var scopedS3 = ctx.S3Client(credentials: creds);
        var scopedSts = ctx.StsClient(credentials: creds);

        // Positive control: rules out a target that denies every call from assumed credentials.
        var positiveCode = await StableErrorCode(
            () => scopedSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(positiveCode == Ok, $"role's own identity policy grants sts:GetCallerIdentity, expected success, got code={Py.Repr(positiveCode)}");

        var code = await StableErrorCode(() => scopedS3.ListBucketsAsync(new ListBucketsRequest()), ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            code == "AccessDenied",
            $"session policy must not grant permissions beyond the role's identity-based policy, got code={Py.Repr(code)}");
    }
}
