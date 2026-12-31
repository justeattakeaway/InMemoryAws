// Translated from behavioral/sts/check_assume_role_session_policy_over_max_length_rejected.py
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

/// <summary>sts.assume-role-session-policy-over-max-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyOverMaxLengthRejected
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// A session Policy longer than the 2048-character plain-text limit is a ValidationError. The raw
    /// length limit is enforced (ValidationError) BEFORE any packing occurs, so an oversized document never
    /// reaches the PackedPolicyTooLarge path.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-over-max-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        async Task<(string? Code, string? Message)> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return (exc.ErrorCode, exc.Message);
            }

            return (Ok, null);
        }

        async Task<(string? Code, string? Message)> StableErrorCode(Func<Task> fn, List<string?>? transient = null, int attempts = 8, double intervalS = 3.0)
        {
            transient ??= [];
            (string? Code, string? Message) last = (null, null);

            foreach (var _ in Enumerable.Range(0, attempts))
            {
                last = await ErrorCode(fn);

                if (!transient.Contains(last.Code))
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

        string OversizedSessionPolicy()
        {
            // Syntactically valid policy whose plain-text length exceeds the 2048-char limit.
            return Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::sim2real-behav-{new string('x', 2200)}/*",
                }),
            });
        }

        string ValidSessionPolicy()
        {
            // Same shape as the oversized policy but comfortably under the 2048-char limit --
            // the positive control that isolates the rejection to SIZE, not to the Policy
            // parameter itself.
            return Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = "arn:aws:s3:::sim2real-behav-control/*",
                }),
            });
        }

        iam = ctx.Iam;

        var (roleName, roleArn) = await CreateAssumableRole();

        var validPolicy = ValidSessionPolicy();
        Ensure(validPolicy.Length <= 2048, Py.Repr(validPolicy.Length));
        var controlResp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-ctrl-"),
            Policy = validPolicy,
        });
        Ensure(controlResp.Credentials is not null, Py.Repr(controlResp));

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
        var oversized = OversizedSessionPolicy();
        Ensure(oversized.Length > 2048, Py.Repr(oversized.Length));

        var (code, message) = await StableErrorCode(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName, Policy = oversized }),
            ["AccessDenied", "InvalidClientTokenId"]);
        Ensure(code == "ValidationError", code ?? "");
        Ensure(
            message == $"1 validation error detected: Value '{oversized}' at 'policy' failed to satisfy constraint: Member must have length less than or equal to 2048",
            message ?? "");
    }
}
