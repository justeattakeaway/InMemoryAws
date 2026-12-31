// Translated from behavioral/sts/check_assume_role_chaining_caps_duration_at_one_hour.py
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

/// <summary>sts.assume-role-chaining-caps-duration-at-one-hour</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleChainingCapsDurationAtOneHour
{
    /// <summary>
    /// A chained AssumeRole asking 7200s is refused ValidationError even though the role allows 2h; a 3600s
    /// chained session succeeds and its credentials resolve to the target role.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-chaining-caps-duration-at-one-hour")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // (code, message) of the error `fn` raises; AssertionError when it succeeds.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

        // `_refusal` retried while its code is one of `transient`.
        async Task<(string, string)?> StableRefusal<T>(Func<Task<T>> fn, List<string>? transient = null, int attempts = 8, double intervalS = 3.0)
        {
            transient ??= [];
            (string, string)? last = null;

            foreach (var _ in Enumerable.Range(0, attempts))
            {
                last = await Refusal(fn);

                if (!transient.Contains(last!.Value.Item1))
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

        async Task<T> RetryUntilTokenValid<T>(Func<Task<T>> fn, int timeoutS = 60, double intervalS = 2.0)
        {
            var transient = ("InvalidClientTokenId", "AccessDenied", "InvalidAccessKeyId");
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                try
                {
                    return await fn();
                }
                catch (Exception exc)
                {
                    var code = (exc as AmazonServiceException)?.ErrorCode;

                    if (!new[] { transient.Item1, transient.Item2, transient.Item3 }.Contains(code) || FidelityTime.Monotonic() >= deadline)
                    {
                        throw;
                    }

                    await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
                }
            }
        }

        async Task WaitCredsActive(Credentials creds)
        {
            var probe = ctx.StsClient(credentials: creds);

            async Task<bool?> Active()
            {
                try
                {
                    await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                }
                catch (AmazonServiceException)
                {
                    return false;
                }

                return true;
            }

            await PollUntil(Active, ok => ok == true, timeoutS: 60, intervalS: 2.0, description: "temporary credentials became active");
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

        iam = ctx.Iam;

        var account = await AccountId();
        // Role A: assumable by the account principal, allowed to assume anything.
        JsonNode? aPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        var (aName, aArn) = await CreateAssumableRole(inlinePolicy: aPolicy?.DeepClone());
        // Role B: 2h max session, assumable by anyone in the account (incl. role A).
        var (bName, bArn) = await CreateAssumableRole(maxSessionDuration: 7200);

        var first = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = aArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-chain-a-"),
        });
        await WaitCredsActive(first.Credentials);
        var client = ctx.StsClient(credentials: first.Credentials);

        var sessionB = FidelityContext.UniqueName("sim2real-behav-chain-b-");

        // A 2h chained session is refused (1h ceiling for role chaining).
        var (code, message) = (await StableRefusal(
            () => client.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = bArn, RoleSessionName = sessionB, DurationSeconds = 7200 }),
            ["AccessDenied", "InvalidClientTokenId"]))!.Value;
        Ensure(code == "ValidationError", code);
        Ensure(message == "The requested DurationSeconds exceeds the 1 hour session limit for roles assumed by role chaining.", message);

        // ...but a 1h chained session works, and the identity reflects role B.
        var chained = await RetryUntilTokenValid(() => client.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = bArn,
            RoleSessionName = sessionB,
            DurationSeconds = 3600,
        }));
        var expectedArn = $"arn:aws:sts::{account}:assumed-role/{bName}/{sessionB}";
        Ensure(chained.AssumedRoleUser.Arn == expectedArn, Py.Repr(chained.AssumedRoleUser));

        var chainedClient = ctx.StsClient(credentials: chained.Credentials);
        await WaitCredsActive(chained.Credentials);
        var whoami = await chainedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(whoami.Arn == expectedArn, Py.Repr((expectedArn, whoami)));
    }
}
