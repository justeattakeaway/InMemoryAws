// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_list_element_paths.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-list-element-paths</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnListElementPaths
{
    private const string Check = "update-item-condition-contains-on-list-element-paths";

    /// <summary>
    /// contains on a list element path tests that element by its own type: a substring of a String
    /// element, a whole member of a set element, an element of a nested List; misses fail the write.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-list-element-paths")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-cidx-");
        await ddb.CreateKeyedTable(table, "ref", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ref", S("ticket-81")));
        var stored = Spread(
            key,
            ("fields", L(
                S("ship by friday"),
                SS("red", "blue"),
                L(S("fri"), N("4")))),
            ("marks", SS("init")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Mark(string path, AttributeValue operand, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #m :label",
            ConditionExpression = $"contains({path}, :v)",
            ExpressionAttributeNames = Names(("#m", "marks"), ("#f", "fields")),
            ExpressionAttributeValues = Item((":label", SS(label)), (":v", operand)),
        });

        (string Path, AttributeValue Operand)[] misses =
        [
            ("#f[0]", S("monday")),
            ("#f[1]", S("re")),
            ("#f[2]", S("fr")),
            ("#f[2]", S("4")),
            ("#f[3]", S("fri")),
        ];
        foreach (var (n, (path, operand)) in misses.Index())
        {
            var got = await RefusedWith(
                () => Mark(path, operand, string.Create(CultureInfo.InvariantCulture, $"miss-{n}")),
                answer => $"the conditional update was applied: {answer}");
            Ensure(
                got == ConditionFailed,
                $"contains({path}, {Py.Repr(operand)}) answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(CanonicalSets(unchanged), CanonicalSets(stored)),
            $"five refused updates left the item as {Py.Repr(unchanged)}");

        (string Path, AttributeValue Operand, string Label)[] hits =
        [
            ("#f[0]", S("by fri"), "string-substring"),
            ("#f[1]", S("red"), "set-member"),
            ("#f[2]", S("fri"), "list-string"),
            ("#f[2]", N("4"), "list-number"),
        ];
        foreach (var (path, operand, label) in hits)
        {
            await Mark(path, operand, label);
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        string[] want = ["init", .. hits.Select(h => h.Label)];
        Ensure(
            final["marks"].SS.ToHashSet().SetEquals(want),
            $"marks is {Py.Repr(Sorted(final["marks"].SS))}, expected {Py.Repr(Sorted(want))}");
        Ensure(
            Py.Equal(CanonicalSets(final["fields"]), CanonicalSets(stored["fields"])),
            $"the list changed to {Py.Repr(final["fields"])}");
    }
}
