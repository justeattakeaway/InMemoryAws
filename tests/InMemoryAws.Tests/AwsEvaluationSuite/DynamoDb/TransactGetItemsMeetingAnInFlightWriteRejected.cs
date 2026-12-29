// Translated from behavioral/dynamodb/check_transact_get_items_meeting_an_in_flight_write_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-get-items-meeting-an-in-flight-write-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactGetItemsMeetingAnInFlightWriteRejected
{
    private const string Check = "transact-get-items-meeting-an-in-flight-write-rejected";
    private const string Cancelled = "TransactionCanceledException";
    private const string ConflictReason = "TransactionConflict";
    private const string NoReason = "None";
    private const int Writers = 6;
    private const int Readers = 4;
    private const int ReadsEach = 2;

    // The contention stops at the first cancelled read, or after this many rounds.
    private const int Rounds = 3;

    private static readonly Dictionary<string, AttributeValue>[] Pair =
        [Item(("pk", S("pair#left"))), Item(("pk", S("pair#right")))];

    /// <summary>
    /// TransactGetItems meeting an in-flight TransactWriteItems on its items is cancelled with
    /// TransactionConflict reasons, and every read it completes sees both items of one write.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbTransactionConflicts, "transactions never overlap, so no TransactGetItems is ever cancelled for TransactionConflict")]
    [DisplayName("dynamodb.transact-get-items-meeting-an-in-flight-write-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;

        // One attempt per call, so each cancellation AWS returns is seen.
        var direct = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-txgetconflict-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Task<TransactWriteItemsResponse> WriteVersion(int version) =>
            direct.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    .. Pair.Select(key => new TransactWriteItem
                    {
                        Put = new Put { TableName = table, Item = key.Plus(("version", N(version.ToString(CultureInfo.InvariantCulture)))) },
                    }),
                ],
            });

        Task<TransactGetItemsResponse> ReadPair() =>
            direct.TransactGetItemsAsync(new TransactGetItemsRequest
            {
                TransactItems = [.. Pair.Select(key => new TransactGetItem { Get = new Get { TableName = table, Key = key } })],
            });

        // Positive control: with nothing in flight, the read returns the pair one write left.
        await WriteVersion(0);
        var seen = Versions(await ReadPair());
        Ensure(seen == ("0", "0"), $"an uncontended read returns both items at version 0, got {Py.Repr(seen)}");

        var cancelledReads = new List<(string? Code, string? Message, List<string?> Reasons)>();
        var completedReads = new List<(string? Left, string? Right)>();
        var writerCodes = new List<string?>();
        var committedVersions = new HashSet<int> { 0 };
        var sync = new Lock();

        for (var round = 0; round < Rounds; round++)
        {
            var rnd = round;
            var barrier = new Barrier(Writers + Readers);

            async Task Writer(int n)
            {
                var version = 1 + (rnd * Writers) + n;
                await barrier.Wait(TimeSpan.FromSeconds(30));
                var error = await FidelityContext.CaptureError(() => WriteVersion(version));
                lock (sync)
                {
                    if (error is not null)
                    {
                        writerCodes.Add(error.Code);
                    }
                    else
                    {
                        committedVersions.Add(version);
                    }
                }
            }

            async Task Reader()
            {
                await barrier.Wait(TimeSpan.FromSeconds(30));
                for (var read = 0; read < ReadsEach; read++)
                {
                    var (resp, error) = await FidelityContext.Capture(ReadPair);
                    lock (sync)
                    {
                        if (error is not null)
                        {
                            cancelledReads.Add((error.Code, error.Message, [.. (error.CancellationReasons() ?? []).Select(r => r.Code)]));
                        }
                        else
                        {
                            completedReads.Add(Versions(resp!));
                        }
                    }
                }
            }

            using (ctx.Concurrently())
            {
                await Task.WhenAll(
                [
                    .. Enumerable.Range(0, Writers).Select(n => FidelityTime.Run(() => Writer(n))),
                    .. Enumerable.Range(0, Readers).Select(_ => FidelityTime.Run(Reader)),
                ]);
            }

            if (cancelledReads.Count > 0)
            {
                break;
            }
        }

        Ensure(
            cancelledReads.Count > 0,
            $"no TransactGetItems was cancelled across {Rounds} rounds of {Writers} concurrent " +
            $"writes to the same items; expected {Py.Repr(Cancelled)} with {Py.Repr(ConflictReason)}");
        foreach (var (code, message, reasons) in cancelledReads)
        {
            Ensure(code == Cancelled, $"a read meeting an in-flight write is {Py.Repr(Cancelled)}, got {Py.Repr(code)}");
            Ensure(reasons.Count == Pair.Length, $"one cancellation reason per read item, got {Py.Repr(reasons)}");
            Ensure(reasons.Contains(ConflictReason), $"a conflicted read names {Py.Repr(ConflictReason)}, got {Py.Repr(reasons)}");
            Ensure(
                reasons.Where(r => r != ConflictReason).All(r => r == NoReason),
                $"an item that did not conflict carries reason {Py.Repr(NoReason)}, got {Py.Repr(reasons)}");
            Ensure(
                message == CancelText(reasons),
                $"the message lists the reasons in item order: expected {Py.Repr(CancelText(reasons))}, " +
                $"got {Py.Repr(message)}");
        }

        var oddWriters = writerCodes.Where(c => c != Cancelled).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(oddWriters.Count == 0, $"a write that loses is cancelled as {Py.Repr(Cancelled)}; got {Py.Repr(oddWriters)}");
        bool Committed((string? Left, string? Right) v) =>
            v.Left == v.Right && v.Left is not null && committedVersions.Contains(int.Parse(v.Left, CultureInfo.InvariantCulture));
        var torn = completedReads.Where(v => !Committed(v)).ToList();
        Ensure(
            torn.Count == 0,
            "a completed TransactGetItems returns both items of one committed write; got torn or " +
            $"uncommitted pairs {Py.Repr(torn)}");

        // Restore: once the writers are done, the identical read completes and both items agree.
        var final = Versions(await ReadPair());
        Ensure(
            Committed(final),
            $"after the writes, the read returns one committed version for both items, got {Py.Repr(final)}");
    }

    private static string CancelText(List<string?> reasonCodes) =>
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        $"[{string.Join(", ", reasonCodes)}]";

    private static (string? Left, string? Right) Versions(TransactGetItemsResponse resp)
    {
        var versions = resp.Responses.Select(r => r.Item?.GetValueOrDefault("version")?.N).ToList();
        Ensure(versions.Count == Pair.Length, $"one response per read item, got {Py.Repr(versions)}");
        return (versions[0], versions[1]);
    }

    /// <summary><c>threading.Barrier</c>: every participant waits until all have arrived.</summary>
    private sealed class Barrier(int participants)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        public async Task Wait(TimeSpan timeout)
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _all.TrySetResult();
            }

            Ensure(await FidelityTime.WaitAsync(_all.Task, timeout), "BrokenBarrierError");
        }
    }
}
