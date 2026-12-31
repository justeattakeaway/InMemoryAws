// Translated from behavioral/iam/check_team_role_delete_with_inline_policies_conflict.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.team-role-delete-with-inline-policies-conflict</summary>
[Category("AwsEvaluationSuite")]
public sealed class TeamRoleDeleteWithInlinePoliciesConflict
{
    private const string Check = "team-role-delete-with-inline-policies-conflict";

    private const string DeleteConflictMsg = "Cannot delete entity, must delete policies first.";

    private static readonly List<Tag> ResTags = [new Tag { Key = "sim2real", Value = "true" }, new Tag { Key = "sim2real:check", Value = Check }];
    private const string ReadPolicyValue = "sim2real-logs-read-policy";
    private const string AgentPolicy = "sim2real-agent-read-policy";

    private static readonly JsonNode? AgentDoc = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("bedrock-agent:ListAgents", "bedrock-agent:GetAgent"),
            ["Resource"] = "*",
        }),
    };

    /// <summary>
    /// DeleteRole is rejected with DeleteConflict while either inline policy remains; removing only one
    /// still leaves the other blocking the delete, and the identical call succeeds, with GetRole answering
    /// NoSuchEntity, only once both are gone.
    /// </summary>
    [Test]
    [DisplayName("iam.team-role-delete-with-inline-policies-conflict")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (name, _) = await TeamRole(ctx, iam, new JsonObject { ["Service"] = "sts.amazonaws.com" });

        var (code, msg) = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        Ensure(code == "DeleteConflict", $"DeleteRole with two inline policies returned {Py.Repr(code)}");
        Ensure(msg == DeleteConflictMsg, $"unexpected DeleteConflict message {Py.Repr(msg)}");
        var listed = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []).Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(new[] { ReadPolicyValue, AgentPolicy }.Order(StringComparer.Ordinal).ToList()),
            $"after the refused delete: {Py.Repr(listed)}");

        // Removing only ONE of the two dependents must still leave the delete blocked.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = ReadPolicyValue });
        (code, msg) = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        Ensure(code == "DeleteConflict", $"DeleteRole with one inline policy remaining returned {Py.Repr(code)}");
        Ensure(msg == DeleteConflictMsg, $"unexpected DeleteConflict message {Py.Repr(msg)}");
        listed = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []);
        Ensure(listed.SequenceEqual([AgentPolicy]), $"after the second refused delete: {Py.Repr(listed)}");

        // Only once the LAST dependent is gone does the identical delete call succeed.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = AgentPolicy });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        (code, msg) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = name }));
        Ensure(code == "NoSuchEntity", $"GetRole after a clean delete returned {Py.Repr(code)}");
        Ensure(msg == $"The role with name {name} cannot be found.", $"unexpected NoSuchEntity message {Py.Repr(msg)}");
    }

    /// <summary>
    /// The team role's logs policy as the stack declares it: an Allow on three read actions for
    /// /aws/bedrock-agentcore/*, /aws/lambda/* and /aws/batch/*, and an explicit Deny of
    /// FilterLogEvents/GetLogEvents on the APPLICATION_LOGS and USAGE_LOGS vended groups.
    /// </summary>
    private static JsonNode? ReadPolicy<T, T2>(T region, T2 account)
    {
        var lg = $"arn:aws:logs:{Py.Str(region)}:{Py.Str(account)}:log-group:";
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("logs:DescribeLogGroups", "logs:FilterLogEvents", "logs:GetLogEvents"),
                    ["Resource"] = new JsonArray($"{lg}/aws/bedrock-agentcore/*", $"{lg}/aws/lambda/*", $"{lg}/aws/batch/*"),
                },
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = new JsonArray("logs:FilterLogEvents", "logs:GetLogEvents"),
                    ["Resource"] = new JsonArray(
                        $"{lg}/aws/vendedlogs/bedrock-agentcore/runtime/APPLICATION_LOGS/*",
                        $"{lg}/aws/vendedlogs/bedrock-agentcore/runtime/USAGE_LOGS/*"),
                }),
        };
    }

    /// <summary>
    /// Mint the team role with both inline policies; return (name, arn). Teardown is registered before each
    /// create it undoes, so a failed put still deletes the role.
    /// </summary>
    private static async Task<(string, string)> TeamRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? trustPrincipal)
    {
        var name = FidelityContext.UniqueName("sim2real-teamrole-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = trustPrincipal?.DeepClone(),
                ["Action"] = "sts:AssumeRole",
            }),
        };
        ctx.OnCleanup(() => PurgeRole(iam, name));
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Description = "Role for accessing Bedrock AgentCore logs and agent metadata",
            Tags = ResTags,
        })).Role.Arn;
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = ReadPolicyValue,
            PolicyDocument = Dumps(ReadPolicy(ctx.Region, ctx.Account)),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = AgentPolicy, PolicyDocument = Dumps(AgentDoc) });
        return (name, arn);
    }

    private static async Task PurgeRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var p in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = p });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// The AWS error (code, message) fn() raises; an unexpected SUCCESS fails loudly instead of returning.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, it succeeded: {Py.Repr(result)}");
}
