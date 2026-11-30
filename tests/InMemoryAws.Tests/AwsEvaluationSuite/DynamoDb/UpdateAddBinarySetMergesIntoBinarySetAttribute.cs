// Translated from behavioral/dynamodb/check_update_add_binary_set_merges_into_binary_set_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-add-binary-set-merges-into-binary-set-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAddBinarySetMergesIntoBinarySetAttribute
{
    private const string Check = "update-add-binary-set-merges-into-binary-set-attribute";

    private static readonly byte[][] SeedMembers = [[0x00, 0x01], [0xfe, 0xff], "pq"u8.ToArray()];
    private static readonly byte[][] More = [[0xfe, 0xff], [0x7f]];

    /// <summary>
    /// ADD of a Binary Set onto a Binary Set attribute merges members byte-exactly with no
    /// duplicate; a String Set operand of the same text onto that attribute is refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-add-binary-set-merges-into-binary-set-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-addbs-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("pk", S("blob-holder")));
        await ddb.PutItemAsync(name, Item(("pk", S("blob-holder")), ("chunks", BS(SeedMembers))));

        var merged = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "ADD chunks :more",
            ExpressionAttributeValues = Item((":more", BS(More))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes["chunks"];
        var want = SortedBytes(SeedMembers.Concat(More).DistinctBy(Convert.ToHexString));
        var mergedTypes = Sorted(Py.Boto(merged).Keys);
        Ensure(Py.Equal(mergedTypes, new[] { "BS" }), $"the merged attribute came back typed {Py.Repr(mergedTypes)}");
        Ensure(
            Py.Equal(SortedBytes(merged.BS), want),
            $"UPDATED_NEW held {Py.Repr(SortedBytes(merged.BS))}, expected the union {Py.Repr(want)}");

        var stored = (await ddb.ConsistentItem(name, key))!["chunks"];
        var storedTypes = Sorted(Py.Boto(stored).Keys);
        Ensure(Py.Equal(storedTypes, new[] { "BS" }), $"the stored attribute is typed {Py.Repr(storedTypes)}, not BS");
        Ensure(
            stored.BS.Count == want.Count,
            $"{stored.BS.Count} members stored; the shared member must appear once of {want.Count}");
        Ensure(
            Py.Equal(SortedBytes(stored.BS), want),
            $"stored members {Py.Repr(SortedBytes(stored.BS))} != {Py.Repr(want)}");

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = "ADD chunks :text",
                ExpressionAttributeValues = Item((":text", SS("pq", "zz"))),
            }),
            answer => $"call succeeded where a refusal was expected: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"ADD of a String Set onto a Binary Set answered {Py.Repr(got)}");

        var again = (await ddb.ConsistentItem(name, key))!["chunks"];
        Ensure(
            again.BS is not null && Py.Equal(Sorted(Py.Boto(again).Keys), new[] { "BS" })
                && Py.Equal(SortedBytes(again.BS), SortedBytes(stored.BS)),
            $"the refused ADD altered the set from {Py.Repr(stored)} to {Py.Repr(again)}");
    }
}
