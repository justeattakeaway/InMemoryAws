// Translated from behavioral/dynamodb/check_update_item_attribute_updates_unknown_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-updates-unknown-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeUpdatesUnknownActionRejected
{
    private const string Check = "update-item-attribute-updates-unknown-action-rejected";

    /// <summary>
    /// A legacy AttributeUpdates action outside ADD, PUT and DELETE (an unknown word, or PUT in
    /// lower case) is refused as an enum violation and writes nothing; the PUT neighbour applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-updates-unknown-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-aup-action-");

        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("colour", S("teal"))));

        Task<UpdateItemResponse> SetColour(string action) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("id", S("row-1"))),
            AttributeUpdates = new Dictionary<string, AttributeValueUpdate>(StringComparer.Ordinal)
            {
                ["colour"] = new AttributeValueUpdate { Action = AttributeAction.FindValue(action), Value = S("amber") },
            },
        });

        async Task<Dictionary<string, AttributeValue>> Note()
        {
            var got = await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = Item(("id", S("row-1"))),
                ConsistentRead = true,
            });
            Ensure(got.Item is { Count: > 0 }, $"row-1 vanished from {table}: {Py.Repr(got.Item)}");
            return got.Item;
        }

        // The .NET SDK sends an AttributeAction constant in its canonical spelling ("put" goes as
        // "PUT"), so the refused actions go as raw requests, as boto3 sends them.
        async Task<(string? Code, string? Message)> Refused(string action)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["TableName"] = table,
                ["Key"] = new { id = new { S = "row-1" } },
                ["AttributeUpdates"] = new { colour = new { Action = action, Value = new { S = "amber" } } },
            });
            var response = await ctx.DynamoDbRaw("UpdateItem", body);
            Ensure(
                response.StatusCode != HttpStatusCode.OK,
                $"the call was expected to be refused but succeeded: {response.Body}");
            return (response.ErrorCode, response.ErrorMessage);
        }

        foreach (var action in new[] { "REPLACE", "put" })
        {
            var got = await Refused(action);
            var want = (
                "ValidationException",
                $"1 validation error detected: Value '{action}' at " +
                "'attributeUpdates.colour.member.action' failed to satisfy constraint: " +
                "Member must satisfy enum value set: [ADD, DELETE, PUT]");
            Ensure(Py.Equal(got, want), $"Action {Py.Repr(action)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");
            var item = await Note();
            Ensure(
                Py.Equal(item.GetValueOrDefault("colour"), S("teal")),
                $"refused Action {Py.Repr(action)} still changed colour: {Py.Repr(item.GetValueOrDefault("colour"))}");
        }

        await SetColour("PUT");
        var final = await Note();
        Ensure(
            Py.Equal(final, Item(("id", S("row-1")), ("colour", S("amber")))),
            $"Action PUT did not replace colour with 'amber': {Py.Repr(final)}");
    }
}
