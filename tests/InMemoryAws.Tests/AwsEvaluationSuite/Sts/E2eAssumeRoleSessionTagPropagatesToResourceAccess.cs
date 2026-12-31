// Translated from behavioral/sts/check_e2e_assume_role_session_tag_propagates_to_resource_access.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-assume-role-session-tag-propagates-to-resource-access</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eAssumeRoleSessionTagPropagatesToResourceAccess
{
    /// <summary>
    /// A role's tag-gated inline policy allows a downstream resource action (here, assuming a SECOND role,
    /// via role chaining) only when the session tag matches; an explicit Deny refuses a freshly-assumed
    /// session the same action, and restoring it re-allows.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-assume-role-session-tag-propagates-to-resource-access")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleAName = FidelityContext.UniqueName("sim2real-behav-tagrolea-");
        JsonNode? trustPolicyA = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleAArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleAName, AssumeRolePolicyDocument = Dumps(trustPolicyA) })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleAName }));

        var roleBName = FidelityContext.UniqueName("sim2real-behav-tagroleb-");
        JsonNode? trustPolicyB = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleBArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleBName, AssumeRolePolicyDocument = Dumps(trustPolicyB) })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleBName }));

        var policyName = "tag-gated-assume-role-b";
        JsonNode? tagGatedPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Resource"] = roleBArn,
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/department"] = "engineering" } },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleAName,
            PolicyName = policyName,
            PolicyDocument = Dumps(tagGatedPolicy),
        });
        var policyDeleted = new Dictionary<string, bool> { ["done"] = false };

        async Task CleanupPolicy()
        {
            if (!policyDeleted["done"])
            {
                await Ignore(
                    () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleAName, PolicyName = policyName }),
                    "NoSuchEntity");
            }
        }

        ctx.OnCleanup(CleanupPolicy);

        List<StsTag> sessionTags = [new StsTag { Key = "department", Value = "engineering" }];

        // Assume role A once and retry only the chained call: a fresh STS session takes a few
        // seconds to become consistent, and re-assuming on each retry would restart that window.
        var assumed = await RetryUntilSuccess(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleAArn, RoleSessionName = "tag-gated-session", Tags = sessionTags }),
            timeoutS: 90.0,
            intervalS: 3.0);
        var creds = assumed.Credentials;
        var client = ctx.StsClient(credentials: creds);

        async Task<AssumeRoleResponse> ChainAllowed()
        {
            // The gated action is a chained AssumeRole: GetCallerIdentity needs no permission, and
            // IAM calls sign as us-east-1, which a regional STS session cannot do
            // (SignatureDoesNotMatch). Raises if denied.
            return await client.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleBArn, RoleSessionName = "chained-session" });
        }

        var chainResp = await RetryUntilSuccess(ChainAllowed, timeoutS: 90.0, intervalS: 3.0);
        // Prove the chained session really is role B's, not just that assume_role did not raise.
        var chainedIdentity = (await ctx.StsClient(credentials: chainResp.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            chainedIdentity.Contains($":assumed-role/{roleBName}/", StringComparison.Ordinal),
            $"a tag-matching session chained into role B must read back as role B's own identity; independent get_caller_identity returned {Py.Repr(chainedIdentity)}");

        // An explicit Deny (rather than deleting the Allow) wins over any Allow, so the refusal does
        // not depend on an absence-of-Allow propagating.
        JsonNode? denyPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "sts:AssumeRole", ["Resource"] = roleBArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleAName, PolicyName = policyName, PolicyDocument = Dumps(denyPolicy) });

        var assumed2 = await RetryUntilSuccess(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleAArn, RoleSessionName = "tag-gated-session-2", Tags = sessionTags }),
            timeoutS: 30.0,
            intervalS: 3.0);
        var client2 = ctx.StsClient(credentials: assumed2.Credentials);

        // STS caches an Allow decision for a (target role, calling principal) pair for several
        // minutes after the grant is withdrawn, so poll for the refusal instead of asserting on the
        // first attempt.
        var sentinelAllowed = "__allowed__";

        async Task<(string? Code, object Result)> ChainAttempt()
        {
            try
            {
                return (sentinelAllowed, await client2.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleBArn,
                    RoleSessionName = "chained-session-2",
                }));
            }
            catch (Exception exc)
            {
                return (ClientErrorCode(exc), exc);
            }
        }

        var (code, result) = await RetryUntil(ChainAttempt, r => r.Code != sentinelAllowed, timeoutS: 650.0, intervalS: 10.0);
        Ensure(
            code == "AccessDenied",
            $"a session assumed after role A's policy was overwritten with an explicit Deny must be refused sts:AssumeRole on role B with AccessDenied; got {Py.Repr(code)} ({Py.Repr(result)})");
        var message = ((AmazonServiceException)result).Message;
        Ensure(
            message == $"User: arn:aws:sts::{accountId}:assumed-role/{roleAName}/tag-gated-session-2 is not authorized to perform: sts:AssumeRole on resource: {roleBArn}",
            Py.Repr(message));

        // The refusal blocked the chain; it did not substitute a different identity.
        var deniedIdentity = (await client2.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            deniedIdentity.Contains($":assumed-role/{roleAName}/", StringComparison.Ordinal),
            $"the denied session must still read back as role A's own identity; got {Py.Repr(deniedIdentity)}");

        // Restoring the Allow must re-enable the identical chain, ruling out a one-way lockout.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleAName,
            PolicyName = policyName,
            PolicyDocument = Dumps(tagGatedPolicy),
        });

        async Task<string> ChainRestored()
        {
            var assumed3 = await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleAArn,
                RoleSessionName = "tag-gated-session-3",
                Tags = sessionTags,
            });
            var client3 = ctx.StsClient(credentials: assumed3.Credentials);
            var resp3 = await client3.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleBArn, RoleSessionName = "chained-session-3" });
            return (await ctx.StsClient(credentials: resp3.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        }

        var restoredIdentity = await RetryUntilSuccess(ChainRestored, timeoutS: 150.0, intervalS: 5.0);
        Ensure(
            restoredIdentity.Contains($":assumed-role/{roleBName}/", StringComparison.Ordinal),
            $"restoring role A's tag-gated Allow must let an identically-tagged session chain into role B again; independent get_caller_identity on the restored chain returned {Py.Repr(restoredIdentity)}");
    }

    private static string? ClientErrorCode(Exception exc) => (exc as AmazonServiceException)?.ErrorCode;

    private static async Task<T> RetryUntilSuccess<T>(Func<Task<T>> fn, double timeoutS, double intervalS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"operation never succeeded within {timeoutS}s: {lastExc?.Message}");
    }

    private static async Task<T> RetryUntil<T>(Func<Task<T>> fn, Func<T, bool> predicate, double timeoutS, double intervalS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await fn();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s (last={Py.Repr(last)})");
    }
}
