// Translated from behavioral/dynamodb/check_update_item_list_append_on_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-on-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOnNullAttributeRejected
{
    private const string Check = "update-item-list-append-on-null-attribute-rejected";

    /// <summary>
    /// An attribute stored as NULL exists but is not a List, so list_append over it is refused as
    /// a wrong operand type and the NULL stays; once SET replaces it with a List, the append works.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-on-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nullappend-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        var allowed = Math.Max(20.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        await ddb.UntilActive(
            table,
            allowed,
            status => $"table stayed {Py.Repr(status)} for {allowed.ToString("0", CultureInfo.InvariantCulture)}s, never ACTIVE");

        var key = Item(("pk", S("journal")));
        await ddb.PutItemAsync(table, Item(("pk", S("journal")), ("entries", Null())));

        foreach (var expression in new[]
        {
            "SET entries = list_append(entries, :tail)",
            "SET entries = list_append(:tail, entries)",
        })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = Item((":tail", L(N("7")))),
                }),
                answer => $"the call was expected to fail but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
                $"{Py.Repr(expression)} with entries stored as NULL answered {Py.Repr(code)} {Py.Repr(message)}, " +
                $"expected ValidationException {Py.Repr(IncorrectOperandType)}");
        }

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(untouched["entries"], Null()),
            "a refused list_append must leave the NULL attribute as stored; it reads " +
            Py.Repr(untouched["entries"]));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET entries = :empty",
            ExpressionAttributeValues = Item((":empty", L())),
        });
        var appended = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET entries = list_append(entries, :tail)",
            ExpressionAttributeValues = Item((":tail", L(N("7")))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(appended.Attributes, Item(("entries", L(N("7"))))),
            "list_append over an empty List should yield the appended element; UPDATED_NEW was " +
            Py.Repr(appended.Attributes));

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final["entries"], L(N("7"))),
            $"the attribute should now be a one-element List; it reads {Py.Repr(final["entries"])}");
    }
}
