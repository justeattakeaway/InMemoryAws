// Translated from behavioral/dynamodb/check_update_item_condition_contains_binary_set_whole_member_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-binary-set-whole-member-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsBinarySetWholeMemberOnly
{
    private const string Check = "update-item-condition-contains-binary-set-whole-member-only";

    /// <summary>
    /// contains() on a Binary Set holds for a whole member's bytes only: a leading byte run of a
    /// member, or a String spelling the member's base64, is not a member.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-binary-set-whole-member-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsmember-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("k", S("digests")));
        await ddb.PutItemAsync(table, Item(
            ("k", S("digests")),
            ("digests", BS([0x01, 0x02, 0x03], [0xfe, 0xff])),
            ("mark", S("start"))));

        Func<Task<UpdateItemResponse>> When(string condition, AttributeValue operand, string mark) =>
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET mark = :m",
                ConditionExpression = condition,
                ExpressionAttributeValues = Item((":x", operand), (":m", S(mark))),
            });

        async Task<string> Mark() => (await ddb.ConsistentItem(table, key))!["mark"].S;

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update under an unmet condition succeeded: {answer}")).CodeAndMessage();

        var got = await Refused(When("contains(digests, :x)", B([0x01, 0x02]), "prefix"));
        Ensure(Py.Equal(got, ConditionFailed), $"contains() with a member's leading bytes answered {Py.Repr(got)}");
        var mark = await Mark();
        Ensure(mark == "start", $"an unmet contains() left mark={Py.Repr(mark)}");

        // "AQID" is the base64 text of the member 0x010203.
        got = await Refused(When("contains(digests, :x)", S("AQID"), "base64-text"));
        Ensure(Py.Equal(got, ConditionFailed), $"contains() with a String of the member's base64 answered {Py.Repr(got)}");
        mark = await Mark();
        Ensure(mark == "start", $"an unmet contains() left mark={Py.Repr(mark)}");

        await When("NOT contains(digests, :x)", B([0x01, 0x02]), "not-prefix")();
        mark = await Mark();
        Ensure(mark == "not-prefix", $"NOT contains() of a non-member left mark={Py.Repr(mark)}");

        await When("contains(digests, :x)", B([0x01, 0x02, 0x03]), "whole")();
        mark = await Mark();
        Ensure(mark == "whole", $"contains() of a whole member left mark={Py.Repr(mark)}");

        await When("contains(digests, :x)", B([0xfe, 0xff]), "second")();
        mark = await Mark();
        Ensure(mark == "second", $"contains() of the other member left mark={Py.Repr(mark)}");
    }
}
