// Translated from behavioral/dynamodb/check_update_item_between_on_number_orders_numerically_inclusive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-between-on-number-orders-numerically-inclusive</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBetweenOnNumberOrdersNumericallyInclusive
{
    private const string Check = "update-item-between-on-number-orders-numerically-inclusive";

    // 38 significant digits, the largest precision a Number holds: just above nine.
    private static readonly string JustAboveNine = "9." + new string('0', 36) + "1";

    /// <summary>
    /// BETWEEN on a Number attribute compares numerically and includes both bounds: 9 lies in
    /// [1, 10] and [9, 9], not in [9.0...01, 10], and string bounds never match a number.
    /// An absent attribute or a path under an absent map is never in range.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-between-on-number-orders-numerically-inclusive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-between-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("range")));
        var seed = Item(("pk", S("range")), ("n", N("9")), ("neg", N("-2.5")), ("hits", N("0")));
        await ddb.PutItemAsync(table, seed);

        async Task<string> Hits() => (await ddb.ConsistentItem(table, key))!["hits"].N;

        Task<UpdateItemResponse> Bump(string condition, AttributeValue lo, AttributeValue hi) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1")), (":lo", lo), (":hi", hi)),
        });

        var cases = new (string Condition, AttributeValue Lo, AttributeValue Hi, bool Holds)[]
        {
            // Lexicographically "9" sorts after "10"; numerically it lies inside.
            ("n BETWEEN :lo AND :hi", N("1"), N("10"), true),
            ("n BETWEEN :lo AND :hi", N("9"), N("9"), true),
            ("n BETWEEN :lo AND :hi", N(JustAboveNine), N("10"), false),
            ("n BETWEEN :lo AND :hi", N("-100"), N("8.9999"), false),
            ("neg BETWEEN :lo AND :hi", N("-3"), N("-2.5"), true),
            ("n BETWEEN :lo AND :hi", S("1"), S("99"), false),
            ("absent BETWEEN :lo AND :hi", N("-100"), N("100"), false),
            ("nestmap.leafval BETWEEN :lo AND :hi", N("-100"), N("100"), false),
        };
        var applied = 0;
        foreach (var (condition, lo, hi, holds) in cases)
        {
            var label = $"{condition} with :lo={Py.Repr(lo)} :hi={Py.Repr(hi)}";
            if (holds)
            {
                await Bump(condition, lo, hi);
                applied++;
            }
            else
            {
                var got = (await Refusal(
                    () => Bump(condition, lo, hi),
                    answer => $"{label} should be false, but the update ran: {answer}")).CodeAndMessage();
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
        var expected = new Dictionary<string, AttributeValue>(seed, StringComparer.Ordinal) { ["hits"] = N("3") };
        Ensure(Py.Equal(final, expected), $"final item is {Py.Repr(final)}");
    }
}
