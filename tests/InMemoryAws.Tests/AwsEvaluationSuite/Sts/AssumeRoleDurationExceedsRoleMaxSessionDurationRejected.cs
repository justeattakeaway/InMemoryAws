// Translated from behavioral/sts/check_assume_role_duration_exceeds_role_max_session_duration_rejected.py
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

/// <summary>sts.assume-role-duration-exceeds-role-max-session-duration-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleDurationExceedsRoleMaxSessionDurationRejected
{
    /// <summary>
    /// DurationSeconds within the API shape range but above the role's configured MaxSessionDuration is
    /// rejected. Distinct from the absolute 43200s API ceiling: here 7200s is a valid shape value, but the
    /// role caps sessions at 3600s, so STS must reject with ValidationError.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-duration-exceeds-role-max-session-duration-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // (code, message, HTTP status) of the error `fn` raises; AssertionError when it succeeds.
        async Task<(string, string, int)?> Refusal<T>(Func<Task<T>> fn)
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var error = exc;
                return (error.ErrorCode, error.Message, (int)exc.StatusCode);
            }

            throw Fail($"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
        }

        // `_refusal` retried while its code is one of `transient`.
        async Task<(string, string, int)?> StableRefusal<T>(Func<Task<T>> fn, List<string>? transient = null, int attempts = 8, double intervalS = 3.0)
        {
            transient ??= [];
            (string, string, int)? last = null;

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

        var (roleName, roleArn) = await CreateAssumableRole(maxSessionDuration: 3600);
        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        var (code, message, status) = (await StableRefusal(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName, DurationSeconds = 7200 }),
            ["AccessDenied", "InvalidClientTokenId"]))!.Value;
        Ensure(
            code == "ValidationError",
            $"expected ValidationError for DurationSeconds=7200 against a role capped at MaxSessionDuration=3600, got {code}");
        Ensure(status == 400, $"expected HTTP 400 for the refusal, got {Py.Repr(status)}");
        var expectedMessage = "The requested DurationSeconds exceeds the MaxSessionDuration set for this role.";
        Ensure(message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // Restore leg: the identical DurationSeconds=7200 call must succeed once the role's
        // OWN MaxSessionDuration is raised to admit it -- proving the rejection above tracks
        // this role's configured ceiling rather than a hardcoded >3600 cutoff.
        var (raisedRoleName, raisedRoleArn) = await CreateAssumableRole(maxSessionDuration: 7200);
        var raisedSessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var before = FidelityTime.UtcNow;
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = raisedRoleArn,
            RoleSessionName = raisedSessionName,
            DurationSeconds = 7200,
        });
        var creds = resp.Credentials;
        Ensure(
            !string.IsNullOrEmpty(creds.AccessKeyId),
            $"expected usable credentials once the role's own MaxSessionDuration admits 7200s, got {Py.Repr(resp)}");
        var elapsed = (At(creds.Expiration) - before).TotalSeconds;
        Ensure(
            7150 <= elapsed && elapsed <= 7260,
            $"expected the granted session to expire ~7200s out once the role's own ceiling admits it, got {elapsed}s");
        // The twin's credentials really work: GetCallerIdentity with them names the twin session.
        var expectedArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{raisedRoleName}/{raisedSessionName}";
        var identity = await ctx.StsClient(credentials: creds).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Arn == expectedArn, $"the twin session's GetCallerIdentity must report {Py.Repr(expectedArn)}, got {Py.Repr(identity.Arn)}");
    }
}
