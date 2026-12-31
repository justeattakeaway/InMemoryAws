// Translated from behavioral/sts/check_assume_role_session_policy_arn_naming_a_missing_policy_rejected.py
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

/// <summary>sts.assume-role-session-policy-arn-naming-a-missing-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyArnNamingAMissingPolicyRejected
{
    private const string Check = "assume-role-session-policy-arn-naming-a-missing-policy-rejected";

    /// <summary>
    /// A managed session policy must exist in the role's account: AssumeRole naming a policy ARN that was
    /// never created is refused, while the same call naming an existing policy succeeds. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-arn-naming-a-missing-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = FidelityContext.UniqueName("sim2real-polarn-");
        var policyName = FidelityContext.UniqueName("sim2real-polarn-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var roleArn = role.Arn;

        JsonNode? scope = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetRole", ["Resource"] = roleArn }),
        };
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(scope),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policy.Arn }), "NoSuchEntity"));
        var existingArn = policy.Arn;
        var missingArn = Py.RSplit(existingArn, "/", 1)[0] + "/" + FidelityContext.UniqueName("sim2real-absent-");

        var accepted = await AssumeWhenVisible(
            sts,
            new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "sim2real-polarn-ok",
                PolicyArns = [new PolicyDescriptorType { Arn = existingArn }],
            });
        Ensure(
            accepted.AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/sim2real-polarn-ok", StringComparison.Ordinal),
            $"the control session's ARN {Py.Repr(accepted.AssumedRoleUser.Arn)} names another session");

        var got = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-polarn-bad",
            PolicyArns = [new PolicyDescriptorType { Arn = missingArn }],
        }));
        var expected = ("ValidationError", "At least one Policy ARN in the PolicyArns parameter does not match an existing IAM Managed Policy ARN.");
        Ensure(got == expected, $"a session policy ARN naming no policy gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
    }

    /// <summary>
    /// (code, message) of the refusal `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused; it returned {Py.Repr(result)}");

    /// <summary>
    /// AssumeRole, waiting out the refusals a just-created role or policy answers until visible.
    /// </summary>
    private static async Task<AssumeRoleResponse> AssumeWhenVisible(AmazonSecurityTokenServiceClient sts, AssumeRoleRequest kwargs)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(kwargs);
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("AccessDenied" or "ValidationError") || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }
}
