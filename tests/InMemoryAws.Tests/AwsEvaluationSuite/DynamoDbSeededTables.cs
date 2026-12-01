using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the generated seeded-table check families share (<c>ddb-frc-*</c>, <c>ddb-gsi-*</c>,
/// <c>ddb-sfa-*</c>, <c>ddb-ss-*</c>, <c>ddb-wf-*</c>): each check creates an on-demand table,
/// seeds it with BatchWriteItem, then grades Scan, Query or GetItem against what the seed implies.
/// The Python checks inline the same few helpers in every file; these are those helpers, and each
/// family's estate (its seed and table shape) builds on them: <see cref="FrcEstate"/>,
/// <see cref="GsiEstate"/>, <see cref="SfaEstate"/>, <see cref="SsEstate"/>, <see cref="WfEstate"/>.
/// </summary>
public static class SeededTable
{
    /// <summary>
    /// The families' <c>_make_table</c>: creates <paramref name="request"/> under a name minted from
    /// <paramref name="namePrefix"/>, on demand unless the request sets a billing mode, tagged
    /// <c>sim2real</c> = <paramref name="check"/>, deleted at cleanup, and waited to ACTIVE with
    /// <c>table_exists</c> (2 s delay).
    /// </summary>
    public static async Task<string> Create(
        FidelityContext ctx, string check, string namePrefix, CreateTableRequest request, int maxAttempts = 250)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(request);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName(namePrefix);
        request.TableName = name;
        request.Tags = [new Tag { Key = "sim2real", Value = check }];
        request.BillingMode ??= BillingMode.PAY_PER_REQUEST;
        await ddb.CreateTableAsync(request);
        ctx.OnCleanup(() => ddb.DeleteTableAsync(name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: maxAttempts);
        return name;
    }

    /// <summary>The families' <c>_seed</c>: every item in ONE BatchWriteItem, nothing left unprocessed.</summary>
    public static async Task SeedInOneBatch(IAmazonDynamoDB ddb, string table, IEnumerable<Dictionary<string, AttributeValue>> items)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var resp = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [table] = Puts(items) },
        });
        Ensure(
            resp.UnprocessedItems is not { Count: > 0 },
            $"BatchWriteItem left {Py.Repr(resp.UnprocessedItems ?? [])} unprocessed while seeding");
    }

    /// <summary>
    /// A larger seed: BatchWriteItem in 25-item batches, the API's own maximum, each asserted to leave
    /// nothing unprocessed with <paramref name="what"/> as the message's tail.
    /// </summary>
    public static async Task SeedInBatches(
        IAmazonDynamoDB ddb, string table, IEnumerable<Dictionary<string, AttributeValue>> items, string what = " while seeding")
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var all = items.ToList();
        for (var start = 0; start < all.Count; start += 25)
        {
            var resp = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new(StringComparer.Ordinal) { [table] = Puts(all.Skip(start).Take(25)) },
            });
            Ensure(
                resp.UnprocessedItems is not { Count: > 0 },
                $"BatchWriteItem left {Py.Repr(resp.UnprocessedItems ?? [])} unprocessed{what}");
        }
    }

    /// <summary>PutRequests for <paramref name="items"/>.</summary>
    public static List<WriteRequest> Puts(IEnumerable<Dictionary<string, AttributeValue>> items) =>
        [.. items.Select(item => new WriteRequest { PutRequest = new PutRequest { Item = item } })];

    /// <summary>
    /// The families' <c>_scan</c>: every page of a Scan, strongly consistent unless
    /// <paramref name="configure"/> says otherwise, with the items and the summed Count and
    /// ScannedCount. Paginated, because Count and ScannedCount are per page. <paramref name="configure"/>
    /// sets the request's other members (the helper sets <c>TableName</c> and <c>ExclusiveStartKey</c>).
    /// The walk starts at <paramref name="start"/> when given (a <c>_scan_all(ddb, start=...)</c>).
    /// </summary>
    public static async Task<ScanPages> ScanAll(
        IAmazonDynamoDB ddb, string table, Action<ScanRequest>? configure = null, Dictionary<string, AttributeValue>? start = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var items = new List<Dictionary<string, AttributeValue>>();
        var pages = new List<ScanPage>();
        var count = 0;
        var scanned = 0;
        while (true)
        {
            var request = new ScanRequest { TableName = table, ConsistentRead = true };
            configure?.Invoke(request);
            request.ExclusiveStartKey = start;
            var page = await ddb.ScanAsync(request);
            items.AddRange(page.Items ?? []);
            count += page.Count ?? 0;
            scanned += page.ScannedCount ?? 0;
            pages.Add(new ScanPage(page.Count ?? 0, page.ScannedCount ?? 0, page.Items is not null));
            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                return new ScanPages(items, count, scanned, pages);
            }
        }
    }

    /// <summary>
    /// A paginated <c>Select=COUNT</c> Scan's total. ConsistentRead is illegal on a global index, so
    /// it is strongly consistent on the base table only (the Python <c>_count</c>).
    /// </summary>
    public static async Task<int> Count(IAmazonDynamoDB ddb, string table, string? indexName = null, Action<ScanRequest>? configure = null)
    {
        var pages = await ScanAll(ddb, table, request =>
        {
            request.Select = Select.COUNT;
            if (indexName is not null)
            {
                request.IndexName = indexName;
                request.ConsistentRead = null;
            }

            configure?.Invoke(request);
        });
        return pages.Count;
    }

    /// <summary>
    /// Polls <paramref name="probe"/> every <paramref name="intervalSeconds"/> of the check's clock
    /// until <paramref name="done"/> holds, returning the last value. At the deadline it returns the
    /// last value too, unless <paramref name="failure"/> is given: then it raises the message
    /// <paramref name="failure"/> makes of the last value.
    /// </summary>
    public static async Task<T> Poll<T>(
        Func<Task<T>> probe, Func<T, bool> done, double timeoutSeconds, double intervalSeconds = 2.0, Func<T, string>? failure = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(done);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await probe();
            if (done(last))
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds >= timeoutSeconds)
            {
                return failure is null ? last : throw Fail(failure(last));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    /// <summary>The families' <c>_ids</c>: each item's string <paramref name="attribute"/>, sorted.</summary>
    public static List<string> Ids(IEnumerable<Dictionary<string, AttributeValue>>? items, string attribute = "id") =>
        [.. (items ?? []).Select(i => i[attribute].S).Order(StringComparer.Ordinal)];

    /// <summary>A Python tuple's repr: <c>()</c>, <c>('a',)</c>, <c>('a', 'b')</c>.</summary>
    public static string TupleRepr(IEnumerable<string> values)
    {
        var list = values.ToList();
        return "(" + string.Join(", ", list.Select(v => Py.Repr(v))) + (list.Count == 1 ? ",)" : ")");
    }

    /// <summary>
    /// The families' <c>_error</c>: the AWS error code and message <paramref name="call"/> raises.
    /// Raises when the call SUCCEEDS: real AWS rejects it.
    /// </summary>
    public static async Task<(string? Code, string? Message)> Error(Func<Task> call)
    {
        var error = await FidelityContext.CaptureError(call)
            ?? throw Fail("the call succeeded; real AWS rejects it, so there is no error code");
        return (error.Code, error.Message);
    }

    /// <summary>A <c>(code, message)</c> pair's Python repr.</summary>
    public static string ErrorRepr((string? Code, string? Message) error) => $"({Py.Repr(error.Code)}, {Py.Repr(error.Message)})";
}

/// <summary>Every page of a Scan (<see cref="SeededTable.ScanAll"/>): the items and the summed counts.</summary>
public sealed record ScanPages(List<Dictionary<string, AttributeValue>> Items, int Count, int Scanned, List<ScanPage> Pages)
{
    /// <summary>The pages as the Python's <c>res["pages"]</c> repr: <c>[(Count, ScannedCount, has Items), ...]</c>.</summary>
    public string PagesRepr => "[" + string.Join(", ", Pages.Select(p => p.ToString())) + "]";

    /// <summary>The pages as <c>[(Count, ScannedCount), ...]</c>, for checks whose <c>_scan</c> records only the counts.</summary>
    public string CountsRepr => "[" + string.Join(", ", Pages.Select(p => $"({p.Count}, {p.Scanned})")) + "]";
}

/// <summary>One Scan page: its Count, its ScannedCount, and whether it carried an <c>Items</c> key.</summary>
public sealed record ScanPage(int Count, int Scanned, bool HasItems)
{
    public override string ToString() => $"({Count}, {Scanned}, {(HasItems ? "True" : "False")})";
}
