// Translated from behavioral/iam/check_get_nonexistent_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-nonexistent-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetNonexistentRole
{
    private const string Check = "get-nonexistent-role";

    private const string ErrNoSuchEntity = "NoSuchEntity";

    private const string TrustPolicy = "{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":{\"Service\":\"ec2.amazonaws.com\"},\"Action\":\"sts:AssumeRole\"}]}";

    /// <summary>
    /// GetRole succeeds for a role that exists (positive control); the identical call for a role that was
    /// never created raises NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.get-nonexistent-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real-behav", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var resp = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        var gotName = resp.Role.RoleName;
        Ensure(gotName == roleName, $"positive control: expected {Py.Repr(roleName)}, got {Py.Repr(gotName)}");

        var ghostName = FidelityContext.UniqueName("sim2real-behav-ghost-role-");
        var (code, message) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = ghostName }));
        Ensure(code == ErrNoSuchEntity, $"expected {ErrNoSuchEntity}, got {Py.Repr(code)}");
        var expected = $"The role with name {ghostName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it raises. Raises if fn() succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
