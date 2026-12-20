// Translated from behavioral/dynamodb/check_update_item_condition_expression_301_operators_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-expression-301-operators-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionExpression301OperatorsRejected
{
    private const string Check = "update-item-condition-expression-301-operators-rejected";

    /// <summary>
    /// An UpdateItem condition of 301 operators is refused naming the count and writes nothing,
    /// NOT and &lt;&gt; each counting as one, while a true condition of exactly 300 operators applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-expression-301-operators-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-opcap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120, _ => "the table did not become ACTIVE within 120 s");

        var key = Item(("pk", S("ledger")));
        await ddb.PutItemAsync(table, Item(("pk", S("ledger")), ("flag", S("on")), ("qty", N("0"))));
        var values = Item((":on", S("on")), (":one", N("1")));
        var overCap = (
            "ValidationException",
            "1 validation error detected: Invalid ConditionExpression: " +
            "The expression contains too many operators; operator count: 301");

        Task<UpdateItemResponse> Guarded(string condition, ReturnValue? returnValues = null) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET qty = qty + :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = values,
            ReturnValues = returnValues,
        });

        static string Accepted(string answer) => $"the request was expected to be refused but was accepted: {answer}";

        // 151 comparisons and 150 ANDs: one operator past the cap.
        var got = await RefusedWith(() => Guarded(Equalities(151)), Accepted);
        Ensure(Py.Equal(got, overCap), $"a 301-operator condition answered {Py.Repr(got)}, expected {Py.Repr(overCap)}");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["qty"], N("0")), $"the refused update changed qty to {Py.Repr(stored["qty"])}");

        // Two NOTs and two <> (4) + 2 ANDs + 148 comparisons + 147 ANDs = 301: past the cap only
        // when every NOT and every <> is counted; without them it would be 297.
        var negated = "NOT flag <> :on AND NOT flag <> :on AND " + Equalities(148);
        got = await RefusedWith(() => Guarded(negated), Accepted);
        Ensure(Py.Equal(got, overCap), $"the 301-operator negated condition answered {Py.Repr(got)}, expected {Py.Repr(overCap)}");
        stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["qty"], N("0")), $"the negated refusal changed qty to {Py.Repr(stored["qty"])}");

        // NOT and <> (2) + 149 comparisons + 149 ANDs = 300 operators, and the condition holds.
        var atCap = "NOT flag <> :on AND " + Equalities(149);
        var applied = await Guarded(atCap, ReturnValue.UPDATED_NEW);
        Ensure(
            Py.Equal(applied.Attributes, Item(("qty", N("1")))),
            $"the 300-operator condition returned {Py.Repr(applied.Attributes)}, expected qty 1");
        stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored, Item(("pk", S("ledger")), ("flag", S("on")), ("qty", N("1")))),
            $"after the at-cap update the item read back as {Py.Repr(stored)}");
    }

    private static string Equalities(int count) => string.Join(" AND ", Enumerable.Repeat("flag = :on", count));
}
