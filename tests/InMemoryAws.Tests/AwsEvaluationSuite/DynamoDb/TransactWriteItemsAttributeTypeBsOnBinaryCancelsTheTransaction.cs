// Translated from behavioral/dynamodb/check_transact_write_items_attribute_type_bs_on_binary_cancels_the_transaction.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-attribute-type-bs-on-binary-cancels-the-transaction</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsAttributeTypeBsOnBinaryCancelsTheTransaction
{
    private const string Check = "transact-write-items-attribute-type-bs-on-binary-cancels-the-transaction";

    /// <summary>
    /// A TransactWriteItems Update guarded by attribute_type(path, 'BS') on a Binary attribute
    /// cancels the whole transaction with ConditionalCheckFailed; with 'B' both writes commit.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-attribute-type-bs-on-binary-cancels-the-transaction")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbin-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var scan = Item(("doc", S("scan-0042")), ("page", B([0xff, 0xd8, 0x00, 0x10])), ("rev", N("1")));
        await ddb.PutItemAsync(table, scan);
        var scanKey = Item(("doc", scan["doc"]));

        Task<TransactWriteItemsResponse> Bump(string typeName) =>
            ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        Update = new Update
                        {
                            TableName = table,
                            Key = scanKey,
                            UpdateExpression = "SET #rev = #rev + :one",
                            ConditionExpression = "attribute_type(#page, :kind)",
                            ExpressionAttributeNames = Names(("#rev", "rev"), ("#page", "page")),
                            ExpressionAttributeValues = Item((":one", N("1")), (":kind", S(typeName))),
                            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
                        },
                    },
                    new TransactWriteItem
                    {
                        Put = new Put { TableName = table, Item = Item(("doc", S($"audit-{typeName}")), ("of", scan["doc"])) },
                    },
                ],
            });

        var resp = await Refusal(
            () => Bump("BS"),
            output => $"the transaction was expected to be cancelled but returned {output}");
        var got = resp.CodeAndMessage();
        Ensure(
            got == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[ConditionalCheckFailed, None]"),
            $"attribute_type(page, 'BS') on a Binary answered {Py.Repr(got)}");
        var reasons = resp.CancellationReasons();
        Ensure(reasons is { Count: 2 }, $"expected one cancellation reason per action, got {Py.Repr(resp.BotoReasons())}");
        var codes = reasons.Select(r => r.Code).ToList();
        Ensure(codes.SequenceEqual(["ConditionalCheckFailed", "None"]), $"cancellation reason codes were {Py.Repr(codes)}");
        Ensure(
            Py.Equal(reasons[0].Item, scan),
            $"the failed Update reported the old item as {Py.Repr(reasons[0].Item)}");

        var untouched = await ddb.ConsistentItem(table, scanKey);
        Ensure(Py.Equal(untouched, scan), $"the cancelled Update left {Py.Repr(untouched)}");
        var noAudit = await ddb.ConsistentItem(table, Item(("doc", S("audit-BS"))));
        Ensure(noAudit is null, $"the Put of a cancelled transaction was written: {Py.Repr(noAudit)}");

        // The legal neighbour: 'B' names the Binary's own type, so both actions commit.
        await Bump("B");
        var bumped = await ddb.ConsistentItem(table, scanKey);
        Ensure(Py.Equal(bumped, scan.Plus(("rev", N("2")))), $"the committed Update left {Py.Repr(bumped)}");
        var audit = await ddb.ConsistentItem(table, Item(("doc", S("audit-B"))));
        Ensure(
            Py.Equal(audit, Item(("doc", S("audit-B")), ("of", scan["doc"]))),
            $"the committed Put reads {Py.Repr(audit)}");
    }
}
