// Translated from behavioral/iam/check_update_role_description_and_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-role-description-and-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRoleDescriptionAndMetadata
{
    /// <summary>
    /// Role description and session-duration updates persist and are reflected on GetRole.
    /// </summary>
    [Test]
    [DisplayName("iam.update-role-description-and-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-updaterole-");

        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Description = "initial description",
            MaxSessionDuration = 3600,
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.Description == "initial description", Py.Repr(got));
        Ensure(got.MaxSessionDuration == 3600, Py.Repr(got));

        await iam.UpdateRoleDescriptionAsync(new UpdateRoleDescriptionRequest
        {
            RoleName = roleName,
            Description = "updated via UpdateRoleDescription",
        });
        got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.Description == "updated via UpdateRoleDescription", Py.Repr(got));
        // UpdateRoleDescription only names the description in its request; it must not clobber the
        // session duration that CreateRole set.
        Ensure(got.MaxSessionDuration == 3600, Py.Repr(got));

        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = roleName, MaxSessionDuration = 7200, Description = "updated via UpdateRole" });
        got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(got.Description == "updated via UpdateRole", Py.Repr(got));
        Ensure(got.MaxSessionDuration == 7200, Py.Repr(got));
    }
}
