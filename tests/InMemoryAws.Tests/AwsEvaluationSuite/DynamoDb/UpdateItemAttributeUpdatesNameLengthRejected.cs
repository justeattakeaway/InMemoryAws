// Translated from behavioral/dynamodb/check_update_item_attribute_updates_name_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-updates-name-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeUpdatesNameLengthRejected
{
    private const string Check = "update-item-attribute-updates-name-length-rejected";

    private const int Longest = 65535;

    /// <summary>
    /// Legacy AttributeUpdates adds an attribute whose name is 65535 bytes, but refuses a
    /// 65536-byte or empty name and leaves the stored item exactly as it was.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-updates-name-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-auname-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("row-1")));
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("colour", S("teal"))));

        Task<UpdateItemResponse> Put(string name, AttributeValue value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            AttributeUpdates = new Dictionary<string, AttributeValueUpdate>(StringComparer.Ordinal)
            {
                [name] = new AttributeValueUpdate { Action = AttributeAction.PUT, Value = value },
            },
        });

        static List<int> NameLengths(Dictionary<string, AttributeValue> item) => [.. item.Keys.Select(n => n.Length).Order()];

        var atLimit = new string('a', Longest);
        await Put(atLimit, N("42"));
        var before = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(before.GetValueOrDefault(atLimit), N("42")),
            $"the {Longest}-byte attribute should read back as N 42; got {Py.Repr(before.GetValueOrDefault(atLimit))}");
        Ensure(
            Py.Equal(NameLengths(before), new[] { 2, 6, Longest }),
            $"the item should hold id, colour and the long name; name lengths {Py.Repr(NameLengths(before))}");

        var over = new string('a', Longest + 1);
        var got = (await Refusal(
            () => Put(over, S("no")),
            answer => $"UpdateItem was accepted where a refusal was expected: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: Attribute name is too large, must be less than 65536 bytes")),
            $"a {over.Length}-byte AttributeUpdates name should be refused as too large; got {Py.Repr(got)}");

        got = (await Refusal(
            () => Put("", S("no")),
            answer => $"UpdateItem was accepted where a refusal was expected: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", "1 validation error detected: Empty attribute name")),
            $"an empty AttributeUpdates name should be refused; got {Py.Repr(got)}");

        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after, before),
            $"the refused updates changed the item: names before {Py.Repr(NameLengths(before))}, " +
            $"after {Py.Repr(NameLengths(after))}");
    }
}
