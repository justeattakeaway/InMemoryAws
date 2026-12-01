// Translated from behavioral/dynamodb/check_update_item_attribute_type_binary_set_condition_matches_bs_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-binary-set-condition-matches-bs-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeBinarySetConditionMatchesBsOnly
{
    private const string Check = "update-item-attribute-type-binary-set-condition-matches-bs-only";

    /// <summary>
    /// attribute_type(path, 'BS') holds for a binary-set attribute, so the guarded update applies,
    /// while the neighbouring type names 'SS' and 'B' evaluate false and leave the item unchanged.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-binary-set-condition-matches-bs-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bstype-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("blob-holder")));
        byte[][] digests = [[0x0a, 0x0b], [0xff, 0x00, 0x01]];
        await ddb.PutItemAsync(table, Item(("doc", S("blob-holder")), ("digests", BS(digests)), ("hits", N("0"))));

        UpdateItemRequest Guarded(string want) => new()
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #h = #h + :inc",
            ConditionExpression = "attribute_type(#d, :want)",
            ExpressionAttributeNames = Names(("#h", "hits"), ("#d", "digests")),
            ExpressionAttributeValues = Item((":inc", N("1")), (":want", S(want))),
        };

        var request = Guarded("BS");
        request.ReturnValues = ReturnValue.UPDATED_NEW;
        var applied = await ddb.UpdateItemAsync(request);
        Ensure(
            Py.Equal(applied.Attributes, Item(("hits", N("1")))),
            $"update guarded by attribute_type(digests, 'BS') returned {Py.Repr(applied.Attributes)}, " +
            "expected hits raised to 1");

        foreach (var wrong in new[] { "SS", "B" })
        {
            var mismatched = Guarded(wrong);
            mismatched.ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD;
            var exc = await Refusal(
                () => ddb.UpdateItemAsync(mismatched),
                answer => $"UpdateItem was expected to fail its condition but returned {answer}");
            var got = exc.CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"attribute_type(digests, {Py.Repr(wrong)}) on a binary set answered {Py.Repr(got)}");
            var old = exc.OldItem();
            Ensure(
                old is not null && Py.Equal(old.GetValueOrDefault("hits"), N("1")),
                $"the refused update with type {Py.Repr(wrong)} returned old item {Py.Repr(old)}, expected hits 1");
        }

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(stored is not null, "the item vanished after the conditional updates");
        Ensure(
            Py.Equal(stored.GetValueOrDefault("hits"), N("1")),
            $"hits is {Py.Repr(stored.GetValueOrDefault("hits"))} after one matching and two mismatched conditions, expected 1");
        Ensure(
            Py.Equal(SortedBytes(stored["digests"].BS), SortedBytes(digests)),
            $"digests changed to {Py.Repr(stored["digests"])}");
    }
}
