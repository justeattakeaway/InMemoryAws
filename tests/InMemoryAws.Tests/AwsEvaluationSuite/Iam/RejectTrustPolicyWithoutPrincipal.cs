// Translated from behavioral/iam/check_reject_trust_policy_without_principal.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.reject-trust-policy-without-principal</summary>
[Category("AwsEvaluationSuite")]
public sealed class RejectTrustPolicyWithoutPrincipal
{
    private const string Check = "reject-trust-policy-without-principal";

    /// <summary>
    /// CreateRole rejects a trust policy with no Principal as MalformedPolicyDocument and stores no role,
    /// while the same policy with a Principal succeeds (so not every CreateRole is refused).
    /// </summary>
    [Test]
    [DisplayName("iam.reject-trust-policy-without-principal")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var controlRole = FidelityContext.UniqueName("sim2real-behav-iam-hasprincipal-role-");
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, controlRole));
        var controlDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = controlRole,
            AssumeRolePolicyDocument = controlDoc,
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        });
        var fetched = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = controlRole })).Role.RoleName;
        Ensure(
            fetched == controlRole,
            $"control role with a valid Principal must be creatable and independently readable afterwards; get_role returned RoleName={Py.Repr(fetched)}");

        var doc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole" }),
        });
        var roleName = FidelityContext.UniqueName("sim2real-behav-iam-noprincipal-role-");
        // Registered in case the create is wrongly accepted, so the role does not leak.
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        var (code, message) = await ErrorCode(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = doc,
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        }));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument for a trust policy with no Principal, got {code}");
        var expected = "Missing required field Principal";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var (code2, message2) = await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(code2 == "NoSuchEntity", $"role must not exist after a rejected create, got {code2}");
        expected = $"The role with name {roleName} cannot be found.";
        Ensure(message2 == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message2)}");
    }

    /// <summary>
    /// The (error code, message) fn() raises; an unexpected success fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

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
