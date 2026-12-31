// Translated from behavioral/dynamodb__iam__sts/check_ddb_rbp_replacing_the_resource_policy_drops_the_grant_it_omits_read_denied.py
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

/// <summary>dynamodb__iam__sts.ddb-rbp-replacing-the-resource-policy-drops-the-grant-it-omits-read-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpReplacingTheResourcePolicyDropsTheGrantItOmitsReadDenied
{
    private const string Check = "dynamodb__iam__sts.ddb-rbp-replacing-the-resource-policy-drops-the-grant-it-omits-read-denied";

    /// <summary>
    /// PutResourcePolicy replaces the table's policy rather than merging it: after a GetItem grant is
    /// replaced by a PutItem grant, the role's reads are refused while its writes now land.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.ddb-rbp-replacing-the-resource-policy-drops-the-grant-it-omits-read-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, FidelityContext.UniqueName("sim2real-rbp-rpl-"), Check);
        var name = table.TableName;
        var arn = table.TableArn;
        var seed = new Dictionary<string, AttributeValue> { ["id"] = S("seed"), ["v"] = S("seed") };
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = seed });
        var role = await MakeRole(ctx, "rpl", Check);
        var sessionName = Py.Head(FidelityContext.UniqueName("sim2real-rbp-"), 64);
        var partition = arn.Split(":").ToList()[1];
        var caller = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{Py.RSplit(role, "/", 1)[^1]}/{sessionName}";

        var first = await PutPolicyNewPrincipal(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"], role));
        var (reader, _) = await AsRole(ctx, role, sessionName);
        var got = await UntilAllowed(
            () => reader.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            }),
            "control: GetItem through the first resource policy");
        Ensure(Py.Equal(got.Item, seed), $"control: the role read {Py.Repr(got.Item)}");

        var replacement = Doc(ctx, arn, ["dynamodb:PutItem"], role);
        var second = await PutPolicy(ddb, arn, replacement);
        Ensure(second != first, $"the replacing put should mint a new RevisionId, kept {Py.Repr(first)}");
        var stored = JsonNode.Parse((await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn })).Policy);
        Ensure(
            Py.Equal(Canon(stored), Canon(replacement)),
            $"GetResourcePolicy should serve only the replacement document, served {Py.Repr(stored)}");

        var (code, msg) = await UntilDenied(
            async () => await (await AsRole(ctx, role, sessionName)).Client.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = new Dictionary<string, AttributeValue> { ["id"] = S("seed") },
                ConsistentRead = true,
            }),
            "GetItem after the policy granting it was replaced");
        Ensure(
            (code, msg) == ("AccessDeniedException", $"User: {caller} is not authorized to perform: dynamodb:GetItem on resource: {arn} because no identity-based policy allows the dynamodb:GetItem action"),
            $"GetItem dropped by the replacement answered {Py.Repr(code)}: {Py.Repr(msg)}");
        var written = new Dictionary<string, AttributeValue> { ["id"] = S("by-role"), ["v"] = S("granted-by-replacement") };
        await UntilAllowed(
            async () => await (await AsRole(ctx, role, sessionName)).Client.PutItemAsync(new PutItemRequest { TableName = name, Item = written }),
            "PutItem granted by the replacement policy");
        var landed = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = new Dictionary<string, AttributeValue> { ["id"] = S("by-role") },
            ConsistentRead = true,
        })).Item;
        Ensure(Py.Equal(landed, written), $"the owner should read the role's write {Py.Repr(written)}, read {Py.Repr(landed)}");
    }
}
