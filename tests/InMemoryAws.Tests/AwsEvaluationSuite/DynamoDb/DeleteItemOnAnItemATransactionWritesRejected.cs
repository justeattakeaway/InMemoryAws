// Translated from behavioral/dynamodb/check_delete_item_on_an_item_a_transaction_writes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-on-an-item-a-transaction-writes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemOnAnItemATransactionWritesRejected
{
    private const string Check = "delete-item-on-an-item-a-transaction-writes-rejected";
    private const string TxnCancelled = "TransactionCanceledException";
    private const int SideWrites = 9;
    private const int Transactions = 6;
    private const int Deleters = 4;
    private const int DeletesEach = 2;

    // The contention stops at the first conflicted delete, or after this many rounds.
    private const int Rounds = 3;
    private static readonly (string? Code, string? Message) Conflict = ("TransactionConflictException", "Transaction is ongoing for the item");
    private static readonly Dictionary<string, AttributeValue> Ticket = Item(("pk", S("ticket#7")));

    /// <summary>
    /// DeleteItem on an item an in-flight TransactWriteItems writes is refused with
    /// TransactionConflictException and its exact message, and the item survives with every commit.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbTransactionConflicts, "a transaction is applied whole under one lock, so no DeleteItem ever finds one ongoing for its item")]
    [DisplayName("dynamodb.delete-item-on-an-item-a-transaction-writes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // A single attempt, so no refusal is absorbed by an SDK retry.
        var plain = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-delconflict-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        await ddb.PutItemAsync(table, Ticket.With(("stamps", N("0"))));

        // The condition never holds, so a delete that meets no transaction is refused on its condition
        // and none can remove the ticket.
        Task<DeleteItemResponse> GuardedDelete() => plain.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = Ticket,
            ConditionExpression = "stamps < :floor",
            ExpressionAttributeValues = Item((":floor", N("0"))),
        });

        // Positive control: uncontended, the guarded delete is refused on its condition and the
        // ticket stays.
        var got = await RefusedWith(GuardedDelete, _ => "a DeleteItem whose condition is false was accepted");
        Ensure(got == ConditionFailed, $"an uncontended false-condition delete is {Py.Repr(ConditionFailed)}, got {Py.Repr(got)}");
        Ensure(await ddb.ConsistentItem(table, Ticket) is not null, "a refused delete must leave the ticket in place");

        List<TransactWriteItem> Stamp(string label) =>
        [
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = table,
                    Key = Ticket,
                    UpdateExpression = "ADD stamps :one",
                    ExpressionAttributeValues = Item((":one", N("1"))),
                },
            },
            .. Enumerable.Range(0, SideWrites).Select(j => new TransactWriteItem
            {
                Put = new Put { TableName = table, Item = Item(("pk", S($"stub#{label}#{j}"))) },
            }),
        ];

        var refusals = new List<(string? Code, string? Message)>();
        var txnCodes = new List<string?>();
        var deletesAccepted = 0;
        var commits = 0;

        for (var round = 0; round < Rounds; round++)
        {
            var rnd = round;
            var lineUp = new StartLine(Transactions + Deleters);

            async Task Stamper(int n)
            {
                await lineUp.Wait(ctx.CancellationToken);
                var error = await FidelityContext.CaptureError(
                    () => plain.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Stamp($"{rnd}.{n}") }));
                if (error is not null)
                {
                    txnCodes.Add(error.Code);
                    return;
                }

                commits++;
            }

            async Task Deleter()
            {
                await lineUp.Wait(ctx.CancellationToken);
                for (var i = 0; i < DeletesEach; i++)
                {
                    var error = await FidelityContext.CaptureError(GuardedDelete);
                    if (error is not null)
                    {
                        refusals.Add(error.CodeAndMessage());
                        continue;
                    }

                    deletesAccepted++;
                }
            }

            using (ctx.Concurrently())
            {
                List<Task> work =
                [
                    .. Enumerable.Range(0, Transactions).Select(n => FidelityTime.Run(() => Stamper(n))),
                    .. Enumerable.Range(0, Deleters).Select(_ => FidelityTime.Run(Deleter)),
                ];
                await Task.WhenAll(work);
            }

            if (refusals.Contains(Conflict))
            {
                break;
            }
        }

        Ensure(deletesAccepted == 0, $"a delete whose condition is false was accepted {deletesAccepted} times");
        Ensure(
            refusals.Contains(Conflict),
            $"no DeleteItem met an ongoing transaction across {Rounds} rounds of {Transactions} " +
            $"transactions on the same item; expected {Py.Repr(Conflict)}");
        var unexplained = refusals.Where(r => r != Conflict && r != ConditionFailed).Distinct().Order().ToList();
        Ensure(
            unexplained.Count == 0,
            $"a delete is refused as {Py.Repr(Conflict)} while a transaction holds the item and as " +
            $"{Py.Repr(ConditionFailed)} otherwise; got {Py.Repr(unexplained)}");
        var oddTxn = txnCodes.Where(c => c != TxnCancelled).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(oddTxn.Count == 0, $"a transaction that loses is cancelled as {Py.Repr(TxnCancelled)}; got {Py.Repr(oddTxn)}");

        var ticket = await ddb.ConsistentItem(table, Ticket);
        Ensure(ticket is not null, "the ticket must survive every refused delete");
        Ensure(
            ticket["stamps"].N == commits.ToString(CultureInfo.InvariantCulture),
            $"the ticket carries one stamp per committed transaction ({commits}), got {Py.Repr(ticket["stamps"].N)}");

        // Restore: an uncontended delete whose condition holds removes the ticket.
        await plain.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = Ticket, ConditionExpression = "attribute_exists(pk)" });
        Ensure(await ddb.ConsistentItem(table, Ticket) is null, "an accepted DeleteItem leaves no ticket for a consistent read");
    }
}
