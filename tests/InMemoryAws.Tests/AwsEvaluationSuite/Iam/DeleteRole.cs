// Translated from behavioral/iam/check_delete_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRole
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string ErrNoSuchEntity = "NoSuchEntity";

    private static readonly string InlinePolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// DeleteRole removes the role: an independent GetRole returns NoSuchEntity, a mutation (PutRolePolicy)
    /// on the dead role also fails NoSuchEntity rather than silently landing, and the freed name is
    /// reusable by a subsequent CreateRole.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });

        var (readCode, readMessage) = await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = name }));
        Ensure(readCode == ErrNoSuchEntity, $"expected GetRole on deleted role NoSuchEntity, got {readCode}");
        Ensure(
            readMessage == $"The role with name {name} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(readMessage)}");

        var (mutateCode, mutateMessage) = await ErrorCode(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = "sim2real-behav-inline",
            PolicyDocument = InlinePolicyDocument,
        }));
        Ensure(mutateCode == ErrNoSuchEntity, $"expected PutRolePolicy on deleted role NoSuchEntity, got {mutateCode}");
        Ensure(
            mutateMessage == $"The role with name {name} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(mutateMessage)}");

        var recreated = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
        });
        Ensure(recreated.Role.RoleName == name, "freed role name should be reusable by CreateRole");
    }

    private static Task<(string Code, string Message)> ErrorCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a ClientError, call unexpectedly succeeded");
}
