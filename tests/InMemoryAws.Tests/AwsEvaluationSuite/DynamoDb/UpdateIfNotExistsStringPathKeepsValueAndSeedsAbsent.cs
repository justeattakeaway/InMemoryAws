// Translated from behavioral/dynamodb/check_update_if_not_exists_string_path_keeps_value_and_seeds_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-if-not-exists-string-path-keeps-value-and-seeds-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateIfNotExistsStringPathKeepsValueAndSeedsAbsent
{
    private const string Check = "update-if-not-exists-string-path-keeps-value-and-seeds-absent";

    /// <summary>
    /// if_not_exists on a String path evaluates to the stored String, even with a Number default,
    /// and to the default where the attribute or the whole item is absent; adding a Number to it
    /// succeeds on an absent path but is refused once the path holds a String.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-if-not-exists-string-path-keeps-value-and-seeds-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tname = FidelityContext.UniqueName("sim2real-ine-str-");
        await ddb.CreateKeyedTable(tname, "k", Check);
        ctx.OnCleanup(DropTable(ddb, tname));
        await ddb.WaitForTableExists(tname, delaySeconds: 2, maxAttempts: 120);

        var present = Item(("k", S("has-title")));
        await ddb.PutItemAsync(tname, Item(("k", S("has-title")), ("title", S("Original"))));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = present,
            UpdateExpression =
                "SET title = if_not_exists(title, :fallback), " +
                "copy_of = if_not_exists(title, :numeric), " +
                "subtitle = if_not_exists(subtitle, :fallback)",
            ExpressionAttributeValues = Item((":fallback", S("Fallback")), (":numeric", N("0"))),
        });
        var row = (await ddb.ConsistentItem(tname, present))!;
        Ensure(Py.Equal(row["title"], S("Original")), $"an existing String was replaced: {Py.Repr(row["title"])}");
        Ensure(
            Py.Equal(row["copy_of"], S("Original")),
            $"if_not_exists of an existing String with a Number default gave {Py.Repr(row["copy_of"])}");
        Ensure(
            Py.Equal(row["subtitle"], S("Fallback")),
            $"an absent attribute was not seeded with the default: {Py.Repr(row.GetValueOrDefault("subtitle"))}");

        var absent = Item(("k", S("never-written")));
        var seeded = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = absent,
            UpdateExpression = "SET title = if_not_exists(title, :fallback)",
            ExpressionAttributeValues = Item((":fallback", S("Fallback"))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(seeded, Item(("k", S("never-written")), ("title", S("Fallback")))),
            $"an update on an absent item produced {Py.Repr(seeded)}");

        var control = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tname,
            Key = present,
            UpdateExpression = "SET tally = if_not_exists(tally, :zero) + :one",
            ExpressionAttributeValues = Item((":zero", N("0")), (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(control, Item(("tally", N("1")))),
            $"adding a Number to if_not_exists of an absent path gave {Py.Repr(control)}");
        row = (await ddb.ConsistentItem(tname, present))!;
        Ensure(Py.Equal(row["tally"], N("1")), $"the seeded sum was stored as {Py.Repr(row.GetValueOrDefault("tally"))}");

        // The existing String makes the arithmetic operand a String, so the sum is refused.
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tname,
                Key = present,
                UpdateExpression = "SET title = if_not_exists(title, :zero) + :one",
                ExpressionAttributeValues = Item((":zero", N("0")), (":one", N("1"))),
            }),
            answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"adding a Number to an existing String through if_not_exists answered {Py.Repr(got)}");
        var unchanged = await ddb.ConsistentItem(tname, present);
        Ensure(Py.Equal(unchanged, row), $"the refused update changed the item to {Py.Repr(unchanged)}");
    }
}
