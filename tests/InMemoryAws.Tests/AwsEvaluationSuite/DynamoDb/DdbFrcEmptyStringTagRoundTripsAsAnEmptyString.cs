// Translated from behavioral/dynamodb/check_ddb_frc_empty_string_tag_round_trips_as_an_empty_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-empty-string-tag-round-trips-as-an-empty-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcEmptyStringTagRoundTripsAsAnEmptyString
{
    private const string Check = "ddb-frc-empty-string-tag-round-trips-as-an-empty-string";

    /// <summary>
    /// Each seeded item reads back byte-for-byte, the empty tag as {'S': ''} rather than dropped or NULL.
    /// DynamoDB allows an empty string in a non-key attribute; an emulator that strips it, converts it
    /// to NULL, or refuses it diverges here.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-empty-string-tag-round-trips-as-an-empty-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "rt");
        await Seed(ctx, name);
        foreach (var item in SeedItems())
        {
            var got = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("id", item["id"])), ConsistentRead = true })).Item;
            Ensure(Py.Equal(got, item), $"GetItem {Py.Repr(item["id"].S)} returned {Py.Repr(got)}, expected exactly {Py.Repr(item)}");
        }

        var batch = await ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal)
            {
                [name] = new KeysAndAttributes
                {
                    Keys = [.. SeedItems().Select(i => Item(("id", i["id"])))],
                    ConsistentRead = true,
                },
            },
        });
        var items = batch.Responses[name];
        Ensure(Ids(items).SequenceEqual(All), $"BatchGetItem returned ids {TupleRepr(Ids(items))}, expected {TupleRepr(All)}");
        List<string> empty = [.. items.Where(i => i.TryGetValue("tag", out var tag) && Py.Equal(tag, S(""))).Select(i => i["id"].S).Order(StringComparer.Ordinal)];
        Ensure(
            empty.SequenceEqual(["item1", "item2"]),
            $"items whose tag reads back as {{'S': ''}} are {Py.Repr(empty)}, expected ['item1', 'item2']");
    }
}
