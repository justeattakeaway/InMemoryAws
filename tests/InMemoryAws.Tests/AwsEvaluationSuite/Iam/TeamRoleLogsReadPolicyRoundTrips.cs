// Translated from behavioral/iam/check_team_role_logs_read_policy_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.team-role-logs-read-policy-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class TeamRoleLogsReadPolicyRoundTrips
{
    private const string Check = "team-role-logs-read-policy-round-trips";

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
    /// The team role reads back as declared: trust, description, default 3600 s MaxSessionDuration, both
    /// inline policy names and the read policy; its Deny covers only FilterLogEvents and GetLogEvents, with
    /// no delivery action.
    /// </summary>
    [Test]
    [DisplayName("iam.team-role-logs-read-policy-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (name, _) = await TeamRole(ctx, iam, new JsonObject { ["Service"] = "sts.amazonaws.com" });
        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        JsonNode? stmts = Document(role.AssumeRolePolicyDocument)!["Statement"];
        Ensure(
            Py.Equal(
                stmts,
                new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "sts.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                })),
            $"trust policy read back {Py.Repr(stmts)}");
        Ensure(role.Description == "Role for accessing Bedrock AgentCore logs and agent metadata", Py.Repr(role));
        Ensure(role.MaxSessionDuration == 3600, $"default MaxSessionDuration: {Py.Repr(role.MaxSessionDuration)}");

        var listed = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []).Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(new[] { ReadPolicyValue, AgentPolicy }.Order(StringComparer.Ordinal).ToList()),
            $"inline policies {Py.Repr(listed)}");
        JsonNode? doc = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = name, PolicyName = ReadPolicyValue })).PolicyDocument);
        Ensure(Py.Equal(doc, ReadPolicy(ctx.Region, ctx.Account)), $"read policy read back {Py.Repr(doc)}");

        var deny = doc!["Statement"]!.AsArray()
            .Where(s => Py.Equal(s!["Effect"], "Deny"))
            .SelectMany(s => s!["Action"]!.AsArray().Select(a => a!.GetValue<string>()))
            .Order(StringComparer.Ordinal).ToList();
        Ensure(deny.SequenceEqual(["logs:FilterLogEvents", "logs:GetLogEvents"]), $"derived Deny actions {Py.Repr(deny)}");
        Ensure(
            (new HashSet<string> { "logs:PutLogEvents", "logs:CreateLogStream" }).Intersect(deny.ToHashSet()).ToHashSet().Count == 0,
            Py.Repr(deny));
    }

    /// <summary>
    /// Allow three log read actions on agentcore/lambda/batch groups; explicitly Deny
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
}
