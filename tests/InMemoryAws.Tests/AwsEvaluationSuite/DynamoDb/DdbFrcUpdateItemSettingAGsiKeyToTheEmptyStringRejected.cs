// Translated from behavioral/dynamodb/check_ddb_frc_update_item_setting_a_gsi_key_to_the_empty_string_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-update-item-setting-a-gsi-key-to-the-empty-string-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcUpdateItemSettingAGsiKeyToTheEmptyStringRejected
{
    private const string Check = "ddb-frc-update-item-setting-a-gsi-key-to-the-empty-string-rejected";

    private const string IndexExpected =
        "One or more parameter values are not valid. The update expression attempted to update a " +
        "secondary index key to a value that is not supported. The AttributeValue for a key attribute " +
        "cannot contain an empty string value.";

    /// <summary>
    /// UpdateItem clearing an indexed item's GSI key to '' is refused and leaves it indexed, while REMOVE drops it from the index.
    /// The same SET is accepted on a table with no index on tag: the empty string is barred only where it becomes a key.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-update-item-setting-a-gsi-key-to-the-empty-string-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var indexed = await MakeTable(ctx, Check, "updgsi", gsiOnTag: true);
        var plain = await MakeTable(ctx, Check, "updplain");
        var record = SeedItems()[2];
        var key = Item(("id", record["id"]));
        foreach (var name in new[] { indexed, plain })
        {
            await ddb.PutItemAsync(name, SeedItems()[2]);
        }

        Task<UpdateItemResponse> SetTag(string name, string value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET tag = :t",
            ExpressionAttributeValues = Item((":t", S(value))),
        });

        // Positive control: a non-empty value is accepted and moves the item's index entry.
        await SetTag(indexed, "resolved");
        await PollIndex(ddb, indexed, "resolved", ["item3"]);

        var got = await Error(() => SetTag(indexed, ""));
        Ensure(
            got == ("ValidationException", IndexExpected),
            $"SET tag = '' on an item indexed by tag answered {ErrorRepr(got)}, expected " +
            $"{ErrorRepr(("ValidationException", IndexExpected))}");
        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = indexed, Key = key, ConsistentRead = true })).Item;
        var resolved = SeedItems()[2];
        resolved["tag"] = S("resolved");
        Ensure(Py.Equal(stored, resolved), $"after the refused update the item reads {Py.Repr(stored)}, expected tag still 'resolved'");
        await PollIndex(ddb, indexed, "resolved", ["item3"]);

        // The documented way to take an item out of a sparse index is to remove the key attribute.
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = indexed, Key = key, UpdateExpression = "REMOVE tag" });
        await PollIndex(ddb, indexed, "resolved", []);
        var after = (await ddb.GetItemAsync(new GetItemRequest { TableName = indexed, Key = key, ConsistentRead = true })).Item;
        var want = SeedItems()[2];
        want.Remove("tag");
        Ensure(Py.Equal(after, want), $"after REMOVE tag the item reads {Py.Repr(after)}, expected {Py.Repr(want)}");

        // Twin control: on a table with no index on tag the identical update is accepted and stored.
        await SetTag(plain, "");
        var twin = (await ddb.GetItemAsync(new GetItemRequest { TableName = plain, Key = key, ConsistentRead = true })).Item;
        var emptied = SeedItems()[2];
        emptied["tag"] = S("");
        Ensure(Py.Equal(twin, emptied), $"SET tag = '' on the unindexed table stored {Py.Repr(twin)}, expected tag ''");
    }

    /// <summary>Index entries are written asynchronously: poll the by-tag query until it holds exactly want.</summary>
    private static Task PollIndex(IAmazonDynamoDB ddb, string name, string value, IReadOnlyList<string> want, double timeoutS = 120.0) =>
        Poll(
            async () => Ids((await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = IndexName,
                KeyConditionExpression = "tag = :v",
                ExpressionAttributeValues = Item((":v", S(value))),
            })).Items),
            last => last.SequenceEqual(want),
            timeoutS,
            failure: last => $"index by-tag for {Py.Repr(value)} held {TupleRepr(last)} after {Py.Repr(timeoutS)}s, expected {TupleRepr(want)}");
}
