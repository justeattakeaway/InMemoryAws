// Translated from behavioral/dynamodb/check_ddb_ltr_get_resource_policy_on_unpolicied_table_unaffected_by_a_siblings_policy_churn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-get-resource-policy-on-unpolicied-table-unaffected-by-a-siblings-policy-churn</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrGetResourcePolicyOnUnpoliciedTableUnaffectedByASiblingsPolicyChurn
{
    private const string Check = "ddb-ltr-get-resource-policy-on-unpolicied-table-unaffected-by-a-siblings-policy-churn";

    /// <summary>
    /// GetResourcePolicy on a table that never had a policy answers PolicyNotFoundException with its
    /// exact message, including while a sibling table's PutResourcePolicy is still propagating and
    /// after it settles: resource-policy state is scoped per table ARN, never shared account-wide.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-get-resource-policy-on-unpolicied-table-unaffected-by-a-siblings-policy-churn")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var bare = FidelityContext.UniqueName("sim2real-ddb-ltr-nopol-");
        var ctrl = FidelityContext.UniqueName("sim2real-ddb-ltr-polctl-");
        await Create(ctx, ddb, Check, bare);
        await Create(ctx, ddb, Check, ctrl);
        var bareArn = (await Active(ddb, bare)).TableArn;
        var ctrlArn = (await Active(ddb, ctrl)).TableArn;
        var expected = ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {bareArn}");

        var got = await Error(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = bareArn }));
        Ensure(got == expected, $"GetResourcePolicy on {Py.Repr(bare)} (no policy) returned {Py.Repr(got)}, expected {Py.Repr(expected)}");
        // The table itself is untouched by the refusal.
        Ensure(
            (await ddb.DescribeTableAsync(bare)).Table.TableStatus == TableStatus.ACTIVE,
            $"{Py.Repr(bare)} is no longer ACTIVE after the refused read");

        var doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "dynamodb:GetItem",
                ["Resource"] = ctrlArn,
            }),
        };
        var rev = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = ctrlArn, Policy = Dumps(doc) })).RevisionId;

        // Immediately, before anything has waited for the control's own put to propagate: the bare
        // table's answer must not flicker while a sibling table's mutation is still in flight.
        got = await Error(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = bareArn }));
        Ensure(
            got == expected,
            $"while the control table's PutResourcePolicy was still propagating, {Py.Repr(bare)} returned " +
            $"{Py.Repr(got)}, expected {Py.Repr(expected)} -- a policy leaked across tables mid-flight");

        async Task<string?> Get()
        {
            try
            {
                return (await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = ctrlArn })).RevisionId;
            }
            catch (PolicyNotFoundException)
            {
                return null;
            }
        }

        var revServed = await Poll(Get, r => r is not null, timeoutSeconds: 120.0, description: $"the control table {ctrl} reads back its policy");
        Ensure(revServed == rev, $"control policy RevisionId is {Py.Repr(revServed)}, the put returned {Py.Repr(rev)}");
        got = await Error(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = bareArn }));
        Ensure(
            got == expected,
            $"after the control table settled into holding a policy, {Py.Repr(bare)} returned {Py.Repr(got)}, " +
            $"expected {Py.Repr(expected)} -- a policy leaked across tables");
    }
}
