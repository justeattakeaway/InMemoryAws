// Translated from behavioral/dynamodb/check_query_gsi_begins_with_on_non_final_sort_component_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-gsi-begins-with-on-non-final-sort-component-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryGsiBeginsWithOnNonFinalSortComponentRejected
{
    private const string Check = "query-gsi-begins-with-on-non-final-sort-component-rejected";
    private const string Index = "by-team-then-role";

    private static readonly (string Emp, string Dept, string Title, string Squad)[] Staff =
    [
        ("e1", "eng", "lead", "core"),
        ("e2", "eng", "lead", "infra"),
        ("e3", "eng", "dev", "core"),
        ("e4", "eng", "devops", "core"),
    ];

    /// <summary>
    /// On a GSI with a two-attribute sort key, begins_with counts as an inequality: on the first
    /// sort attribute followed by a condition on the second it is refused, while begins_with on the
    /// second after equality on the first returns exactly the matching items.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-gsi-begins-with-on-non-final-sort-component-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-msk-prefix-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("emp", ScalarAttributeType.S),
                new AttributeDefinition("dept", ScalarAttributeType.S),
                new AttributeDefinition("title", ScalarAttributeType.S),
                new AttributeDefinition("squad", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("emp", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("dept", KeyType.HASH),
                        new KeySchemaElement("title", KeyType.RANGE),
                        new KeySchemaElement("squad", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var (emp, dept, title, squad) in Staff)
        {
            await ddb.PutItemAsync(table, Item(("emp", S(emp)), ("dept", S(dept)), ("title", S(title)), ("squad", S(squad))));
        }

        Task<QueryResponse> Query(string expr, params (string Name, AttributeValue Value)[] values)
        {
            var all = Item((":d", S("eng")));
            foreach (var (name, value) in values)
            {
                all[name] = value;
            }

            return ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = Index,
                KeyConditionExpression = expr,
                ExpressionAttributeValues = all,
            });
        }

        var everyone = await PutItemTypeMismatchOnSecondGsiSortComponentRejected.GsiUntil(
            ctx, () => Query("dept = :d"), found => found.Count == Staff.Length);
        Ensure(everyone.Count == Staff.Length, $"the index held {Py.Repr(everyone)}");
        var control = (await Query("dept = :d AND title = :t AND begins_with(squad, :p)", (":t", S("lead")), (":p", S("co")))).Items;
        Ensure(
            control.Select(h => h["emp"].S).SequenceEqual(["e1"]),
            $"title = lead AND begins_with(squad, 'co') returned {Py.Repr(control)}, expected only e1");

        var got = (await Refusal(
            () => Query("dept = :d AND begins_with(title, :p) AND squad = :s", (":p", S("dev")), (":s", S("core"))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        const string Expected =
            "RANGE key attributes title must have equality conditions specified in the query " +
            "because a condition is present on key attribute squad";
        Ensure(
            got == ("ValidationException", Expected),
            "begins_with on title followed by squad = core must be refused as " +
            $"{Py.Repr(("ValidationException", Expected))}; got {Py.Repr(got)}");
        var prefixOnly = (await Query("dept = :d AND begins_with(title, :p)", (":p", S("dev")))).Items;
        Ensure(
            Sorted(prefixOnly.Select(h => h["emp"].S)).SequenceEqual(["e3", "e4"]),
            $"begins_with(title, 'dev') alone returned {Py.Repr(prefixOnly)}, expected e3 and e4");
    }
}
