// Translated from behavioral/dynamodb/check_update_item_number_comparison_exact_beyond_double_precision.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-number-comparison-exact-beyond-double-precision</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemNumberComparisonExactBeyondDoublePrecision
{
    private const string Check = "update-item-number-comparison-exact-beyond-double-precision";

    private const string Two53 = "9007199254740992";
    private const string Two53PlusOne = "9007199254740993";

    // Two 38-digit numbers that differ only in their last digit.
    private static readonly string Wide = "1" + new string('0', 36) + "1";
    private static readonly string WideFloor = "1" + new string('0', 37);

    /// <summary>
    /// &lt;, &lt;=, &gt; and &gt;= on a Number attribute compare exact decimals at 38 digits, past 2^53 and
    /// across exponent forms; a number against a string value, or an absent attribute, is false.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-number-comparison-exact-beyond-double-precision")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-numcmp-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("numbers")));
        var seed = Item(
            ("pk", S("numbers")),
            ("big", N(Two53PlusOne)),
            ("wide", N(Wide)),
            ("hundred", N("100")),
            ("hits", N("0")));
        await ddb.PutItemAsync(table, seed);

        async Task<string> Hits() => (await ddb.ConsistentItem(table, key))!["hits"].N;

        Task<UpdateItemResponse> Bump(string condition, AttributeValue value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1")), (":v", value)),
        });

        var cases = new (string Condition, AttributeValue Value, bool Holds)[]
        {
            ("big > :v", N(Two53), true),
            ("big <= :v", N(Two53), false),
            ("big >= :v", N(Two53PlusOne + ".000"), true),
            ("big < :v", N(Two53PlusOne + ".000"), false),
            ("wide > :v", N(WideFloor), true),
            ("wide <= :v", N(WideFloor), false),
            ("hundred <= :v", N("1E+2"), true),
            ("hundred < :v", N("1E+2"), false),
            ("hundred > :v", S("1"), false),
            ("absent < :v", N("1"), false),
            ("absent >= :v", N("-1"), false),
        };
        var applied = 0;
        foreach (var (condition, value, holds) in cases)
        {
            var label = $"{condition} with :v={Py.Repr(value)}";
            if (holds)
            {
                await Bump(condition, value);
                applied++;
            }
            else
            {
                var (output, error) = await FidelityContext.Capture(() => Bump(condition, value));
                if (error is null)
                {
                    throw Fail($"{label} should be false, but the update ran: {Py.Repr(output)}");
                }

                var got = error.CodeAndMessage();
                Ensure(
                    Py.Equal(got, ConditionFailed),
                    $"{label} should be false and fail the write; it gave {Py.Repr(got)}");
            }

            var after = await Hits();
            Ensure(
                after == applied.ToString(CultureInfo.InvariantCulture),
                $"after {label} the counter is {Py.Repr(after)}, expected {applied} applied updates");
        }

        var final = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(seed) { ["hits"] = N("4") };
        Ensure(Py.Equal(final, expected), $"final item is {Py.Repr(final)}");
    }
}
