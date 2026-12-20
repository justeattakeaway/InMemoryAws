// Translated from behavioral/dynamodb/check_condition_builder_key_and_attr_expressions_select_matching_items.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.condition-builder-key-and-attr-expressions-select-matching-items</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionBuilderKeyAndAttrExpressionsSelectMatchingItems
{
    private const string Check = "condition-builder-key-and-attr-expressions-select-matching-items";

    private static readonly (int Sk, string Status, string[] Labels, string Colour, string? Comment, string Title)[] Rows =
    [
        (5, "open", ["urgent"], "red", null, "Tune"),
        (10, "open", ["later"], "red", null, "Trim"),
        (15, "closed", ["urgent", "later"], "blue", null, "Tidy"),
        (20, "closed", ["later"], "blue", null, "Tag"),
        (25, "open", ["later"], "green", null, "Tilt"),
        (30, "open", ["later"], "blue", "has a note", "Trace"),
        (35, "open", ["later"], "blue", null, "Ta"),
        (40, "open", ["later"], "red", null, "Undo"),
        (45, "pending", ["urgent"], "red", null, "Test"),
        (50, "open", ["later"], "red", null, "Toss"),
    ];

    /// <summary>
    /// Key and Attr conditions built by boto3, a nested path included, make a Query return
    /// exactly the items the same predicate selects, in sort-key order.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.condition-builder-key-and-attr-expressions-select-matching-items")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-condb-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var docs = new[] { "alpha", "beta" }.SelectMany(part => Rows.Select(row => (Partition: part, Row: row))).ToList();
        foreach (var doc in docs)
        {
            await ddb.PutItemAsync(table, Serialize(doc.Partition, doc.Row));
        }

        // What boto3's ConditionExpressionBuilder writes for
        //   Key("pk").eq("alpha") & Key("sk").between(Decimal(10), Decimal(45))
        // and, with the same builder (its placeholder counters carry on),
        //   (Attr("status").eq("open") | Attr("labels").contains("urgent"))
        //   & Attr("meta.colour").is_in(["red", "blue"]) & Attr("comment").not_exists()
        //   & Attr("title").begins_with("T") & Attr("title").size().gte(3)
        const string keyExpression = "(#n0 = :v0 AND #n1 BETWEEN :v1 AND :v2)";
        const string filterExpression =
            "(((((#n2 = :v3 OR contains(#n3, :v4)) AND #n4.#n5 IN (:v5, :v6)) AND attribute_not_exists(#n6))" +
            " AND begins_with(#n7, :v7)) AND size(#n8) >= :v8)";
        var names = Names(
            ("#n0", "pk"), ("#n1", "sk"), ("#n2", "status"), ("#n3", "labels"), ("#n4", "meta"),
            ("#n5", "colour"), ("#n6", "comment"), ("#n7", "title"), ("#n8", "title"));
        var values = Item(
            (":v0", S("alpha")), (":v1", N("10")), (":v2", N("45")), (":v3", S("open")), (":v4", S("urgent")),
            (":v5", S("red")), (":v6", S("blue")), (":v7", S("T")), (":v8", N("3")));

        var returned = new List<Dictionary<string, AttributeValue>>();
        var scanned = 0;
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = keyExpression,
                FilterExpression = filterExpression,
                ExpressionAttributeNames = names,
                ExpressionAttributeValues = values,
                ConsistentRead = true,
                ExclusiveStartKey = start,
            });
            scanned += page.ScannedCount ?? 0;
            returned.AddRange(page.Items);
            start = page.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (start is not null);

        var expected = docs.Where(d => Wanted(d.Partition, d.Row)).Select(d => d.Row.Sk).Order().ToList();
        var got = returned.Select(d => int.Parse(d["sk"].N, CultureInfo.InvariantCulture)).ToList();
        Ensure(got.SequenceEqual(expected), $"the query returned sort keys {Py.Repr(got)}, expected {Py.Repr(expected)} in order");
        Ensure(
            returned.All(d => d["pk"].S == "alpha"),
            $"items from another partition were returned: {Py.Repr(returned.Select(d => d["pk"].S).ToList())}");
        var inRange = docs.Count(d => d.Partition == "alpha" && d.Row.Sk is >= 10 and <= 45);
        Ensure(scanned == inRange, $"ScannedCount totalled {scanned}, expected the {inRange} items the key condition reads");
        var bySk = docs.Where(d => d.Partition == "alpha").ToDictionary(d => d.Row.Sk, d => Serialize(d.Partition, d.Row));
        foreach (var item in returned)
        {
            Ensure(
                Py.Equal(WithSortedSets(item), WithSortedSets(bySk[int.Parse(item["sk"].N, CultureInfo.InvariantCulture)])),
                $"a returned item differs from what was written: {Py.Repr(item)}");
        }
    }

    /// <summary>The checks' <c>_doc</c>, through boto3's <c>TypeSerializer</c>.</summary>
    private static Dictionary<string, AttributeValue> Serialize(string partition, (int Sk, string Status, string[] Labels, string Colour, string? Comment, string Title) row)
    {
        var doc = Item(
            ("pk", S(partition)),
            ("sk", N(row.Sk.ToString(CultureInfo.InvariantCulture))),
            ("status", S(row.Status)),
            ("labels", SS(row.Labels)),
            ("meta", M(("colour", S(row.Colour)))),
            ("title", S(row.Title)));
        if (row.Comment is not null)
        {
            doc["comment"] = S(row.Comment);
        }

        return doc;
    }

    /// <summary>The same predicate as the expressions, evaluated locally.</summary>
    private static bool Wanted(string partition, (int Sk, string Status, string[] Labels, string Colour, string? Comment, string Title) row) =>
        partition == "alpha"
        && row.Sk is >= 10 and <= 45
        && (row.Status == "open" || row.Labels.Contains("urgent"))
        && row.Colour is "red" or "blue"
        && row.Comment is null
        && row.Title.StartsWith('T')
        && row.Title.Length >= 3;
}
