// Translated from behavioral/sts/check_assume_role_trust_policy_principal_restriction_enforced.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-trust-policy-principal-restriction-enforced</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleTrustPolicyPrincipalRestrictionEnforced
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// A trust policy naming ONE principal (another role's session) lets that principal assume the role,
    /// refuses the caller with AccessDenied, and the named principal can still assume it afterwards.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-trust-policy-principal-restriction-enforced")]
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

        async Task<Credentials?> WaitAssumedCredentials(AmazonSecurityTokenServiceClient client, string roleArn, int timeoutS = 120, double intervalS = 3.0)
        {
            // A freshly-created or freshly-named trust relationship is eventually consistent.
            async Task<Credentials?> Probe()
            {
                try
                {
                    return (await client.AssumeRoleAsync(new AssumeRoleRequest
                    {
                        RoleArn = roleArn,
                        RoleSessionName = FidelityContext.UniqueName("sim2real-behav-probe-"),
                    })).Credentials;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            return await PollUntil(Probe, v => v is not null, timeoutS, intervalS, $"role {roleArn} became assumable");
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string)> CreateRole(JsonNode? trustPolicy, JsonNode? inlinePolicy = null, int maxSessionDuration = 3600)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(trustPolicy),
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

        // The named principal: a role the caller can assume, whose allow-all identity policy lets
        // its session call sts:AssumeRole.
        var (otherName, otherArn) = await CreateRole(await DefaultTrustPolicy(), AllowAllPolicy());
        var otherCreds = await WaitAssumedCredentials(sts, otherArn);
        var otherSts = ctx.StsClient(credentials: otherCreds!);

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = otherArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var (roleName, roleArn) = await CreateRole(trust?.DeepClone(), AllowAllPolicy());

        // Positive control: separates "the caller is denied" from "the role is unassumable".
        var positiveCreds = await WaitAssumedCredentials(otherSts, roleArn, timeoutS: 90);
        Ensure(
            !string.IsNullOrEmpty(positiveCreds?.AccessKeyId),
            $"the session assumed from {Py.Repr(otherArn)} is the one principal {Py.Repr(roleArn)} trusts and must be able to assume it");

        // The identical call as the caller, who is named nowhere in the trust policy.
        var refusal = new Dictionary<string, string>();

        async Task AssumeAsCaller()
        {
            try
            {
                await sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
                });
            }
            catch (AmazonServiceException exc)
            {
                refusal["message"] = exc.Message;
                throw;
            }
        }

        var code = await PollUntil(
            () => ErrorCode(AssumeAsCaller),
            c => c == "AccessDenied",
            timeoutS: 90,
            intervalS: 3.0,
            description: "trust policy denies the non-listed principal");
        Ensure(code == "AccessDenied", $"a role trusting only {otherArn} must not be assumable by anyone else, got code={Py.Repr(code)}");
        Ensure(
            refusal.GetValueOrDefault("message", "") == $"User: {(await sts.GetCallerIdentityAsync(
                new GetCallerIdentityRequest())).Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}",
            refusal.GetValueOrDefault("message", ""));

        // The named principal's access survives: a principal-specific restriction, not a shared
        // rate limit or a poisoned cache.
        var stillCreds = await WaitAssumedCredentials(otherSts, roleArn, timeoutS: 60);
        Ensure(
            !string.IsNullOrEmpty(stillCreds?.AccessKeyId),
            $"{Py.Repr(otherArn)} must still be able to assume {Py.Repr(roleArn)} after the caller's denial");
    }
}
