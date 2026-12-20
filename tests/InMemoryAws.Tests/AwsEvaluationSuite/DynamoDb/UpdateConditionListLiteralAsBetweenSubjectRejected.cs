// Translated from behavioral/dynamodb/check_update_condition_list_literal_as_between_subject_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-list-literal-as-between-subject-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionListLiteralAsBetweenSubjectRejected
{
    private const string Check = "update-condition-list-literal-as-between-subject-rejected";

    private const string ListOperand =
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for operator or function; " +
        "operator or function: BETWEEN, operand type: L";

    /// <summary>
    /// A List value as the tested operand of BETWEEN, between two stored Number attributes, is
    /// refused before evaluation and changes nothing; a Number value there applies the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-list-literal-as-between-subject-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-btwsub-");
        var budgetS = BudgetSeconds(ctx);

        await ddb.CreateKeyedTable(table, "zone", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, budgetS));
        await ddb.UntilActiveWithin(table, budgetS);

        var key = Item(("zone", S("greenhouse")));
        var stored = Item(("zone", S("greenhouse")), ("low_mark", N("15")), ("high_mark", N("30")), ("state", S("idle")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Guarded(AttributeValue probe) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #s = :run",
            ConditionExpression = ":probe BETWEEN low_mark AND high_mark",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((":run", S("running")), (":probe", probe)),
        });

        var got = await RefusedWith(() => Guarded(L(N("20"))), answer => $"UpdateItem was expected to be refused but returned {answer}");
        Ensure(
            Py.Equal(got, ("ValidationException", ListOperand)),
            $"':probe BETWEEN low_mark AND high_mark' with :probe a List answered {Py.Repr(got)}, expected " +
            $"('ValidationException', {Py.Repr(ListOperand)})");
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, stored), $"item after the refused update is {Py.Repr(item)}, expected {Py.Repr(stored)}");

        // Legal neighbour: a Number in the same position is compared against the stored bounds.
        await Guarded(N("20"));
        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored) { ["state"] = S("running") };
        Ensure(Py.Equal(final, want), $"item after the Number BETWEEN update is {Py.Repr(final)}, expected state='running'");
    }
}
