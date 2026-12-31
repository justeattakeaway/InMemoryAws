// Translated from behavioral/iam/check_trust_policy_validation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.trust-policy-validation</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustPolicyValidation
{
    private const string ErrMalformedPolicy = "MalformedPolicyDocument";

    private static readonly string ValidTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// CreateRole with a valid trust policy succeeds, while one whose trust policy has no Statement raises
    /// MalformedPolicyDocument and the role is never persisted.
    /// </summary>
    [Test]
    [DisplayName("iam.trust-policy-validation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var goodName = FidelityContext.UniqueName("sim2real-behav-role-ok-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = goodName,
            AssumeRolePolicyDocument = ValidTrustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = "trust-policy-validation" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = goodName }));
        var fetched = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = goodName })).Role;
        Ensure(fetched.RoleName == goodName, $"positive control: expected role {Py.Repr(goodName)} to exist, got {Py.Repr(fetched.RoleName)}");

        // Missing Statement
        var badTrust = Dumps(new JsonObject { ["Version"] = "2012-10-17" });
        var badName = FidelityContext.UniqueName("sim2real-behav-role-bad-");
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, badName));
        var (code, message) = await Error(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = badName,
            AssumeRolePolicyDocument = badTrust,
        }));
        Ensure(code == ErrMalformedPolicy, $"Expected {ErrMalformedPolicy}, got {Py.Repr(code)}");
        var expected = "Policy has no statements";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var (code2, message2) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = badName }));
        Ensure(code2 == "NoSuchEntity", $"role must not exist after a rejected create, got {Py.Repr(code2)}");
        var expected2 = $"The role with name {badName} cannot be found.";
        Ensure(message2 == expected2, $"expected message {Py.Repr(expected2)}, got {Py.Repr(message2)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, call unexpectedly succeeded with {Py.Repr(result)}");

    private static async Task DeleteRoleIfExists(AmazonIdentityManagementServiceClient iam, string roleName)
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
}
