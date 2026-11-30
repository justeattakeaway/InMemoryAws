// Translated from behavioral/dynamodb/check_ddb_sfa_sparse_items_omit_the_attribute_on_read.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-sparse-items-omit-the-attribute-on-read</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaSparseItemsOmitTheAttributeOnRead
{
    private const string Check = "ddb-sfa-sparse-items-omit-the-attribute-on-read";

    /// <summary>
    /// GetItem on an item written without <c>status</c> returns no <c>status</c> key at all -- not a
    /// null -- even when a projection names it. The claim: an omission stays an omission; a
    /// fixed-column emulator that fills it with a NULL would also wrongly satisfy attribute_exists.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-sparse-items-omit-the-attribute-on-read")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "omit");
        await Seed(ctx, name);

        foreach (var seed in SeedItems())
        {
            var key = Item(("id", seed["id"]), ("timestamp", seed["timestamp"]));
            var got = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
            Ensure(Py.Equal(got, seed), $"GetItem {Py.Repr(seed["id"].S)} returned {Py.Repr(got)}, expected the seeded {Py.Repr(seed)}");
        }

        var sparse = SeedItems().First(i => !i.ContainsKey(Attr));
        var projected = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("id", sparse["id"]), ("timestamp", sparse["timestamp"])),
            ProjectionExpression = "id, #a",
            ExpressionAttributeNames = Names(("#a", Attr)),
            ConsistentRead = true,
        })).Item;
        Ensure(
            Py.Equal(projected, Item(("id", sparse["id"]))),
            $"projecting id and status on {Py.Repr(sparse["id"].S)} returned {Py.Repr(projected)}, expected only " +
            "the id -- a missing attribute named in a projection is omitted, not nulled");
    }
}
