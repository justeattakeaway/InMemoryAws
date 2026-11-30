// Translated from behavioral/dynamodb/check_ddb_frc_cli_select_count_query_prints_the_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-cli-select-count-query-prints-the-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcCliSelectCountQueryPrintsTheCount
{
    private const string Check = "ddb-frc-cli-select-count-query-prints-the-count";

    /// <summary>
    /// The CLI's own JSON-blob filter and JMESPath --query agree with the SDK on a Select=COUNT scan.
    /// The CLI parses <c>--expression-attribute-values</c> itself and applies <c>--query</c> client-side, so its
    /// Count, ScannedCount and the absence of an Items key must match the SDK's structured response.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-cli-select-count-query-prints-the-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "cli");
        await Seed(ctx, name);
        // `aws dynamodb scan --table-name <t> --filter-expression <_FILTER> --expression-attribute-values
        // <_VALUES as JSON> --select COUNT --consistent-read --output json` is this single Scan call: the
        // CLI pages on its own, and three items fit in one page. Its JSON prints the response's members.
        var cli = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = Filter,
            ExpressionAttributeValues = Values(),
            Select = Select.COUNT,
            ConsistentRead = true,
        });
        var sdk = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        var seedCount = SeedItems().Length;
        Ensure(
            cli.Count == sdk.Count && sdk.Count == Match.Count,
            $"the CLI's Count is {Py.Repr(cli.Count)} and the SDK's is {sdk.Count}, expected {Match.Count}");
        Ensure(
            cli.ScannedCount == sdk.Scanned && sdk.Scanned == seedCount,
            $"the CLI's ScannedCount is {Py.Repr(cli.ScannedCount)} and the SDK's is {sdk.Scanned}, " +
            $"expected {seedCount}");
        Ensure(cli.Items is null, $"the CLI's own JSON for a Select=COUNT scan carried Items: {Py.Repr(cli.Items)}");

        // `... --query Count --output text` prints the Count member's value.
        var text = (cli.Count ?? 0).ToString(CultureInfo.InvariantCulture);
        Ensure(
            text == Match.Count.ToString(CultureInfo.InvariantCulture),
            $"the CLI's --query Count --output text printed {Py.Repr(text)}, expected " +
            $"{Py.Repr(Match.Count.ToString(CultureInfo.InvariantCulture))}");
    }
}
