// Translated from behavioral/dynamodb/check_update_item_list_append_on_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-on-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOnStringSetRejected
{
    private const string Check = "update-item-list-append-on-string-set-rejected";

    private const string SsLiteral =
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for operator " +
        "or function; operator or function: list_append, operand type: SS";

    /// <summary>
    /// list_append takes only Lists: a stored String Set in either operand position, or a String
    /// Set value, is refused as a wrong operand type and nothing changes; List operands append.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-on-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ssappend-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        var allowed = Math.Max(20.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        await ddb.UntilActive(
            table,
            allowed,
            status => $"table stayed {Py.Repr(status)} for {allowed.ToString("0", CultureInfo.InvariantCulture)}s, never ACTIVE");

        var key = Item(("pk", S("palette")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("palette")),
            ("colours", SS("teal", "amber")),
            ("trail", L(S("teal")))));
        AttributeValue Tail() => L(S("plum"));
        AttributeValue Shades() => SS("plum");

        // A stored String Set is found at evaluation; a String Set value is refused while parsing.
        var attempts = new (string Expression, Dictionary<string, AttributeValue> Bound, string Expected)[]
        {
            ("SET colours = list_append(colours, :tail)", Item((":tail", Tail())), IncorrectOperandType),
            ("SET colours = list_append(:tail, colours)", Item((":tail", Tail())), IncorrectOperandType),
            ("SET trail = list_append(trail, :shades)", Item((":shades", Shades())), SsLiteral),
        };
        foreach (var (expression, bound, expected) in attempts)
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = bound,
                }),
                answer => $"the call was expected to fail but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", expected)),
                $"{Py.Repr(expression)} with a String Set operand answered {Py.Repr(code)} {Py.Repr(message)}, " +
                $"expected ValidationException {Py.Repr(expected)}");
        }

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(untouched["colours"].SS), Sorted(["teal", "amber"])),
            $"a refused list_append must leave the String Set as stored; it reads {Py.Repr(untouched["colours"])}");
        Ensure(
            Py.Equal(untouched["trail"], L(S("teal"))),
            $"a refused list_append must leave the List as stored; it reads {Py.Repr(untouched["trail"])}");

        var appended = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET trail = list_append(trail, :tail)",
            ExpressionAttributeValues = Item((":tail", Tail())),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(appended.Attributes, Item(("trail", L(S("teal"), S("plum"))))),
            "list_append(trail, :tail) on a List should append; UPDATED_NEW was " +
            Py.Repr(appended.Attributes));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD colours :shades",
            ExpressionAttributeValues = Item((":shades", Shades())),
        });

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(final["colours"].SS), Sorted(["teal", "amber", "plum"])),
            $"ADD with a String Set value should union into the set; it reads {Py.Repr(final["colours"])}");
        Ensure(
            Py.Equal(final["trail"], L(S("teal"), S("plum"))),
            $"the List should hold exactly the one accepted append; it reads {Py.Repr(final["trail"])}");
    }
}
