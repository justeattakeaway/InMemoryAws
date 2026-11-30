// Translated from behavioral/dynamodb/check_update_item_attribute_type_number_set_condition_guards_add_and_refuses_n.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-number-set-condition-guards-add-and-refuses-n</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeNumberSetConditionGuardsAddAndRefusesN
{
    private const string Check = "update-item-attribute-type-number-set-condition-guards-add-and-refuses-n";

    private static readonly HashSet<double> Expected = [3.0, -0.5, 12.0];

    /// <summary>
    /// attribute_type(path, 'NS') is true for a number-set attribute and gates an ADD into it,
    /// while the scalar neighbour 'N' is false for the same set, so that ADD is refused unapplied.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-number-set-condition-guards-add-and-refuses-n")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-nstype-");
        await ddb.CreateKeyedTable(name, "sensor", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sensor", S("probe-7")));
        await ddb.PutItemAsync(name, Item(("sensor", S("probe-7")), ("readings", NS("3", "-0.5"))));

        UpdateItemRequest AddUnder(string typeName, string member) => new()
        {
            TableName = name,
            Key = key,
            UpdateExpression = "ADD #r :more",
            ConditionExpression = "attribute_type(#r, :kind)",
            ExpressionAttributeNames = Names(("#r", "readings")),
            ExpressionAttributeValues = Item((":more", NS(member)), (":kind", S(typeName))),
        };

        var guarded = AddUnder("NS", "12");
        guarded.ReturnValues = ReturnValue.ALL_NEW;
        var grown = (await ddb.UpdateItemAsync(guarded)).Attributes["readings"];
        Ensure(
            AsNumbers(grown.NS).SetEquals(Expected),
            $"ADD guarded by attribute_type(readings, 'NS') left readings at {Py.Repr(grown)}, " +
            "expected the set {3, -0.5, 12}");

        var refused = AddUnder("N", "99");
        refused.ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD;
        var exc = await Refusal(
            () => ddb.UpdateItemAsync(refused),
            answer => $"conditional ADD was expected to be refused, got {answer}");
        var got = exc.CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"attribute_type(readings, 'N') on a number set answered {Py.Repr(got)}");
        var before = exc.OldItem()?.GetValueOrDefault("readings");
        Ensure(
            before is not null && AsNumbers(before.NS).SetEquals(Expected),
            $"the refused ADD reported the old readings as {Py.Repr(before)}");

        var item = await ddb.ConsistentItem(name, key);
        Ensure(item is not null, "the sensor item is missing after the conditional ADDs");
        Ensure(
            AsNumbers(item["readings"].NS).SetEquals(Expected),
            $"readings is {Py.Repr(item["readings"])}; 99 must not have been added under the 'N' condition");
    }

    private static HashSet<double> AsNumbers(IEnumerable<string>? values) =>
        [.. (values ?? []).Select(v => double.Parse(v, CultureInfo.InvariantCulture))];
}
