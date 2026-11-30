// Translated from behavioral/dynamodb/check_update_item_condition_contains_string_operand_substring_versus_set_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-string-operand-substring-versus-set-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsStringOperandSubstringVersusSetElement
{
    private const string Check = "update-item-condition-contains-string-operand-substring-versus-set-element";

    /// <summary>
    /// contains with a String operand is accepted on a String path, where it matches a substring,
    /// and on a String Set path, where only a whole element matches.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-string-operand-substring-versus-set-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-contains-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("lamp-7")));
        await ddb.PutItemAsync(table, Item(
            ("sku", S("lamp-7")),
            ("title", S("desk lamp, brass")),
            ("colors", SS("brass", "matte black")),
            ("seen", SS("init"))));

        Task<UpdateItemResponse> TagIf(string path, string needle, string mark) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD seen :m",
            ConditionExpression = $"contains({path}, :needle)",
            ExpressionAttributeValues = Item((":needle", S(needle)), (":m", SS(mark))),
        });

        async Task<List<string>> Seen() => Sorted((await ddb.ConsistentItem(table, key))!["seen"].SS);

        // On a String, contains matches an inner substring.
        await TagIf("title", "lamp, br", "title-substring");
        var seen = await Seen();
        Ensure(
            Py.Equal(seen, Sorted(new[] { "init", "title-substring" })),
            $"after a title substring match seen={PySet(seen)}");

        // On a String Set, contains matches a whole element...
        await TagIf("colors", "matte black", "set-element");
        seen = await Seen();
        Ensure(
            Py.Equal(seen, Sorted(new[] { "init", "title-substring", "set-element" })),
            $"after a whole-element match on the set seen={PySet(seen)}");

        // ...and a substring of an element is not membership, so the condition is false.
        var got = (await Refusal(
            () => TagIf("colors", "matte", "set-substring"),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"contains of an element substring on a String Set answered {Py.Repr(got)}");
        seen = await Seen();
        Ensure(
            Py.Equal(seen, Sorted(new[] { "init", "title-substring", "set-element" })),
            $"a false contains condition still changed seen to {PySet(seen)}");
    }

    /// <summary>Python's <c>repr()</c> of a set of strings (members in sorted order).</summary>
    private static string PySet(List<string> members) => "{" + string.Join(", ", members.Select(Py.Repr)) + "}";
}
