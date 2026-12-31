// Translated from behavioral/sts/check_assume_role_authorization_precedes_policy_parsing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-authorization-precedes-policy-parsing</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleAuthorizationPrecedesPolicyParsing
{
    /// <summary>
    /// AssumeRole authorizes before parsing the session policy: a malformed Policy on an unassumable role
    /// gives AccessDenied, while on an assumable role it gives MalformedPolicyDocument (so the denial is
    /// not unconditional).
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-authorization-precedes-policy-parsing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var iam = ctx.Iam;

        var malformedPolicy = "{not valid json";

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

        async Task<string?> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        async Task<string> NonexistentRoleArn(string? accountId = null)
        {
            // Well-formed ARN that refers to no real role: passes ARN pattern validation but
            // can never authorize, the right substitute for negative AssumeRole assertions.
            var acct = accountId ?? await AccountId();
            return $"arn:aws:iam::{acct}:role/{FidelityContext.UniqueName("sim2real-behav-no-such-role-")}";
        }

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 120, double intervalS = 3.0, string description = "condition")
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

        var accountId = await AccountId();
        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-ordering-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var resp = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        });
        var roleArn = resp.Role.Arn;

        async Task DropRole()
        {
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

        // Positive control: a freshly-created trust policy is eventually consistent, so
        // confirm the role is genuinely assumable before using it to test the ordering claim.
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

        await PollUntil(Probe, ok => ok == true, description: $"role {roleArn} became assumable");

        // Break exactly the policy, holding the role valid: an authorized caller with the SAME
        // malformed policy must fail parsing, not authorization -- proving parsing is real and
        // reachable rather than the target unconditionally denying rejected calls.
        var (parseCode, parseMessage) = (await StableRefusal(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
                Policy = malformedPolicy,
            }),
            ["AccessDenied", "InvalidClientTokenId"]))!.Value;
        Ensure(
            parseCode == "MalformedPolicyDocument",
            $"an authorized role with a malformed session policy must fail parsing: expected MalformedPolicyDocument, got {parseCode}");
        Ensure(
            parseMessage == "Unexpected IOException: Unexpected character ('n' (code 110)): was expecting double-quote to start field name\n at [Source: REDACTED (`StreamReadFeature.INCLUDE_SOURCE_IN_LOCATION` disabled); line: 1, column: 2]",
            parseMessage);

        // Break exactly the authorization, holding the SAME malformed policy fixed: real STS
        // returns AccessDenied here instead of MalformedPolicyDocument, proving authorization
        // is evaluated before session-policy parsing.
        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var deniedArn = await NonexistentRoleArn(accountId);
        var (deniedCode, deniedMessage) = (await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = deniedArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            Policy = malformedPolicy,
        })));
        Ensure(
            deniedCode == "AccessDenied",
            $"authorization must be evaluated before session-policy parsing: expected AccessDenied, got {deniedCode}");
        Ensure(deniedMessage == $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {deniedArn}", deniedMessage);
    }
}
