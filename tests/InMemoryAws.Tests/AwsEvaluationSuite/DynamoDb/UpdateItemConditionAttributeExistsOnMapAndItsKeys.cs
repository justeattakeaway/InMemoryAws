// Translated from behavioral/dynamodb/check_update_item_condition_attribute_exists_on_map_and_its_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-attribute-exists-on-map-and-its-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionAttributeExistsOnMapAndItsKeys
{
    private const string Check = "update-item-condition-attribute-exists-on-map-and-its-keys";

    /// <summary>
    /// attribute_exists is accepted on a Map attribute, an empty Map included, and on a nested
    /// map key, where it is true for a present key and false for an absent one.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-attribute-exists-on-map-and-its-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-existsmap-");
        await ddb.CreateKeyedTable(table, "user", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("user", S("u-42")));
        await ddb.PutItemAsync(
            table,
            Item(
                ("user", S("u-42")),
                ("prefs", M(("theme", S("dark")))),
                ("extras", M()),
                ("version", N("1"))));

        Task<UpdateItemResponse> BumpIf(string cond, Dictionary<string, string> names) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET version = version + :one",
            ConditionExpression = cond,
            ExpressionAttributeNames = names,
            ExpressionAttributeValues = Item((":one", N("1"))),
        });

        async Task<string> Version() => (await ddb.ConsistentItem(table, key))!["version"].N;

        await BumpIf("attribute_exists(#p)", Names(("#p", "prefs")));
        var version = await Version();
        Ensure(version == "2", $"attribute_exists on a Map left version {Py.Repr(version)}, expected '2'");

        await BumpIf("attribute_exists(#e)", Names(("#e", "extras")));
        version = await Version();
        Ensure(version == "3", $"attribute_exists on an empty Map left version {Py.Repr(version)}, expected '3'");

        await BumpIf("attribute_exists(#p.#t)", Names(("#p", "prefs"), ("#t", "theme")));
        version = await Version();
        Ensure(version == "4", $"attribute_exists on a present map key left version {Py.Repr(version)}, expected '4'");

        var got = (await Refusal(
            () => BumpIf("attribute_exists(#p.#l)", Names(("#p", "prefs"), ("#l", "lang"))),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_exists on an absent map key answered {Py.Repr(got)}");
        version = await Version();
        Ensure(version == "4", $"a false attribute_exists still moved version to {Py.Repr(version)}");
    }
}
