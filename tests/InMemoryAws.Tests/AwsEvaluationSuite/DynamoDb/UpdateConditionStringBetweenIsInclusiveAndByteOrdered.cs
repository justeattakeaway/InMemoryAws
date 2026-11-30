// Translated from behavioral/dynamodb/check_update_condition_string_between_is_inclusive_and_byte_ordered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-string-between-is-inclusive-and-byte-ordered</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionStringBetweenIsInclusiveAndByteOrdered
{
    private const string Check = "update-condition-string-between-is-inclusive-and-byte-ordered";

    /// <summary>
    /// An UpdateItem condition `s BETWEEN :lo AND :hi` on a String attribute holds within and at
    /// both bounds by UTF-8 byte order, and is false, not invalid, for Number bounds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-string-between-is-inclusive-and-byte-ordered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-strbtw-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table still {Py.Repr(status)} at the deadline");

        var key = Item(("id", S("row-1")));
        const string glyph = "\U0001F600";
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("grade", S("kilo")), ("glyph", S(glyph)), ("hits", N("0"))));

        Task<UpdateItemResponse> Bump(AttributeValue lo, AttributeValue hi, string path = "grade") => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = $"{path} BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":one", N("1")), (":lo", lo), (":hi", hi)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();

        var inside = await Bump(S("alpha"), S("zulu"));
        Ensure(
            Py.Equal(inside.Attributes, Item(("hits", N("1")))),
            $"'kilo' BETWEEN 'alpha' AND 'zulu' returned {Py.Repr(inside.Attributes)}");
        var atBoth = await Bump(S("kilo"), S("kilo"));
        Ensure(
            Py.Equal(atBoth.Attributes, Item(("hits", N("2")))),
            $"'kilo' BETWEEN 'kilo' AND 'kilo' returned {Py.Repr(atBoth.Attributes)}");
        var atUpper = await Bump(S("k"), S("kilo"));
        Ensure(
            Py.Equal(atUpper.Attributes, Item(("hits", N("3")))),
            $"'kilo' BETWEEN 'k' AND 'kilo' returned {Py.Repr(atUpper.Attributes)}");

        // Upper-case letters sort before lower-case ones in UTF-8, so 'kilo' is above 'ZULU'.
        var got = await Refused(() => Bump(S("ALPHA"), S("ZULU")));
        Ensure(Py.Equal(got, ConditionFailed), $"'kilo' BETWEEN 'ALPHA' AND 'ZULU' gave {Py.Repr(got)}");
        got = await Refused(() => Bump(S("kilp"), S("zulu")));
        Ensure(Py.Equal(got, ConditionFailed), $"'kilo' BETWEEN 'kilp' AND 'zulu' gave {Py.Repr(got)}");
        got = await Refused(() => Bump(N("1"), N("9")));
        Ensure(Py.Equal(got, ConditionFailed), $"a String attribute BETWEEN two Number bounds gave {Py.Repr(got)}");

        // U+1F600 encodes as F0 9F 98 80 in UTF-8, above U+FFFD (EF BF BD) and below U+D7FF
        // (ED 9F BF) only in UTF-16 code units (D83D DE00), so these two bound pairs tell the
        // byte order apart from a code-unit order.
        var aboveBmp = await Bump(S("�"), S("\U0001F601"), path: "glyph");
        Ensure(
            Py.Equal(aboveBmp.Attributes, Item(("hits", N("4")))),
            $"U+1F600 BETWEEN U+FFFD AND U+1F601 returned {Py.Repr(aboveBmp.Attributes)}");
        got = await Refused(() => Bump(S("퟿"), S("�"), path: "glyph"));
        Ensure(Py.Equal(got, ConditionFailed), $"U+1F600 BETWEEN U+D7FF AND U+FFFD gave {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, Item(("id", S("row-1")), ("grade", S("kilo")), ("glyph", S(glyph)), ("hits", N("4")))),
            $"after four holding and four failing conditions the item is {Py.Repr(item)}");
    }
}
