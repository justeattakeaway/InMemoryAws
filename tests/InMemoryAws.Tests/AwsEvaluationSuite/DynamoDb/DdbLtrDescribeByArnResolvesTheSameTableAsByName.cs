// Translated from behavioral/dynamodb/check_ddb_ltr_describe_by_arn_resolves_the_same_table_as_by_name.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-describe-by-arn-resolves-the-same-table-as-by-name</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrDescribeByArnResolvesTheSameTableAsByName
{
    private const string Check = "ddb-ltr-describe-by-arn-resolves-the-same-table-as-by-name";

    /// <summary>
    /// DescribeTable by ARN tracks the table's current state, not a snapshot pinned to that ARN.
    /// An inventory built from ARNs reads through them long after minting; it must see what
    /// UpdateTable changed later, not the billing mode and capacity the table had when first seen.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-describe-by-arn-resolves-the-same-table-as-by-name")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-arn-");
        await Create(ctx, ddb, Check, name, provisioned: true);
        var before = await Active(ddb, name);
        var arn = before.TableArn;
        Ensure(
            before.ProvisionedThroughput.ReadCapacityUnits == 5,
            $"setup: expected the table minted PROVISIONED at 5 RCU, got {Py.Repr(Throughput(before.ProvisionedThroughput))}");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, BillingMode = BillingMode.PAY_PER_REQUEST });
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        var byName = (await ddb.DescribeTableAsync(name)).Table;
        var byArn = (await ddb.DescribeTableAsync(arn)).Table;

        var fields = new (string Name, Func<TableDescription, object?> Get)[]
        {
            ("TableName", t => t.TableName),
            ("TableArn", t => t.TableArn),
            ("TableId", t => t.TableId),
            ("TableStatus", t => t.TableStatus?.Value),
            ("KeySchema", t => t.KeySchema?.Select(k => new Dictionary<string, object?> { ["AttributeName"] = k.AttributeName, ["KeyType"] = k.KeyType?.Value }).ToList()),
            ("ProvisionedThroughput", t => Throughput(t.ProvisionedThroughput)),
            ("CreationDateTime", t => t.CreationDateTime),
            ("BillingModeSummary", t => Summary(t.BillingModeSummary)),
        };
        var diff = new Dictionary<string, object?>();
        foreach (var (field, get) in fields)
        {
            if (!Py.Equal(get(byName), get(byArn)))
            {
                diff[field] = (get(byName), get(byArn));
            }
        }

        Ensure(diff.Count == 0, $"describe by ARN disagrees with describe by name after the billing-mode switch on {Py.Repr(diff)}");

        var summary = byArn.BillingModeSummary;
        Ensure(
            summary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"describing by the pre-switch ARN must still report the POST-switch billing mode, got {Py.Repr(Summary(summary) ?? new Dictionary<string, object?>())}");
        var pt = byArn.ProvisionedThroughput;
        Ensure(
            pt?.ReadCapacityUnits == 0 && pt.WriteCapacityUnits == 0,
            $"describing by the pre-switch ARN must still report the POST-switch zeroed capacity, got {Py.Repr(Throughput(pt) ?? new Dictionary<string, object?>())}");
    }

    private static Dictionary<string, object?>? Throughput(ProvisionedThroughputDescription? pt) => pt is null ? null : new()
    {
        ["NumberOfDecreasesToday"] = pt.NumberOfDecreasesToday,
        ["ReadCapacityUnits"] = pt.ReadCapacityUnits,
        ["WriteCapacityUnits"] = pt.WriteCapacityUnits,
        ["LastIncreaseDateTime"] = pt.LastIncreaseDateTime,
        ["LastDecreaseDateTime"] = pt.LastDecreaseDateTime,
    };

    private static Dictionary<string, object?>? Summary(BillingModeSummary? summary) => summary is null ? null : new()
    {
        ["BillingMode"] = summary.BillingMode?.Value,
        ["LastUpdateToPayPerRequestDateTime"] = summary.LastUpdateToPayPerRequestDateTime,
    };
}
