// Translated from behavioral/dynamodb/check_query_key_conditions_comparison_operator_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-key-conditions-comparison-operator-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryKeyConditionsComparisonOperatorOutsideEnumRejected
{
    private const string Check = "query-key-conditions-comparison-operator-outside-enum-rejected";

    /// <summary>
    /// Legacy KeyConditions select by BEGINS_WITH and BETWEEN on the sort key, but a
    /// ComparisonOperator outside the modelled set is refused rather than read as some match.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-key-conditions-comparison-operator-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qkcop-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("flight", ScalarAttributeType.S), new AttributeDefinition("leg", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("flight", KeyType.HASH), new KeySchemaElement("leg", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        foreach (var (flight, leg) in new[] { ("FL-7", "a1"), ("FL-7", "a2"), ("FL-7", "b1"), ("FL-9", "a1") })
        {
            await ddb.PutItemAsync(table, Item(("flight", S(flight)), ("leg", S(leg))));
        }

        var prefixed = await Days(ddb, table, "BEGINS_WITH", "a");
        Ensure(Py.Equal(prefixed, new[] { "a1", "a2" }), $"BEGINS_WITH 'a' on FL-7 returned {Py.Repr(prefixed)}");
        var ranged = await Days(ddb, table, "BETWEEN", "a2", "b1");
        Ensure(Py.Equal(ranged, new[] { "a2", "b1" }), $"BETWEEN a2 and b1 on FL-7 returned {Py.Repr(ranged)}");

        var got = (await Refusal(
            () => Days(ddb, table, "STARTS_WITH", "a"),
            answer => $"the request was expected to be refused but returned {answer}")).CodeAndMessage();
        var want = (
            "ValidationException",
            "Value 'STARTS_WITH' at " +
            "'keyConditions.leg.member.comparisonOperator' failed to satisfy constraint: " +
            "Member must satisfy enum value set: " +
            "[IN, NULL, BETWEEN, LT, NOT_CONTAINS, EQ, GT, NOT_NULL, NE, LE, BEGINS_WITH, GE, CONTAINS]");
        Ensure(got == want, $"ComparisonOperator STARTS_WITH: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var still = await Days(ddb, table, "BEGINS_WITH", "a");
        Ensure(Py.Equal(still, new[] { "a1", "a2" }), $"after the refused query BEGINS_WITH 'a' returned {Py.Repr(still)}");
    }

    /// <summary>The check's <c>_days</c>: sort-key values a consistent legacy KeyConditions query returns for flight <c>FL-7</c>.</summary>
    private static async Task<List<string>> Days(IAmazonDynamoDB ddb, string table, string sortOp, params string[] sortValues)
    {
        var conditions = new Dictionary<string, Condition>(StringComparer.Ordinal)
        {
            ["flight"] = new Condition { ComparisonOperator = ComparisonOperator.EQ, AttributeValueList = [S("FL-7")] },
            ["leg"] = new Condition { ComparisonOperator = new ComparisonOperator(sortOp), AttributeValueList = [.. sortValues.Select(S)] },
        };
        var page = await ddb.QueryAsync(new QueryRequest { TableName = table, KeyConditions = conditions, ConsistentRead = true });
        return [.. page.Items.Select(item => item["leg"].S)];
    }
}
