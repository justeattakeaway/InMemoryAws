// Translated from behavioral/sts/check_get_session_token_rejected_for_assumed_role_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-rejected-for-assumed-role-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenRejectedForAssumedRoleSession
{
    /// <summary>
    /// GetSessionToken is refused with AccessDenied and its exact message for assumed-role credentials,
    /// even when the role's allow-all policy would permit it.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-rejected-for-assumed-role-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // The (code, message) of a refused call. Raises when the call SUCCEEDS, so an over-permissive target is reported
        // as such rather than as a code mismatch.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected the call to be refused, but it SUCCEEDED: {Py.Repr(result)}");

        async Task<bool?> Succeeds(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException)
            {
                return false;
            }

            return true;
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
            // Freshly-issued temporary credentials are eventually consistent.
            var probe = ctx.StsClient(credentials: creds);
            await PollUntil(
                () => Succeeds(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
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
                try
                {
                    foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
                    {
                        try
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                        }
                        catch (AmazonServiceException exc)
                        {
                            if (exc.ErrorCode != "NoSuchEntity")
                            {
                                throw;
                            }
                        }
                    }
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

        // Positive control: rules out a blanket denial of GetSessionToken for every caller.
        var positive = await sts.GetSessionTokenAsync(new GetSessionTokenRequest());
        Ensure(
            !string.IsNullOrEmpty(positive.Credentials.SessionToken),
            $"positive control failed: base caller could not GetSessionToken, got {Py.Repr(positive)}");

        var (roleName, roleArn) = await CreateAssumableRole(inlinePolicy: AllowAllPolicy());
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
        });
        await WaitCredsActive(resp.Credentials);
        var client = ctx.StsClient(credentials: resp.Credentials);

        var (code, message) = await PollUntil(
            () => Refusal(() => client.GetSessionTokenAsync(new GetSessionTokenRequest())),
            r => r.Code != "InvalidClientTokenId",
            timeoutS: 30,
            intervalS: 3.0,
            description: "refusal past credential propagation");
        Ensure(code == "AccessDenied", $"expected AccessDenied for an assumed-role session calling GetSessionToken, got {Py.Repr(code)}");
        var expectedMessage = "Cannot call GetSessionToken with session credentials";
        Ensure(message == expectedMessage, $"expected the refusal message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }
}
