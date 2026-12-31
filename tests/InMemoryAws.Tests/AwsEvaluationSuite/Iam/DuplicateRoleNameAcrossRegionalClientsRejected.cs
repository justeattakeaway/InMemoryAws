// Translated from behavioral/iam/check_duplicate_role_name_across_regional_clients_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.duplicate-role-name-across-regional-clients-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DuplicateRoleNameAcrossRegionalClientsRejected
{
    private const string Check = "duplicate-role-name-across-regional-clients-rejected";

    private const string TrustPolicy = "{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":{\"Service\":\"ec2.amazonaws.com\"},\"Action\":\"sts:AssumeRole\"}]}";

    private static readonly List<Tag> Tags = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// A role name created through one regional IAM client collides when a second regional client creates
    /// the same name: IAM has one global namespace, not one per endpoint.
    /// </summary>
    [Test]
    [DisplayName("iam.duplicate-role-name-across-regional-clients-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // IAM is a global service: a second literal region is the subject, not an environment pin.
        var otherRegion = ctx.Region != "eu-west-1" ? "eu-west-1" : "us-west-2";
        var owner = ctx.IamClient(region: ctx.Region);
        var other = ctx.IamClient(region: otherRegion);

        var roleName = FidelityContext.UniqueName("sim2real-dupe-role-");
        var first = (await owner.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicy, Tags = Tags })).Role;
        ctx.OnCleanup(() => Ignore(() => owner.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        string message = "";
        string code = "";
        var succeeded1 = false;
        try
        {
            await other.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicy, Tags = Tags });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            (code, message) = (exc.ErrorCode, exc.Message);
        }

        if (succeeded1)
        {
            throw Fail(
                $"creating {Py.Repr(roleName)} again through {otherRegion} SUCCEEDED; the name must be reserved globally, not per regional endpoint");
        }

        Ensure(
            code == "EntityAlreadyExists",
            $"creating {Py.Repr(roleName)} again through {otherRegion} returned {Py.Repr(code)}, expected EntityAlreadyExists -- the name must be reserved globally, not per regional endpoint");
        var expected = $"Role with name {roleName} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: exactly one role exists under this name, with the FIRST call's identity.
        var role = (await owner.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(role.RoleId == first.RoleId, $"the original role must be unaffected: RoleId {Py.Repr(first.RoleId)} -> {Py.Repr(role.RoleId)}");

        // Positive control, same file: a genuinely new name through the SECOND region succeeds,
        // proving the rejection above was about the name colliding, not about `other` being broken.
        var controlName = FidelityContext.UniqueName("sim2real-dupe-role-control-");
        var created = await other.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = controlName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = Tags,
        });
        ctx.OnCleanup(() => Ignore(() => other.DeleteRoleAsync(new DeleteRoleRequest { RoleName = controlName }), "NoSuchEntity"));
        Ensure(
            created.Role.RoleName == controlName,
            $"control CreateRole through {otherRegion} returned RoleName {Py.Repr(created.Role.RoleName)}, expected {Py.Repr(controlName)}");
    }
}
