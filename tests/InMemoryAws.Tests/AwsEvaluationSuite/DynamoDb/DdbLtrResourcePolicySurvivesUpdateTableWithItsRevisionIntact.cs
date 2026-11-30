// Translated from behavioral/dynamodb/check_ddb_ltr_resource_policy_survives_update_table_with_its_revision_intact.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-resource-policy-survives-update-table-with-its-revision-intact</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrResourcePolicySurvivesUpdateTableWithItsRevisionIntact
{
    private const string Check = "ddb-ltr-resource-policy-survives-update-table-with-its-revision-intact";

    /// <summary>
    /// Enabling a stream through UpdateTable leaves the table's resource policy attached with the same document and RevisionId, so a put conditioned on that revision still succeeds.
    /// A table update must not drop or re-issue the policy an inventory reports for it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-resource-policy-survives-update-table-with-its-revision-intact")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-polupd-");
        await Create(ctx, ddb, Check, name);
        var arn = (await Active(ddb, name)).TableArn;

        JsonObject PolicyDoc(params string[] actions) => new()
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "InventoryProbe",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray([.. actions.Select(a => (JsonNode?)JsonValue.Create(a))]),
                ["Resource"] = arn,
            }),
        };

        static (string Sid, string Effect, List<string> Actions, string Resource) Statement(GetResourcePolicyResponse resp)
        {
            var s = Loads(resp.Policy)["Statement"]!.AsArray();
            Ensure(s.Count == 1, $"the stored policy has {s.Count} statements: {Py.Repr(Repr(s))}");
            var action = s[0]!["Action"]!;
            List<string> actions = action is JsonArray list ? [.. list.Select(a => a!.GetValue<string>())] : [action.GetValue<string>()];
            return (s[0]!["Sid"]!.GetValue<string>(), s[0]!["Effect"]!.GetValue<string>(), [.. actions.Order(StringComparer.Ordinal)], s[0]!["Resource"]!.GetValue<string>());
        }

        async Task<GetResourcePolicyResponse?> Get()
        {
            try
            {
                return await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
            }
            catch (PolicyNotFoundException)
            {
                return null;
            }
        }

        static string StatementRepr((string Sid, string Effect, List<string> Actions, string Resource) s) =>
            Py.Repr((s.Sid, s.Effect, s.Actions, s.Resource));

        string[] firstActions = ["dynamodb:GetItem", "dynamodb:PutItem"];
        var rev = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(PolicyDoc(firstActions)) })).RevisionId;
        await Poll(Get, r => r is not null && r.RevisionId == rev, description: $"GetResourcePolicy on {name} serves revision {Py.Repr(rev)}");

        async Task<bool> Update()
        {
            try
            {
                await ddb.UpdateTableAsync(new UpdateTableRequest
                {
                    TableName = name,
                    StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.KEYS_ONLY },
                });
                return true;
            }
            catch (ResourceInUseException)
            {
                return false; // the policy put is still being applied to the table
            }
        }

        await Poll(Update, ok => ok, description: $"UpdateTable enabling a stream on {name} accepted");
        var table = await Poll(
            async () => (await ddb.DescribeTableAsync(name)).Table,
            t => t.TableStatus == TableStatus.ACTIVE && t.LatestStreamArn is not null,
            timeoutSeconds: 180.0,
            description: $"{name} ACTIVE with a stream");
        Ensure(
            table.StreamSpecification?.StreamEnabled == true && table.StreamSpecification.StreamViewType == StreamViewType.KEYS_ONLY,
            $"the update left StreamSpecification {Py.Repr((table.StreamSpecification?.StreamEnabled, table.StreamSpecification?.StreamViewType?.Value))}");

        var kept = await Get();
        Ensure(kept is not null, $"the resource policy on {name} is gone after UpdateTable");
        var keptStatement = Statement(kept);
        Ensure(
            kept.RevisionId == rev && keptStatement.Sid == "InventoryProbe" && keptStatement.Effect == "Allow"
                && keptStatement.Actions.SequenceEqual(firstActions) && keptStatement.Resource == arn,
            $"after UpdateTable the policy is revision {Py.Repr(kept.RevisionId)} with {StatementRepr(keptStatement)}, " +
            $"expected revision {Py.Repr(rev)} with the original statement");

        string[] secondActions = ["dynamodb:GetItem"];
        var newRev = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn,
            Policy = Dumps(PolicyDoc(secondActions)),
            ExpectedRevisionId = rev,
        })).RevisionId;
        Ensure(newRev != rev, $"a changed policy kept revision {Py.Repr(rev)}; it must mint a new one");
        var now = await Poll(Get, r => r is not null && r.RevisionId == newRev, description: $"GetResourcePolicy on {name} serves revision {Py.Repr(newRev)}");
        var nowStatement = Statement(now!);
        Ensure(
            nowStatement.Sid == "InventoryProbe" && nowStatement.Effect == "Allow"
                && nowStatement.Actions.SequenceEqual(secondActions) && nowStatement.Resource == arn,
            $"the conditioned put stored {StatementRepr(nowStatement)}");
    }
}
