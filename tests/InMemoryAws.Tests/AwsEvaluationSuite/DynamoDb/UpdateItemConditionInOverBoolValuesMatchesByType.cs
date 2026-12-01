// Translated from behavioral/dynamodb/check_update_item_condition_in_over_bool_values_matches_by_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-in-over-bool-values-matches-by-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionInOverBoolValuesMatchesByType
{
    private const string Check = "update-item-condition-in-over-bool-values-matches-by-type";

    /// <summary>
    /// A ConditionExpression IN list of BOOL values matches a stored BOOL by type and value:
    /// true IN (true, false) holds, while a number 1, a string "true" or a stored NULL never matches.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-in-over-bool-values-matches-by-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-boolin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("flags")));
        Dictionary<string, AttributeValue> Seed(string hits) => Item(
            ("pk", S("flags")),
            ("flag", Bool(true)),
            ("num", N("1")),
            ("word", S("true")),
            ("blank", Null()),
            ("hits", N(hits)));
        await ddb.PutItemAsync(table, Seed("0"));

        async Task<string> Hits() => (await ddb.ConsistentItem(table, key))!["hits"].N;

        Task<UpdateItemResponse> Bump(string condition, Dictionary<string, AttributeValue> values)
        {
            var all = Item((":one", N("1")));
            foreach (var (name, value) in values)
            {
                all[name] = value;
            }

            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD hits :one",
                ConditionExpression = condition,
                ExpressionAttributeValues = all,
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            });
        }

        var cases = new (string Condition, Dictionary<string, AttributeValue> Values, bool Holds)[]
        {
            ("flag IN (:t, :f)", Item((":t", Bool(true)), (":f", Bool(false))), true),
            ("flag IN (:f)", Item((":f", Bool(false))), false),
            ("flag IN (:n, :s)", Item((":n", N("1")), (":s", S("true"))), false),
            ("num IN (:t, :f)", Item((":t", Bool(true)), (":f", Bool(false))), false),
            ("word IN (:t, :f)", Item((":t", Bool(true)), (":f", Bool(false))), false),
            ("blank IN (:t, :f)", Item((":t", Bool(true)), (":f", Bool(false))), false),
            ("NOT flag IN (:f)", Item((":f", Bool(false))), true),
            ("flag IN (:f, :n, :t)", Item((":f", Bool(false)), (":n", N("1")), (":t", Bool(true))), true),
        };
        var applied = 0;
        foreach (var (condition, values, holds) in cases)
        {
            var before = await Hits();
            if (holds)
            {
                await Bump(condition, values);
                applied++;
            }
            else
            {
                var exc = await Refusal(
                    () => Bump(condition, values),
                    answer => $"{Py.Repr(condition)} should be false, but the update ran: {answer}");
                var got = exc.CodeAndMessage();
                Ensure(
                    Py.Equal(got, ConditionFailed),
                    $"{Py.Repr(condition)} should be false and fail the write; it gave {Py.Repr(got)}");
                var old = exc.OldItem();
                Ensure(Py.Equal(old, Seed(before)), $"{Py.Repr(condition)} failure returned old item {Py.Repr(old)}");
            }

            var after = await Hits();
            var want = applied.ToString(CultureInfo.InvariantCulture);
            Ensure(
                after == want,
                $"after {Py.Repr(condition)} the counter is {Py.Repr(after)}, expected {want} applied updates");
        }

        var final = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(final, Seed("3")), $"final item is {Py.Repr(final)}");
    }
}
