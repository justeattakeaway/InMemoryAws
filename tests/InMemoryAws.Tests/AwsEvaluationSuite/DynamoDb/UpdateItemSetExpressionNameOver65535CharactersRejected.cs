// Translated from behavioral/dynamodb/check_update_item_set_expression_name_over_65535_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-expression-name-over-65535-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetExpressionNameOver65535CharactersRejected
{
    private const string Check = "update-item-set-expression-name-over-65535-characters-rejected";
    private const int NameCeiling = 65535;

    /// <summary>
    /// An UpdateItem SET through a name substitute of 65535 characters writes that attribute; one
    /// of 65536 characters is refused and the stored item stays exactly as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-expression-name-over-65535-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-uisn-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("ledger")));
        await ddb.PutItemAsync(table, Spread(key, ("balance", N("100"))));

        Task<UpdateItemResponse> SetNamed(string name, string value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #n = :v, balance = balance + :d",
            ExpressionAttributeNames = Names(("#n", name)),
            ExpressionAttributeValues = Item((":v", S(value)), (":d", N("5"))),
        });

        var ceilingName = new string('u', NameCeiling);
        await SetNamed(ceilingName, "written");
        var afterOk = await ddb.ConsistentItem(table, key);
        var expectOk = Spread(key, ("balance", N("105")), (ceilingName, S("written")));
        Ensure(
            Py.Equal(afterOk, expectOk),
            $"the {NameCeiling}-character SET should add that attribute and bump balance to 105; " +
            $"read name lengths {Lengths(afterOk)}, balance {Py.Repr(afterOk?.GetValueOrDefault("balance"))}");

        var tooLong = ceilingName + "u";
        var got = await RefusedWith(
            () => SetNamed(tooLong, "never"),
            answer => $"the update was expected to be refused; it returned {answer[..Math.Min(300, answer.Length)]}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: " +
            $"Attribute name is too large, must be less than {NameCeiling + 1} bytes for key #n");
        Ensure(got == want, $"a {tooLong.Length}-character substitute gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusal, expectOk),
            "the refused update must change nothing, balance included; read name lengths " +
            $"{Lengths(afterRefusal)}, balance {Py.Repr(afterRefusal?.GetValueOrDefault("balance"))}");
    }

    private static string Lengths(Dictionary<string, AttributeValue>? item) =>
        Py.Repr((item ?? []).Keys.Select(n => n.Length).Order().ToList());
}
