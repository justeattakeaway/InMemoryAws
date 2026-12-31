// Translated from behavioral/sts/check_concurrent_role_trust_policy_update_and_assume_role_race_consistent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.concurrent-role-trust-policy-update-and-assume-role-race-consistent</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentRoleTrustPolicyUpdateAndAssumeRoleRaceConsistent
{
    /// <summary>
    /// AssumeRole calls racing a trust-policy update each end in a clean success (a usable session) or
    /// AccessDenied, GetRole then returns the new principal, and a fresh role with the new document admits
    /// only its named user and denies the caller.
    /// </summary>
    [Test]
    [DisplayName("sts.concurrent-role-trust-policy-update-and-assume-role-race-consistent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var caller = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var accountId = caller.Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-trustrace-");
        var otherUserName = FidelityContext.UniqueName("sim2real-behav-trustrace-other-");

        // A user that is NOT the caller: swapping the trust Principal from the account root to this
        // user gives a condition-free signal of which policy version a call observed.
        List<IamTag> tagsKv = 
        [
            new IamTag { Key = "sim2real:managed", Value = "true" },
            new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" },
        ];
        var otherUserArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = otherUserName, Tags = tagsKv })).User.Arn;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = otherUserName }));
        var otherKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = otherUserName })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = otherUserName, AccessKeyId = otherKey.AccessKeyId }));

        JsonNode? openTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        JsonNode? gatedTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = otherUserArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };

        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(openTrust),
            Tags = tagsKv,
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        // A brand-new IAM principal is briefly rejected as an invalid trust-policy principal
        // (MalformedPolicyDocument: "Invalid principal in policy").
        async Task<T> RetryUntilPrincipalPropagates<T>(Func<Task<T>> fn, int timeoutS = 30)
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                try
                {
                    return await fn();
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "MalformedPolicyDocument" || FidelityTime.Monotonic() >= deadline)
                    {
                        throw;
                    }

                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                }
            }
        }

        async Task<Attempt> TryAssume(AmazonSecurityTokenServiceClient? client = null)
        {
            client = client ?? sts;
            var kwargs = new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Py.Head(FidelityContext.UniqueName("sess-"), 64) };

            try
            {
                var resp = await client.AssumeRoleAsync(kwargs);
                return new Attempt(true, null, null, resp.Credentials);
            }
            catch (AmazonServiceException exc)
            {
                return new Attempt(false, exc.ErrorCode, exc.Message, null);
            }
        }

        // New roles have a short IAM propagation lag before they can actually be assumed.
        var deadline = FidelityTime.Monotonic() + 30;
        Attempt? baseline = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            baseline = await TryAssume();

            if (baseline.Success)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(baseline is not null && baseline.Success, $"role never became assumable under the open trust policy: {baseline}");

        Attempt[] raceResults;
        using (ctx.Concurrently())
        {
            var updateFuture = FidelityTime.Run(() => RetryUntilPrincipalPropagates(
                () => iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = Dumps(gatedTrust) })));
            var raceFutures = Enumerable.Range(0, 12).Select(_ => FidelityTime.Run(() => TryAssume())).ToList();
            await updateFuture;
            raceResults = await Task.WhenAll(raceFutures);
        }

        var callerArn = caller.Arn;

        foreach (var result in raceResults)
        {
            Ensure(
                result.ErrorCode is null or "AccessDenied",
                $"unexpected outcome during the trust-policy race: {Py.Str(result.ErrorCode)}");

            if (result.ErrorCode == "AccessDenied")
            {
                Ensure(
                    result.ErrorMessage == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}",
                    $"{result}");
            }
        }

        // A mid-race success must be a usable session; fresh STS credentials can take an instant
        // to become usable.
        var successes = raceResults.Where(r => r.Success).ToList();

        if (successes.Count > 0)
        {
            var sampleCreds = successes[0].Creds!;
            var sampleClient = ctx.StsClient(credentials: sampleCreds);
            var verifyDeadline = FidelityTime.Monotonic() + 15;
            GetCallerIdentityResponse? identity = null;
            AmazonServiceException? lastVerifyExc = null;

            while (FidelityTime.Monotonic() < verifyDeadline)
            {
                try
                {
                    identity = await sampleClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                    break;
                }
                catch (AmazonServiceException exc)
                {
                    lastVerifyExc = exc;
                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                }
            }

            Ensure(identity is not null, $"race-issued session credentials never became usable: {lastVerifyExc?.Message}");
            Ensure(identity!.Arn.Contains(roleName, StringComparison.Ordinal), identity!.Arn);
        }

        // GetRole can lag slightly behind UpdateAssumeRolePolicy.
        var reprDeadline = FidelityTime.Monotonic() + 30;
        JsonNode? storedPrincipal = null;
        JsonNode? storedPolicy = null;

        while (FidelityTime.Monotonic() < reprDeadline)
        {
            storedPolicy = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument);
            storedPrincipal = storedPolicy!["Statement"]![0]!["Principal"]!["AWS"];

            if (Py.Equal(storedPrincipal, otherUserArn))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(Py.Equal(storedPrincipal, otherUserArn), $"IAM control plane did not durably store the new trust policy: {Py.Str(storedPolicy)}");

        // Check what gated_trust grants on a FRESH role: creation-time propagation is fast, while
        // an update to an existing role can take longer than a bounded check can wait.
        var controlRoleName = FidelityContext.UniqueName("sim2real-behav-trustrace-ctrl-");
        var controlRoleArn = (await RetryUntilPrincipalPropagates(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = controlRoleName,
            AssumeRolePolicyDocument = Dumps(gatedTrust),
            Tags = tagsKv,
        }))).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = controlRoleName }));

        async Task<Attempt> TryAssumeControl(AmazonSecurityTokenServiceClient? client = null)
        {
            client = client ?? sts;

            try
            {
                await client.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = controlRoleArn,
                    RoleSessionName = Py.Head(FidelityContext.UniqueName("sess-"), 64),
                });
                return new Attempt(true, null, null, null);
            }
            catch (AmazonServiceException exc)
            {
                return new Attempt(false, exc.ErrorCode, exc.Message, null);
            }
        }

        var otherClient = ctx.StsClient(credentials: new BasicAWSCredentials(otherKey.AccessKeyId, otherKey.SecretAccessKey));

        // Positive control: the trusted principal can assume the gated role.
        var controlDeadline = FidelityTime.Monotonic() + 30;
        Attempt? allowed = null;

        while (FidelityTime.Monotonic() < controlDeadline)
        {
            allowed = await TryAssumeControl(otherClient);

            if (allowed.Success)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(
            allowed is not null && allowed.Success,
            $"expected the gated policy's own trusted principal to be able to assume the role: {allowed}");

        // This role never had a broader grant, so the caller's denial needs no poll.
        var denied = await TryAssumeControl();
        Ensure(!denied.Success, $"ambient caller unexpectedly assumed the gated-only role: {denied}");
        Ensure(denied.ErrorCode == "AccessDenied", $"{denied}");
        Ensure(
            denied.ErrorMessage == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {controlRoleArn}",
            $"{denied}");
    }

    private sealed record Attempt(bool Success, string? ErrorCode, string? ErrorMessage, Credentials? Creds);
}
