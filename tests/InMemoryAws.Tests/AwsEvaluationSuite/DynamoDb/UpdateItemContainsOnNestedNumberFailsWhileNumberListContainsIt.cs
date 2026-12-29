// Translated from behavioral/dynamodb/check_update_item_contains_on_nested_number_fails_while_number_list_contains_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-on-nested-number-fails-while-number-list-contains-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsOnNestedNumberFailsWhileNumberListContainsIt
{
    private const string Check = "update-item-contains-on-nested-number-fails-while-number-list-contains-it";
    private static readonly (string Alias, string Name)[] AllNames = [("#sc", "scores"), ("#st", "stats"), ("#b", "best"), ("#note", "note")];

    /// <summary>
    /// contains() on a Number reached through a list index or a map key is accepted but false, even
    /// for an equal operand, so UpdateItem fails with ConditionalCheckFailedException; the List holding
    /// that Number matches it by numeric value, though not as a String.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-on-nested-number-fails-while-number-list-contains-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nnum-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var key = Item(("id", S("num-1")));
        var stored = Spread(
            key,
            ("scores", L(N("7"), N("420"))),
            ("stats", M(("best", N("420")))));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> NoteIfContains(string path, AttributeValue operand, string note) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #note = :note",
            ConditionExpression = $"contains({path}, :x)",
            ExpressionAttributeNames = Names([.. AllNames.Where(n => path.Contains(n.Alias, StringComparison.Ordinal) || n.Alias == "#note")]),
            ExpressionAttributeValues = Item((":x", operand), (":note", S(note))),
        });

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        foreach (var (path, operand) in new[]
        {
            ("#sc[1]", N("420")),
            ("#sc[1]", N("42")),
            ("#st.#b", N("420")),
            ("#st.#b", S("42")),
            ("#sc", S("420")),
        })
        {
            var got = await RefusedWith(
                () => NoteIfContains(path, operand, path),
                answer => $"the conditional update applied, expected it refused: {answer}");
            Ensure(
                got == ConditionFailed,
                $"contains({path}, {Py.Repr(operand)}): expected {Py.Repr(ConditionFailed)}, got {Py.Repr(got)}");
        }

        var after = await Read();
        Ensure(Py.Equal(after, stored), $"failed conditions still changed the item: {Py.Repr(after)}");

        await NoteIfContains("#sc", N("420.0"), "list-by-value");
        after = await Read();
        Ensure(
            Py.Equal(after.GetValueOrDefault("note"), S("list-by-value")),
            $"contains(scores, 420.0) on a List holding 420 did not apply: {Py.Repr(after)}");
        Ensure(Py.Equal(after["scores"], stored["scores"]), $"the tested list changed to {Py.Repr(after["scores"])}");
    }
}
