// Translated from behavioral/iam/check_global_role_visible_from_every_regional_client.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.global-role-visible-from-every-regional-client</summary>
[Category("AwsEvaluationSuite")]
public sealed class GlobalRoleVisibleFromEveryRegionalClient
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string RolePath = "/sim2real/";

    private const string Check = "global-role-visible-from-every-regional-client";

    /// <summary>
    /// IAM is global: a role created via one regional client reads identically via a second, is deleted via
    /// a third, and the deletion is visible through the first two.
    /// </summary>
    [Test]
    [DisplayName("iam.global-role-visible-from-every-regional-client")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Reader and deleter use fixed regions, each swapped for us-east-2 when it is the run's own.
        var createRegion = ctx.Region;
        var readRegion = ctx.Region != "us-west-2" ? "us-west-2" : "us-east-2";
        var deleteRegion = ctx.Region != "eu-west-1" ? "eu-west-1" : "us-east-2";
        Ensure(
            !new[] { readRegion, deleteRegion }.Contains(createRegion),
            $"creator region {Py.Repr(createRegion)} collided with a literal probe region; cross-endpoint visibility would be untested");

        var creator = ctx.IamClient(region: createRegion);
        var reader = ctx.IamClient(region: readRegion);
        var deleter = ctx.IamClient(region: deleteRegion);

        var roleName = FidelityContext.UniqueName("sim2real-xregion-role-");
        var trustPolicy = "{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":{\"Service\":\"ec2.amazonaws.com\"},\"Action\":\"sts:AssumeRole\"}]}";
        var created = (await creator.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            Path = RolePath,
            AssumeRolePolicyDocument = trustPolicy,
            Description = "sim2real cross-region visibility probe",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => Ignore(() => creator.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        var seen = (await reader.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            seen.Arn == created.Arn,
            $"role read back through {readRegion} has Arn {Py.Repr(seen.Arn)}, expected the one {createRegion} created: {Py.Repr(created.Arn)}");
        Ensure(seen.RoleId == created.RoleId, $"RoleId differs across regional clients: {Py.Repr(seen.RoleId)} vs {Py.Repr(created.RoleId)}");
        Ensure(seen.Path == "/sim2real/", $"Path read back through {readRegion} was {Py.Repr(seen.Path)}");
        Ensure(
            At(seen.CreateDate) == At(created.CreateDate),
            $"CreateDate differs across regional clients: {Py.Repr(At(seen.CreateDate))} vs {Py.Repr(At(created.CreateDate))} -- two different stores, not one global resource");

        await deleter.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });

        var expected = $"The role with name {roleName} cannot be found.";
        var (code, message) = await Error(() => creator.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(
            code == "NoSuchEntity",
            $"deleting through {deleteRegion} left the role visible through {createRegion} (get_role raised {Py.Repr(code)} instead of NoSuchEntity) -- the delete did not propagate to every regional endpoint of the one global store");
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        (code, message) = await Error(() => reader.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(
            code == "NoSuchEntity",
            $"deleting through {deleteRegion} left the role visible through {readRegion} (get_role raised {Py.Repr(code)} instead of NoSuchEntity)");
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error(Func<Task> fn) =>
        IamFidelity.Error(fn, "call unexpectedly succeeded where a NoSuchEntity error was expected");
}
