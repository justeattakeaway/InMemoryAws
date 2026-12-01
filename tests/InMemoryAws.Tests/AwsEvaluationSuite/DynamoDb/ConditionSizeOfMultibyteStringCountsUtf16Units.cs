// Translated from behavioral/dynamodb/check_condition_size_of_multibyte_string_counts_utf16_units.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.condition-size-of-multibyte-string-counts-utf16-units</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionSizeOfMultibyteStringCountsUtf16Units
{
    private const string Check = "condition-size-of-multibyte-string-counts-utf16-units";

    // Seven code points, eight UTF-16 units and thirteen UTF-8 bytes: the G clef lies outside the
    // Basic Multilingual Plane, so its three counts all differ.
    private const string Word = "héllo€\U0001d11e";

    /// <summary>
    /// size() of a String attribute in an UpdateItem condition counts its UTF-16 code units, not
    /// its code points or UTF-8 bytes, so a character outside the BMP counts as two.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.condition-size-of-multibyte-string-counts-utf16-units")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await OpenTable(ctx, ddb);
        var key = Item(("id", S("label-1")));
        await ddb.PutItemAsync(table, Item(("id", S("label-1")), ("word", S(Word)), ("hits", N("0"))));
        var nPoints = Word.EnumerateRunes().Count();
        var nUtf16 = Word.Length;
        var nBytes = Encoding.UTF8.GetByteCount(Word);

        Func<Task<UpdateItemResponse>> Guarded(int n) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "size(word) = :n",
            ExpressionAttributeValues = Item((":one", N("1")), (":n", N(n.ToString(CultureInfo.InvariantCulture)))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var applied = await Guarded(nUtf16)();
        Ensure(
            Py.Equal(applied.Attributes, Item(("hits", N("1")))),
            $"size(word) = {nUtf16} (UTF-16 units of {Py.Repr(Word)}) returned " +
            $"{Py.Repr(applied.Attributes)}, expected the update to apply and hits to become 1");

        foreach (var (label, n) in new[] { ("code points", nPoints), ("UTF-8 bytes", nBytes) })
        {
            var got = (await Refusal(Guarded(n), answer => $"expected the update to be refused, but it returned {answer}")).CodeAndMessage();
            Ensure(got == ConditionFailed, $"size(word) = {n} (the {label}) answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(stored, Item(("id", S("label-1")), ("word", S(Word)), ("hits", N("1")))),
            $"a consistent read returned {Py.Repr(stored)}; only the UTF-16 condition may have applied");
    }

    /// <summary>An on-demand table keyed by a string <c>id</c>, ACTIVE, its delete registered.</summary>
    private static async Task<string> OpenTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-sizecond-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 60));
        var left = ctx.TimeLeftSeconds is var l and > 0 ? l : 600.0;
        await ddb.UntilActive(name, Math.Max(30.0, Math.Min(240.0, left - 60.0)), status => $"table {name} still {Py.Repr(status)} when its wait ran out");
        return name;
    }
}
