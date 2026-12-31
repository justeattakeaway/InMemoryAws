// Translated from behavioral/sts/check_assume_role_concurrent_calls_produce_unique_credentials.py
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

/// <summary>sts.assume-role-concurrent-calls-produce-unique-credentials</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleConcurrentCallsProduceUniqueCredentials
{
    /// <summary>
    /// Concurrent AssumeRole calls against the same role each get distinct, non-colliding credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-concurrent-calls-produce-unique-credentials")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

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

        var (roleName, roleArn) = await CreateAssumableRole();
        var sessionNames = Enumerable.Range(0, 8).Select(i => FidelityContext.UniqueName($"sim2real-behav-sess-{i}-")).ToList();

        Func<Task<AssumeRoleResponse>> MakeCall(string sessionName)
        {
            // Trust-policy propagation is per-STS-node eventually consistent, so a racer
            // can still see AccessDenied right after warmup succeeded on another node.
            // Retry only that transient so a genuine authorization failure still surfaces.
            async Task<AssumeRoleResponse> Call()
            {
                Exception? last = null;

                foreach (var _ in Enumerable.Range(0, 8))
                {
                    try
                    {
                        return await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
                    }
                    catch (Exception exc)
                    {
                        last = exc;
                        var code = (exc as AmazonServiceException)?.ErrorCode;

                        if (code != "AccessDenied")
                        {
                            throw;
                        }

                        await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
                    }
                }

                throw last!;
            }

            return Call;
        }

        async Task<(string Name, AssumeRoleResponse? Answer, Exception? Error)> Race(string sessionName)
        {
            try
            {
                return (sessionName, await MakeCall(sessionName)(), null);
            }
            catch (Exception exc)
            {
                return (sessionName, null, exc);
            }
        }

        (string Name, AssumeRoleResponse? Answer, Exception? Error)[] results;
        using (ctx.Concurrently())
        {
            results = await Task.WhenAll(sessionNames.Select(name => FidelityTime.Run(() => Race(name))));
        }

        var successes = results.Where(r => r.Error is null).Select(r => (r.Name, Answer: r.Answer!)).ToList();
        var failures = results.Where(r => r.Error is not null).Select(r => r.Error!.GetType().Name).ToList();
        Ensure(successes.Count == sessionNames.Count, Py.Repr(failures));

        var accessKeyIds = successes.Select(r => r.Answer.Credentials.AccessKeyId).ToHashSet();
        var sessionTokens = successes.Select(r => r.Answer.Credentials.SessionToken).ToHashSet();
        Ensure(accessKeyIds.Count == sessionNames.Count, "AccessKeyId collision under concurrency");
        Ensure(sessionTokens.Count == sessionNames.Count, "SessionToken collision under concurrency");

        // Independent read at the destination: use each issued credential set to call
        // GetCallerIdentity (a different operation than AssumeRole, through a client built
        // from nothing but the returned keys) and confirm it resolves to that session's own
        // assumed-role identity, not merely a distinct opaque token string.
        string ExpectedAssumedRoleArn(string sessionName)
        {
            var partition = roleArn.Split(":").ToList()[1];
            var accountId = roleArn.Split(":").ToList()[4];
            var roleNamePart = roleArn.Split("/").ToList()[^1];
            return $"arn:{partition}:sts::{accountId}:assumed-role/{roleNamePart}/{sessionName}";
        }

        var identities = new Dictionary<string, string>();
        foreach (var (sn, r) in successes)
        {
            var callerClient = ctx.StsClient(credentials: r.Credentials);
            var identity = await callerClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            var expectedArn = ExpectedAssumedRoleArn(sn);
            Ensure(
                identity.Arn == expectedArn,
                $"GetCallerIdentity via session {Py.Repr(sn)}'s credentials returned Arn={Py.Repr(identity.Arn)}, expected {Py.Repr(expectedArn)}");
            identities[sn] = identity.Arn;
        }

        Ensure(
            identities.Values.ToHashSet().Count == sessionNames.Count,
            $"GetCallerIdentity resolved colliding identities across concurrent sessions: {Py.Repr(identities)}");
    }
}
