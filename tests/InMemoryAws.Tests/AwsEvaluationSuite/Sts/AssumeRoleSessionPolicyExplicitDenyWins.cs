// Translated from behavioral/sts/check_assume_role_session_policy_explicit_deny_wins.py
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

/// <summary>sts.assume-role-session-policy-explicit-deny-wins</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyExplicitDenyWins
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// An explicit Deny in the session policy overrides the role's Allow. The role has an allow-all
    /// identity policy and the session policy also allows everything but explicitly denies
    /// s3:ListAllMyBuckets. Explicit deny must win.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-explicit-deny-wins")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a session policy's Deny never refuses ListBuckets")]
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

        var (roleName, roleArn) = await CreateAssumableRole(inlinePolicy: AllowAllPolicy());
        var allowAllSessionPolicy = Dumps(AllowAllPolicy());
        var denySessionPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        });

        // --- Positive control: an allow-all session policy with no Deny must let the action
        // through. Without this, AccessDenied below would be indistinguishable from every scoped
        // session being denied regardless of the Deny statement.
        var control = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-ctrl-"),
            Policy = allowAllSessionPolicy,
        });
        await WaitCredsActive(control.Credentials);
        var controlS3 = ctx.S3Client(credentials: control.Credentials);
        var controlCode = await StableErrorCode(
            () => controlS3.ListBucketsAsync(new ListBucketsRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            controlCode == Ok,
            $"s3:ListAllMyBuckets must succeed under an allow-all session policy with no Deny, got code={Py.Repr(controlCode)}");

        // --- Break exactly one thing: the same allow-all statement, plus an explicit Deny for the
        // one action.
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            Policy = denySessionPolicy,
        });
        await WaitCredsActive(resp.Credentials);
        var scopedS3 = ctx.S3Client(credentials: resp.Credentials);
        var scopedIam = ctx.IamClient(credentials: resp.Credentials);

        var code = await StableErrorCode(() => scopedS3.ListBucketsAsync(new ListBucketsRequest()), ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(code == "AccessDenied", $"explicit Deny in the session policy must override the role's Allow, got code={Py.Repr(code)}");

        // --- Same session, independent action: the Deny is scoped to the one action, not a blanket
        // denial -- iam:ListRoles is allowed by the same two policies and must still succeed.
        var siblingCode = await StableErrorCode(
            () => scopedIam.ListRolesAsync(new ListRolesRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            siblingCode == Ok,
            $"iam:ListRoles is allowed by both the role's identity policy and the session policy, and must still succeed while only s3:ListAllMyBuckets is denied, got code={Py.Repr(siblingCode)}");

        // --- Restore: a fresh session on the same role, with the Deny statement removed, must let
        // the identical call succeed again -- proving the earlier denial was the Deny statement's
        // doing, not some other block on this role or account.
        var restored = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-restored-"),
            Policy = allowAllSessionPolicy,
        });
        await WaitCredsActive(restored.Credentials);
        var restoredS3 = ctx.S3Client(credentials: restored.Credentials);
        var restoredCode = await StableErrorCode(
            () => restoredS3.ListBucketsAsync(new ListBucketsRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            restoredCode == Ok,
            $"removing the Deny statement must restore s3:ListAllMyBuckets on an identical call, got code={Py.Repr(restoredCode)}");
    }
}
