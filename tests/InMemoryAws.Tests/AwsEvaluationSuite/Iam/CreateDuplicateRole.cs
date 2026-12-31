// Translated from behavioral/iam/check_create_duplicate_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-duplicate-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDuplicateRole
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

    private static readonly string ConflictingTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly List<Tag> Tags = [new Tag { Key = "env", Value = "sim2real" }, new Tag { Key = "purpose", Value = "behavioral-test" }];

    private const string ErrEntityAlreadyExists = "EntityAlreadyExists";

    /// <summary>
    /// Creating a role with an existing name raises EntityAlreadyExists, leaves the original role's own
    /// trust policy untouched, and the name becomes creatable again once the original is deleted.
    /// </summary>
    [Test]
    [DisplayName("iam.create-duplicate-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        var live = new Dictionary<string, bool> { ["exists"] = false };

        async Task Cleanup()
        {
            if (live["exists"])
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
        }

        ctx.OnCleanup(Cleanup);

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/", Tags = Tags });
        live["exists"] = true;

        string? message = null;
        string? code = null;
        try
        {
            await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = ConflictingTrustPolicy });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrEntityAlreadyExists, $"expected duplicate CreateRole to raise {Py.Repr(ErrEntityAlreadyExists)}, got {Py.Repr(code)}");
        Ensure(
            message == $"Role with name {name} already exists.",
            $"expected the exact EntityAlreadyExists message AWS returns, got {Py.Repr(message)}");

        // Independent read at the destination: the rejected duplicate (with a DIFFERENT
        // trust policy) must not have mutated the original role.
        JsonNode? unaffected = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role.AssumeRolePolicyDocument);
        Ensure(
            Py.Equal(unaffected, JsonNode.Parse(MinimalTrustPolicy)),
            $"rejected duplicate CreateRole must leave the original trust policy untouched, expected {Py.Repr(JsonNode.Parse(
                MinimalTrustPolicy))}, got {Py.Repr(unaffected)}");

        // Restore: freeing the name by deleting the original must let the identical call
        // succeed again, proving the rejection was about the name, not a permanent block.
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        live["exists"] = false;
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/", Tags = Tags });
        live["exists"] = true;

        var recreated = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        Ensure(recreated.RoleName == name, $"freed name must be creatable again, expected role {Py.Repr(name)} to exist, got {Py.Repr(recreated)}");
    }
}
