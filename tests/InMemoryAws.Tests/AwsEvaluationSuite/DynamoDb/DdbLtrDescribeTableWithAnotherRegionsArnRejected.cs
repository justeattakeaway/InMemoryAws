// Translated from behavioral/dynamodb/check_ddb_ltr_describe_table_with_another_regions_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-describe-table-with-another-regions-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrDescribeTableWithAnotherRegionsArnRejected
{
    private const string Check = "ddb-ltr-describe-table-with-another-regions-arn-rejected";

    /// <summary>
    /// DescribeTable given a table ARN naming another region is ValidationException there; the same ARN in its own region succeeds.
    /// A caller that collects ARNs from every region and replays them against one endpoint looks correct against a global store and wrong against AWS, which validates the ARN's region against the endpoint.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-describe-table-with-another-regions-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var other = OtherRegion(ctx);
        var here = ctx.Dynamo;
        var there = ctx.DynamoClient(other);
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-xarn-");
        await Create(ctx, there, Check, name);
        var arn = (await Active(there, name)).TableArn;
        Ensure(arn.Split(':')[3] == other, $"the {other} table's ARN is {Py.Repr(arn)}");

        var got = await Error(() => here.DescribeTableAsync(arn));
        var want = ("ValidationException", $"1 validation error detected: Invalid AWS region in '{arn}'");
        Ensure(got == want, $"DescribeTable in {ctx.Region} with the {other} ARN {Py.Repr(arn)} answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var own = (await there.DescribeTableAsync(arn)).Table;
        Ensure(
            own.TableName == name && own.TableStatus == TableStatus.ACTIVE,
            $"describing the ARN in its own region returned {Py.Repr(own.TableName)} / {Py.Repr(own.TableStatus?.Value)}");
    }
}
