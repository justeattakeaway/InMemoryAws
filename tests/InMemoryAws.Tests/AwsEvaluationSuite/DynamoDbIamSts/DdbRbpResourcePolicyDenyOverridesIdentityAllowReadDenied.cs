// Translated from behavioral/dynamodb__iam__sts/check_ddb_rbp_resource_policy_deny_overrides_identity_allow_read_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbPolicyEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.ddb-rbp-resource-policy-deny-overrides-identity-allow-read-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpResourcePolicyDenyOverridesIdentityAllowReadDenied
{
    private const string Check = "dynamodb__iam__sts.ddb-rbp-resource-policy-deny-overrides-identity-allow-read-denied";

    /// <summary>
    /// A Deny in the table's resource-based policy blocks a GetItem the role's own identity policy allows,
    /// naming the resource policy as the cause; a PutItem the Deny does not name still lands, and removing
    /// the Deny restores the read.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.ddb-rbp-resource-policy-deny-overrides-identity-allow-read-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, FidelityContext.UniqueName("sim2real-rbp-deny-"), Check);
        var name = table.TableName;
        var arn = table.TableArn;
        var seed = new Dictionary<string, AttributeValue> { ["id"] = S("seed"), ["v"] = S("seed") };
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = seed });
        var role = await MakeRole(
            ctx,
            "deny",
            Check,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                    ["Resource"] = arn,
                }),
            });
        var (session, _) = await AsRole(ctx, role);

        var got = await UntilAllowed(
            () => session.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            }),
            "control: GetItem under the role's identity Allow");
        Ensure(Py.Equal(got.Item, seed), $"control: the role read {Py.Repr(got.Item)}");

        await PutPolicyNewPrincipal(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"], role, effect: "Deny"));
        // Graded through sessions minted AFTER the Deny is served -- see _as_role for why a reused
        // session would grade a cache. Each round mints a fresh one; the principal of the LAST
        // attempt is the one the eventual denial belongs to.
        string? deniedPrincipal = null;

        async Task<GetItemResponse> Attempt()
        {
            (var denyingSession, deniedPrincipal) = await AsRole(ctx, role);
            return await denyingSession.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            });
        }

        var (code, msg) = await UntilDenied(Attempt, "GetItem under a resource-policy Deny");
        var expectedMsg = $"User: {deniedPrincipal} is not authorized to perform: dynamodb:GetItem on resource: {arn} with an explicit deny in a resource-based policy";
        Ensure(
            code == "AccessDeniedException",
            $"the resource-policy Deny produced {Py.Repr(code)} ({Py.Repr(msg)}), expected AccessDeniedException");
        Ensure(msg == expectedMsg, $"the resource-policy Deny's refusal message was {Py.Repr(msg)}, expected {Py.Repr(expectedMsg)}");
        var marker = new Dictionary<string, AttributeValue> { ["id"] = S("after-deny"), ["v"] = S("written") };
        var (deniedSession, _) = await AsRole(ctx, role);
        await UntilAllowed(
            () => deniedSession.PutItemAsync(new PutItemRequest { TableName = name, Item = marker }),
            "PutItem in the denying session (the Deny names only GetItem)");
        var stored = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = new Dictionary<string, AttributeValue> { ["id"] = S("after-deny") },
            ConsistentRead = true,
        })).Item;
        Ensure(Py.Equal(stored, marker), $"the PutItem in the denying session did not land: {Py.Repr(stored)}");

        await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
        var noPolicyCode = await AwaitNoPolicy(ddb, arn);
        Ensure(
            noPolicyCode == "PolicyNotFoundException",
            $"GetResourcePolicy on {arn} after delete_resource_policy answered {Py.Repr(noPolicyCode)}, expected PolicyNotFoundException");
        var restored = await UntilAllowed(
            async () => await (await AsRole(ctx, role)).Client.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            }),
            "GetItem in a fresh session after the Deny is removed");
        Ensure(Py.Equal(restored.Item, seed), $"restore: the role read {Py.Repr(restored.Item)}");
    }
}
