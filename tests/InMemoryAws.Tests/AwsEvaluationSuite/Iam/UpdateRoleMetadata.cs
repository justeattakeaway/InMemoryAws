// Translated from behavioral/iam/check_update_role_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-role-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRoleMetadata
{
    private const string Check = "update-role-metadata";

    private static readonly string TrustDoc = Dumps(new JsonObject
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
    /// UpdateRole and UpdateRoleDescription mutate description/session-duration in place while
    /// Arn/RoleId/CreateDate stay fixed, and the change is visible on the next GetRole.
    /// </summary>
    [Test]
    [DisplayName("iam.update-role-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-rmeta-");

        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustDoc,
            Description = "initial description",
            MaxSessionDuration = 3600,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var roleArn = created.Arn;
        var roleId = created.RoleId;
        var createDate = At(created.CreateDate);
        // Real IAM's CreateRole response does not reliably echo back "Description" or
        // "MaxSessionDuration" (they are subject to eventual consistency and may be omitted from the
        // immediate create response even though they were supplied on the request), so verify both via
        // a bounded GetRole poll instead of the create response.
        var initialRole = await PollGetRole(
            iam,
            roleName,
            r => r?.Description == "initial description" && r?.MaxSessionDuration == 3600,
            "GetRole to reflect the CreateRole description/session-duration");
        Ensure(
            initialRole!.Description == "initial description",
            $"expected Description='initial description' after CreateRole, got {Py.Repr(initialRole?.Description)}");
        Ensure(
            initialRole!.MaxSessionDuration == 3600,
            $"expected MaxSessionDuration=3600 after CreateRole, got {Py.Repr(initialRole?.MaxSessionDuration)}");

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = roleName, Description = "updated via UpdateRole", MaxSessionDuration = 7200 });

        var afterUpdateRole = await PollGetRole(iam, roleName, r => r!.Description == "updated via UpdateRole", "GetRole to reflect UpdateRole");
        Ensure(
            afterUpdateRole!.Description == "updated via UpdateRole",
            $"expected Description='updated via UpdateRole' after UpdateRole, got {Py.Repr(afterUpdateRole!.Description)}");
        Ensure(
            afterUpdateRole!.MaxSessionDuration == 7200,
            $"expected MaxSessionDuration=7200 after UpdateRole, got {Py.Repr(afterUpdateRole!.MaxSessionDuration)}");
        Ensure(
            afterUpdateRole!.Arn == roleArn,
            $"Arn must stay fixed across UpdateRole: expected {Py.Repr(roleArn)}, got {Py.Repr(afterUpdateRole!.Arn)}");
        Ensure(
            afterUpdateRole!.RoleId == roleId,
            $"RoleId must stay fixed across UpdateRole: expected {Py.Repr(roleId)}, got {Py.Repr(afterUpdateRole!.RoleId)}");
        Ensure(
            At(afterUpdateRole!.CreateDate) == createDate,
            $"CreateDate must stay fixed across UpdateRole: expected {Py.Repr(createDate)}, got {Py.Repr(At(afterUpdateRole!.CreateDate))}");

        var resp = await iam.UpdateRoleDescriptionAsync(new UpdateRoleDescriptionRequest
        {
            RoleName = roleName,
            Description = "updated via UpdateRoleDescription",
        });
        Ensure(
            resp.Role.Description == "updated via UpdateRoleDescription",
            $"UpdateRoleDescription response should echo the new description, got {Py.Repr(resp.Role.Description)}");

        var afterUpdateDesc = await PollGetRole(
            iam,
            roleName,
            r => r!.Description == "updated via UpdateRoleDescription",
            "GetRole to reflect UpdateRoleDescription");
        Ensure(
            afterUpdateDesc!.Description == "updated via UpdateRoleDescription",
            $"expected Description='updated via UpdateRoleDescription', got {Py.Repr(afterUpdateDesc!.Description)}");
        // UpdateRoleDescription must not have reverted the previously set MaxSessionDuration.
        Ensure(
            afterUpdateDesc!.MaxSessionDuration == 7200,
            $"UpdateRoleDescription must not revert MaxSessionDuration: expected 7200, got {Py.Repr(afterUpdateDesc!.MaxSessionDuration)}");
        Ensure(
            afterUpdateDesc!.Arn == roleArn,
            $"Arn must stay fixed across UpdateRoleDescription: expected {Py.Repr(roleArn)}, got {Py.Repr(afterUpdateDesc!.Arn)}");
        Ensure(
            afterUpdateDesc!.RoleId == roleId,
            $"RoleId must stay fixed across UpdateRoleDescription: expected {Py.Repr(roleId)}, got {Py.Repr(afterUpdateDesc!.RoleId)}");
        Ensure(
            At(afterUpdateDesc!.CreateDate) == createDate,
            $"CreateDate must stay fixed across UpdateRoleDescription: expected {Py.Repr(createDate)}, got {Py.Repr(At(afterUpdateDesc!.CreateDate))}");
    }

    private static async Task<Role?> PollGetRole(AmazonIdentityManagementServiceClient iam, string roleName, Func<Role?, bool> predicate, string description, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        Role? role = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;

            if (predicate(role))
            {
                return role;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"timed out after {timeoutS}s waiting for {Py.Str(description)}; last GetRole returned {Py.Repr(role)}");
    }
}
