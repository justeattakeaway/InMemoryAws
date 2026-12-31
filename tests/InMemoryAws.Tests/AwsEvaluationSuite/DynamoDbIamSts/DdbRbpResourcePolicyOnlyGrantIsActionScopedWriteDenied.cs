// Translated from behavioral/dynamodb__iam__sts/check_ddb_rbp_resource_policy_only_grant_is_action_scoped_write_denied.py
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

/// <summary>dynamodb__iam__sts.ddb-rbp-resource-policy-only-grant-is-action-scoped-write-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpResourcePolicyOnlyGrantIsActionScopedWriteDenied
{
    private const string Check = "dynamodb__iam__sts.ddb-rbp-resource-policy-only-grant-is-action-scoped-write-denied";

    /// <summary>
    /// A role with no identity policy is refused GetItem (AccessDeniedException, exact message) until the
    /// table's resource policy grants it, then reads the item; PutItem, which the policy does not grant,
    /// stays refused with its exact message and writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.ddb-rbp-resource-policy-only-grant-is-action-scoped-write-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, FidelityContext.UniqueName("sim2real-rbp-only-"), Check);
        var name = table.TableName;
        var arn = table.TableArn;
        var seed = new Dictionary<string, AttributeValue> { ["id"] = S("seed"), ["v"] = S("seed") };
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = seed });
        var role = await MakeRole(ctx, "only", Check);
        var sessionName = Py.Head(FidelityContext.UniqueName("sim2real-rbp-"), 64);
        var (session, _) = await AsRole(ctx, role, sessionName);
        var partition = arn.Split(":").ToList()[1];
        var caller = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{Py.RSplit(role, "/", 1)[^1]}/{sessionName}";

        var (code, msg) = await Denied(() => session.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
        }));
        Ensure(code == "AccessDeniedException", $"control: a role with no grant anywhere got {Py.Repr(code)} ({Py.Repr(msg)}) on GetItem");
        Ensure(
            msg == $"User: {caller} is not authorized to perform: dynamodb:GetItem on resource: {arn} because no identity-based policy allows the dynamodb:GetItem action",
            $"control: the ungranted GetItem was refused with {Py.Repr(msg)}");
        await PutPolicyNewPrincipal(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"], role));
        var got = await UntilAllowed(
            () => session.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            }),
            "GetItem granted only by the table resource policy");
        Ensure(Py.Equal(got.Item, seed), $"the resource-policy read returned {Py.Repr(got.Item)}");

        (code, msg) = await Denied(() => session.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = new Dictionary<string, AttributeValue> { ["id"] = S("intruder"), ["v"] = S("x") },
        }));
        Ensure(code == "AccessDeniedException", $"PutItem, which the resource policy does not grant, answered {Py.Repr(code)} ({Py.Repr(msg)})");
        Ensure(
            msg == $"User: {caller} is not authorized to perform: dynamodb:PutItem on resource: {arn} because no identity-based policy allows the dynamodb:PutItem action",
            $"the ungranted PutItem was refused with {Py.Repr(msg)}");
        var absent = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = new Dictionary<string, AttributeValue> { ["id"] = S("intruder") },
            ConsistentRead = true,
        })).Item;
        Ensure(absent is null, $"the refused PutItem wrote {Py.Repr(absent)}");
    }
}
