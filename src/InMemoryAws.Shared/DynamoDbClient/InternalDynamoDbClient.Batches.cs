using InMemoryAws.DynamoDb.Expressions;
using InMemoryAws.DynamoDb.Model;

namespace InMemoryAws.DynamoDb;

/// <summary>BatchGetItem, BatchWriteItem, TransactGetItems and TransactWriteItems.</summary>
internal sealed partial class InternalDynamoDbClient
{
    private const int MaxBatchGetKeys = 100;
    private const int MaxBatchWriteRequests = 25;
    private const int MaxTransactItems = 100;
    private static readonly TimeSpan TransactionTokenLifetime = TimeSpan.FromMinutes(10);

    /// <summary>A transaction's items, or the items it reads, can't total more than 4 MB.</summary>
    private const long MaxTransactionPayloadBytes = 4 * 1024 * 1024;

    private const string MultipleOperationsOnOneItem = "Transaction request cannot include multiple operations on one item";

    private const string EnvelopePrefix = "1 validation error detected: ";

    /// <summary>A BatchGetItem response carries at most 16 MB of items; the keys past that come back unprocessed.</summary>
    private const long MaxBatchGetResponseBytes = 16 * 1024 * 1024;

    public BatchGetItemResponse BatchGetItem(BatchGetItemRequest request)
    {
        var requestItems = request.RequestItems!;
        var totalKeys = 0;
        var anyAttributesToGet = false;
        var anyProjection = false;
        foreach (var k in requestItems.Values)
        {
            totalKeys += k.Keys?.Count ?? 0;
            if (k.AttributesToGet is not null) anyAttributesToGet = true;
            if (k.ProjectionExpression is not null) anyProjection = true;
        }

        if (totalKeys > MaxBatchGetKeys)
        {
            throw DynamoDbErrors.Validation("Too many items requested for the BatchGetItem call");
        }

        // A request states its projections the legacy way or the expression way, whichever tables they're for.
        if (anyAttributesToGet && anyProjection)
        {
            LegacyConditions.CheckNoMix([("AttributesToGet", true)], [("ProjectionExpression", true)]);
        }

        // The tables are read in name order, so which keys a response too large to answer at once
        // defers doesn't depend on the order of the request's map.
        var plans = new List<(string RequestName, string Name, KeysAndAttributes Request, IReadOnlyList<DocumentPath>? Projection)>(requestItems.Count);
        if (requestItems.Count == 1)
        {
            foreach (var entry in requestItems)
            {
                plans.Add(PlanBatchGetTable(entry.Key, entry.Value));
            }
        }
        else
        {
            foreach (var entry in requestItems.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                plans.Add(PlanBatchGetTable(entry.Key, entry.Value));
            }
        }

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                foreach (var (_, name, keys, projection) in plans)
                {
                    RequireRead("BatchGetItem", name, keys.Keys ?? [], projection, keys.AttributesToGet, request.ReturnConsumedCapacity);
                }
            }

            var responses = new Dictionary<string, List<Dictionary<string, DynamoValue>>>(plans.Count, StringComparer.Ordinal);
            var unprocessed = new Dictionary<string, KeysAndAttributes>(StringComparer.Ordinal);
            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            List<ConsumedCapacity>? capacity = wantsCapacity ? new List<ConsumedCapacity>(plans.Count) : null;
            var resolved = new List<(DynamoTable Table, string RequestName, KeysAndAttributes Request, IReadOnlyList<DocumentPath>? Projection, List<(DynamoKey Key, Dictionary<string, DynamoValue> Map)> Keys)>(plans.Count);
            for (var p = 0; p < plans.Count; p++)
            {
                var (requestName, name, keys, projection) = plans[p];
                var table = ActiveTable(name);
                var keyList = keys.Keys;
                var tableKeys = new List<(DynamoKey Key, Dictionary<string, DynamoValue> Map)>(keyList?.Count ?? 0);
                if (keyList is not null)
                {
#if NET
                    var seenKeys = keyList.Count > 4 ? new HashSet<DynamoKey>(keyList.Count) : null;
#else
                    var seenKeys = keyList.Count > 4 ? new HashSet<DynamoKey>() : null;
#endif
                    for (var i = 0; i < keyList.Count; i++)
                    {
                        var key = keyList[i];
                        var tableKey = KeyFromKeyMap(table, key, enveloped: false);
                        if (seenKeys is not null)
                        {
                            if (!seenKeys.Add(tableKey))
                            {
                                throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                            }
                        }
                        else
                        {
                            for (var j = 0; j < tableKeys.Count; j++)
                            {
                                if (tableKeys[j].Key.Equals(tableKey))
                                {
                                    throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                                }
                            }
                        }

                        tableKeys.Add((tableKey, key));
                    }
                }

                resolved.Add((table, requestName, keys, projection, tableKeys));
            }

            var bytes = 0L;
            var processed = 0;
            var full = false;
            for (var r = 0; r < resolved.Count; r++)
            {
                var (table, requestName, keys, projection, tableKeys) = resolved[r];
                var found = new List<Dictionary<string, DynamoValue>>(tableKeys.Count);
                List<Dictionary<string, DynamoValue>>? withheld = null;
                var units = 0.0;
                var consistent = keys.ConsistentRead ?? false;
                var hasProjection = projection is not null || keys.AttributesToGet is not null;
                for (var i = 0; i < tableKeys.Count; i++)
                {
                    var (key, map) = tableKeys[i];
                    Dictionary<string, DynamoValue>? item = null;
                    long cachedSize = 0;
                    if (!full)
                    {
                        table.TryGetWithSize(key, out item, out cachedSize);
                    }

                    var projected = item is null ? null : hasProjection ? Project(item, projection, keys.AttributesToGet) : item;
                    var size = projected is null ? 0 : hasProjection ? DynamoValueRules.ItemSize(projected) : cachedSize;
                    if (full || (processed > 0 && bytes + size > MaxBatchGetResponseBytes))
                    {
                        // Past what one response carries: the key is left for the caller to retry.
                        full = true;
                        (withheld ??= []).Add(map);
                        continue;
                    }

                    processed++;
                    bytes += size;
                    if (wantsCapacity)
                    {
                        units += ReadUnits(table.BilledSize(item, cachedSize), consistent);
                    }

                    if (projected is not null)
                    {
                        found.Add(projected);
                    }
                }

                responses[requestName] = found;
                if (withheld is { Count: > 0 })
                {
                    unprocessed[requestName] = new KeysAndAttributes
                    {
                        Keys = withheld,
                        AttributesToGet = keys.AttributesToGet,
                        ConsistentRead = keys.ConsistentRead,
                        ExpressionAttributeNames = keys.ExpressionAttributeNames,
                        ProjectionExpression = keys.ProjectionExpression,
                    };
                }

                if (wantsCapacity && Consumed(request.ReturnConsumedCapacity, table, units, write: false) is { } consumed)
                {
                    capacity!.Add(consumed);
                }

                Record("BatchGetItem", table.Arn);
            }

            return new BatchGetItemResponse
            {
                Responses = responses,
                UnprocessedKeys = unprocessed,
                ConsumedCapacity = capacity is { Count: > 0 } ? capacity : null,
            };
        }
    }

    private (string RequestName, string Name, KeysAndAttributes Request, IReadOnlyList<DocumentPath>? Projection) PlanBatchGetTable(string tableName, KeysAndAttributes keys)
    {
        IReadOnlyList<DocumentPath>? projection = null;
        if (keys.ExpressionAttributeNames is not null || keys.ProjectionExpression is not null)
        {
            var attributes = ReadAttributes(keys.ExpressionAttributeNames, null, keys.ProjectionExpression);
            if (keys.ProjectionExpression is not null)
            {
                projection = ExpressionParser.ParseProjection(keys.ProjectionExpression, attributes);
            }
        }

        CheckAttributesToGet(keys.AttributesToGet);
        if (keys.Keys is { Count: > 0 } keyList)
        {
            // Fast duplicate key check: hash each key map by its attribute count and values to avoid O(N^2) scans.
#if NET
            var seen = keyList.Count > 4 ? new HashSet<Dictionary<string, DynamoValue>>(keyList.Count, AttributeMapComparer.Instance) : null;
#else
            var seen = keyList.Count > 4 ? new HashSet<Dictionary<string, DynamoValue>>(AttributeMapComparer.Instance) : null;
#endif
            for (var i = 0; i < keyList.Count; i++)
            {
                var key = keyList[i];
                CheckKeyValues(key, enveloped: false);
                if (seen is not null)
                {
                    if (!seen.Add(key))
                    {
                        throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                    }
                }
                else
                {
                    for (var j = 0; j < i; j++)
                    {
                        if (SameAttributes(keyList[j], key))
                        {
                            throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                        }
                    }
                }
            }
        }

        return (tableName, TableName(tableName), keys, projection);
    }

    private sealed class AttributeMapComparer : IEqualityComparer<Dictionary<string, DynamoValue>>
    {
        public static readonly AttributeMapComparer Instance = new();

        public bool Equals(Dictionary<string, DynamoValue>? x, Dictionary<string, DynamoValue>? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && SameAttributes(x, y));

        public int GetHashCode(Dictionary<string, DynamoValue> obj)
        {
            var hash = obj.Count;
            foreach (var entry in obj)
            {
                // Order-independent hash across key entries.
                hash ^= unchecked((StringComparer.Ordinal.GetHashCode(entry.Key) * 397) ^ entry.Value.GetHashCode());
            }

            return hash;
        }
    }

    public BatchWriteItemResponse BatchWriteItem(BatchWriteItemRequest request)
    {
        var requestItems = request.RequestItems!;
        var totalRequests = 0;
        foreach (var r in requestItems.Values)
        {
            totalRequests += r.Count;
        }

        if (totalRequests > MaxBatchWriteRequests)
        {
            throw DynamoDbErrors.Validation("Too many items requested for the BatchWriteItem call");
        }

        // A table keyed twice (by its name and by its ARN) is written from one entry only, the
        // last, though both entries count toward the limit above and are validated.
        Dictionary<string, string>? applied = null;
        if (requestItems.Count > 1)
        {
            applied = new Dictionary<string, string>(requestItems.Count, StringComparer.Ordinal);
            foreach (var tableName in requestItems.Keys)
            {
                applied[TableName(tableName)] = tableName;
            }
        }

        var writes = new List<(string Name, Dictionary<string, DynamoValue>? Item, long ItemSize, Dictionary<string, DynamoValue>? Written, Dictionary<string, DynamoValue>? Key)>(totalRequests);
        string? singleTableAsWritten = null;
        string? singleTableNormalized = null;
        foreach (var (tableName, requests) in requestItems)
        {
            var normalized = TableName(tableName);
            if (requestItems.Count == 1)
            {
                singleTableAsWritten = tableName;
                singleTableNormalized = normalized;
            }

            var apply = applied is null || string.Equals(applied[normalized], tableName, StringComparison.Ordinal);
            for (var i = 0; i < requests.Count; i++)
            {
                var write = requests[i];
                if ((write.PutRequest is null) == (write.DeleteRequest is null))
                {
                    throw DynamoDbErrors.Validation("Supplied AttributeValue has more than one datatypes set, must contain exactly one of the supported datatypes");
                }

                // What BatchWriteItem refuses about one request's item it states bare.
                Dictionary<string, DynamoValue>? item = null;
                long itemSize = 0;
                if (write.PutRequest is { Item: { } putItem })
                {
                    (item, itemSize) = PrepareBatchPutItem(putItem);
                }

                if (apply)
                {
                    writes.Add((normalized, item, itemSize, write.PutRequest?.Item, write.DeleteRequest?.Key));
                }
            }
        }

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                foreach (var table in writes.GroupBy(write => write.Name, StringComparer.Ordinal))
                {
                    Require("BatchWriteItem", table.Key, null, new RequestedItems
                    {
                        Items = table.Select(write => write.Item ?? write.Key),
                        ReturnConsumedCapacity = request.ReturnConsumedCapacity,
                    });
                }
            }

            var planned = new List<(DynamoTable Table, DynamoKey Key, Dictionary<string, DynamoValue>? Item, long ItemSize, bool IsRefused)>(writes.Count);
            var unprocessed = new Dictionary<string, List<WriteRequest>>(StringComparer.Ordinal);
            var refusedCount = 0;
            string? firstRefusal = null;
            var singleTable = requestItems.Count == 1 && writes.Count > 0 ? ActiveTable(singleTableNormalized!) : null;
#if NET
            var seenSingleKeys = singleTable is not null && writes.Count > 4 ? new HashSet<DynamoKey>(writes.Count) : null;
            var seenMultiKeys = singleTable is null && writes.Count > 4 ? new HashSet<(DynamoTable, DynamoKey)>(writes.Count) : null;
#else
            var seenSingleKeys = singleTable is not null && writes.Count > 4 ? new HashSet<DynamoKey>() : null;
            var seenMultiKeys = singleTable is null && writes.Count > 4 ? new HashSet<(DynamoTable, DynamoKey)>() : null;
#endif

            for (var i = 0; i < writes.Count; i++)
            {
                var (name, canonical, itemSize, written, key) = writes[i];
                var table = singleTable ?? ActiveTable(name);
                var item = canonical;
                if (item is not null && table.VectorIndexes.Count > 0)
                {
                    item = WithVectorsAsWritten(table, item, written!);
                    itemSize = DynamoValueRules.ItemSize(item);
                }

                DynamoKey tableKey;
                string? refusal = null;
                if (item is not null)
                {
                    refusal = CheckBatchIndexKeys(table, item);
                    tableKey = KeyFromItem(table, item, batch: true);
                    CheckLocalIndexEntrySizes(table, item, itemSize);
                }
                else
                {
                    tableKey = KeyFromKeyMap(table, key!);
                }

                if (seenSingleKeys is not null)
                {
                    if (!seenSingleKeys.Add(tableKey))
                    {
                        throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                    }
                }
                else if (seenMultiKeys is not null)
                {
                    if (!seenMultiKeys.Add((table, tableKey)))
                    {
                        throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                    }
                }
                else
                {
                    for (var j = 0; j < planned.Count; j++)
                    {
                        if (ReferenceEquals(planned[j].Table, table) && planned[j].Key.Equals(tableKey))
                        {
                            throw DynamoDbErrors.Validation("Provided list of item keys contains duplicates");
                        }
                    }
                }

                planned.Add((table, tableKey, item, itemSize, refusal is not null));
                if (refusal is not null)
                {
                    refusedCount++;
                    firstRefusal ??= refusal;
                    var sentAs = applied is null ? singleTableAsWritten! : applied[name];
                    if (!unprocessed.TryGetValue(sentAs, out var returned))
                    {
                        unprocessed[sentAs] = returned = [];
                    }

                    returned.Add(new WriteRequest { PutRequest = new PutRequest { Item = written! } });
                }
            }

            // A Put whose vector its index can't take comes back unprocessed, unless nothing else is left to write.
            if (firstRefusal is not null && refusedCount == planned.Count)
            {
                throw DynamoDbErrors.Validation(firstRefusal);
            }

            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            var wantsMetrics = request.ReturnItemCollectionMetrics == "SIZE";
            Dictionary<DynamoTable, (double Table, Dictionary<string, double>? Indexes)>? units = wantsCapacity ? new() : null;
            Dictionary<DynamoTable, Dictionary<string, double>>? vectorBytes = wantsCapacity ? new() : null;
            Dictionary<string, List<ItemCollectionMetrics>>? metrics = wantsMetrics ? new(StringComparer.Ordinal) : null;

            for (var i = 0; i < planned.Count; i++)
            {
                var (table, key, item, itemSize, isRefused) = planned[i];
                if (isRefused)
                {
                    continue;
                }

                table.TryGetWithSize(key, out var old, out var oldSize);
                var change = item is not null ? table.Put(key, item, itemSize) : table.Delete(key);
                if (item is not null || old is not null)
                {
                    Changed(table, change);
                }

                if (wantsCapacity)
                {
                    var (tableUnits, indexUnits) = units!.TryGetValue(table, out var sum) ? sum : (0.0, null);
                    tableUnits += WriteUnits(Math.Max(table.BilledSize(old, oldSize), item is null ? 0 : table.BilledSize(item, itemSize)));
                    if (IndexWriteUnits(table, old, item) is { Count: > 0 } perIndex)
                    {
                        indexUnits ??= new Dictionary<string, double>(StringComparer.Ordinal);
                        foreach (var (index, cost) in perIndex)
                        {
                            indexUnits[index] = indexUnits.TryGetValue(index, out var running) ? running + cost : cost;
                        }
                    }

                    if (table.VectorIndexes.Count > 0)
                    {
                        AddVectorWriteBytes(vectorBytes!, table, old, item);
                    }

                    units[table] = (tableUnits, indexUnits);
                }

                if (wantsMetrics && CollectionMetrics(request.ReturnItemCollectionMetrics, table, key) is { } metric)
                {
                    AddCollectionMetric(metrics!, table, metric);
                }

                Record("BatchWriteItem", table.Arn);
            }

            List<ConsumedCapacity>? capacity = null;
            if (wantsCapacity && units!.Count > 0)
            {
                capacity = new List<ConsumedCapacity>(units.Count);
                foreach (var u in units)
                {
                    if (Consumed(request.ReturnConsumedCapacity, u.Key, u.Value.Table, write: true, u.Value.Indexes, vectorBytes: vectorBytes!.TryGetValue(u.Key, out var vectors) ? vectors : null) is { } consumed)
                    {
                        if (consumed.TableName is { } tableName)
                        {
                            if (applied is not null && applied.TryGetValue(tableName, out var asWritten))
                            {
                                consumed.TableName = asWritten;
                            }
                            else if (singleTableAsWritten is not null && string.Equals(tableName, singleTableNormalized, StringComparison.Ordinal))
                            {
                                consumed.TableName = singleTableAsWritten;
                            }
                        }

                        capacity.Add(consumed);
                    }
                }
            }

            return new BatchWriteItemResponse
            {
                UnprocessedItems = unprocessed,
                ItemCollectionMetrics = wantsMetrics ? metrics : null,
                ConsumedCapacity = capacity is { Count: > 0 } ? capacity : null,
            };
        }
    }

    private static (Dictionary<string, DynamoValue> Item, long Size) PrepareBatchPutItem(Dictionary<string, DynamoValue> putItem)
    {
        try
        {
            CheckMapKeysNotEmpty(putItem);
            var item = CanonicalItem(putItem, sized: false, reuseIfUnchanged: true);
            var size = DynamoValueRules.ItemSize(item);
            if (size > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.ItemSizeExceeded);
            }

            return (item, size);
        }
        catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException" && refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            throw DynamoDbErrors.Validation(refusal.Message[EnvelopePrefix.Length..]);
        }
    }

    /// <summary>
    /// Adds a write's item collection to the table's metrics: a batch or transaction reports each
    /// collection it wrote once, however many of its items it wrote.
    /// </summary>
    private static void AddCollectionMetric(Dictionary<string, List<ItemCollectionMetrics>> metrics, DynamoTable table, ItemCollectionMetrics metric)
    {
        var list = metrics.TryGetValue(table.Name, out var existing) ? existing : metrics[table.Name] = [];
        var partition = table.KeySchema.Partition.Name;
        if (!list.Any(m => m.ItemCollectionKey![partition].Equals(metric.ItemCollectionKey![partition])))
        {
            list.Add(metric);
        }
    }

    /// <summary>BatchWriteItem refuses a map, at any depth of an item, that holds an attribute with an empty name.</summary>
    private static void CheckMapKeysNotEmpty(Dictionary<string, DynamoValue> map)
    {
        foreach (var entry in map)
        {
            Check(entry.Value);
        }

        static void Check(DynamoValue value)
        {
            if (value.Type == DynamoType.M)
            {
                if (value.M is Dictionary<string, DynamoValue> dict)
                {
                    foreach (var entry in dict)
                    {
                        if (entry.Key.Length == 0)
                        {
                            throw DynamoDbErrors.Validation("Empty attribute name");
                        }
                    }

                    foreach (var entry in dict)
                    {
                        Check(entry.Value);
                    }
                }
                else
                {
                    foreach (var entry in value.M)
                    {
                        if (entry.Key.Length == 0)
                        {
                            throw DynamoDbErrors.Validation("Empty attribute name");
                        }
                    }

                    foreach (var entry in value.M)
                    {
                        Check(entry.Value);
                    }
                }
            }
            else if (value.Type == DynamoType.L)
            {
                var list = value.L;
                for (var i = 0; i < list.Count; i++)
                {
                    Check(list[i]);
                }
            }
        }
    }

    public TransactGetItemsResponse TransactGetItems(TransactGetItemsRequest request)
    {
        var items = request.TransactItems!;
        if (items.Count > MaxTransactItems)
        {
            throw DynamoDbErrors.ValidationClause($"Value at 'TransactItems' failed to satisfy constraint: Member must have length less than or equal to {MaxTransactItems}");
        }

        // Every element's own members are checked before any table is looked up.
        var plans = new List<(Get Get, string Name, IReadOnlyList<DocumentPath>? Projection)>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var get = items[i].Get!;
            var name = TransactTableName(get.TableName!, i, "get");
            CheckKeyValues(get.Key!, enveloped: false);
            IReadOnlyList<DocumentPath>? projection = null;
            if (get.ProjectionExpression is { } expression)
            {
                var attributes = ReadAttributes(get.ExpressionAttributeNames, null, expression);
                projection = ExpressionParser.ParseProjection(expression, attributes);
            }

            plans.Add((get, name, projection));
        }

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                foreach (var (get, name, projection) in plans)
                {
                    RequireRead("GetItem", name, [get.Key], projection, null, request.ReturnConsumedCapacity, "TransactGetItems");
                }
            }

            var resolved = new List<(DynamoTable Table, DynamoKey Key, IReadOnlyList<DocumentPath>? Projection)>(plans.Count);
            for (var i = 0; i < plans.Count; i++)
            {
                var (get, name, projection) = plans[i];
                var table = ActiveTable(name);
                CheckKeyValuesNotEmpty(table, get.Key!);
                CheckKeyNumbers(get.Key!);
                DynamoKey key;
                try
                {
                    key = KeyFromKeyMap(table, get.Key!, enveloped: false);
                }
                catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
                {
                    throw CancelTransactionAt(i, plans.Count, refusal.Message);
                }

                for (var j = 0; j < resolved.Count; j++)
                {
                    if (ReferenceEquals(resolved[j].Table, table) && resolved[j].Key.Equals(key))
                    {
                        throw DynamoDbErrors.Validation(MultipleOperationsOnOneItem);
                    }
                }

                resolved.Add((table, key, projection));
            }

            var responses = new List<ItemResponse>(resolved.Count);
            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            Dictionary<DynamoTable, double>? units = wantsCapacity ? new() : null;
            var payload = 0L;
            for (var i = 0; i < resolved.Count; i++)
            {
                var (table, key, projection) = resolved[i];
                table.TryGetWithSize(key, out var item, out var cachedSize);
                var projected = item is null ? null : projection is null ? NonEmpty(item) : NonEmpty(Project(item, projection, null));
                payload += projected is null ? 0 : projection is null ? cachedSize : DynamoValueRules.ItemSize(projected);
                responses.Add(new ItemResponse { Item = projected });
                if (wantsCapacity)
                {
                    units![table] = (units.TryGetValue(table, out var running) ? running : 0) + ReadUnits(table.BilledSize(item, cachedSize), consistent: true, transactional: true);
                }
            }

            if (payload > MaxTransactionPayloadBytes)
            {
                throw DynamoDbErrors.Validation("Payload in response is too large.");
            }

            for (var i = 0; i < resolved.Count; i++)
            {
                Record("TransactGetItems", resolved[i].Table.Arn);
            }

            List<ConsumedCapacity>? capacity = null;
            if (wantsCapacity && units!.Count > 0)
            {
                capacity = new List<ConsumedCapacity>(units.Count);
                foreach (var u in units)
                {
                    if (Consumed(request.ReturnConsumedCapacity, u.Key, u.Value, write: false, transactional: true) is { } consumed)
                    {
                        capacity.Add(consumed);
                    }
                }
            }

            return new TransactGetItemsResponse
            {
                Responses = responses,
                ConsumedCapacity = capacity is { Count: > 0 } ? capacity : null,
            };
        }
    }

    /// <summary>One item of a TransactWriteItems request, its own members checked, before its table is looked up.</summary>
    private sealed record TransactAction(
        string Name,
        Dictionary<string, DynamoValue>? Key,
        Dictionary<string, DynamoValue>? Item,
        long ItemSize,
        ExpressionCondition? Condition,
        string? ReturnValuesOnConditionCheckFailure,
        UpdateProgram? Update,
        bool Delete)
    {
        /// <summary>The action a table's resource policy names this element by.</summary>
        public string PolicyAction =>
            Item is not null ? "PutItem" : Update is not null ? "UpdateItem" : Delete ? "DeleteItem" : "ConditionCheckItem";
    }

    /// <summary>One item of a TransactWriteItems request, validated against its table and ready to apply.</summary>
    private sealed class TransactWrite
    {
        public required DynamoTable Table { get; init; }

        public required DynamoKey Key { get; init; }

        public ExpressionCondition? Condition { get; init; }

        public string? ReturnValuesOnConditionCheckFailure { get; init; }

        /// <summary>The item before the transaction.</summary>
        public Dictionary<string, DynamoValue>? Old { get; init; }

        public long OldSize { get; init; }

        /// <summary>The item a Put or Update leaves.</summary>
        public Dictionary<string, DynamoValue>? After { get; init; }

        public long AfterSize { get; init; }

        public bool Delete { get; init; }

        /// <summary>An Update of an absent item that only takes things away, which writes nothing.</summary>
        public bool CreatesNothing { get; init; }

        /// <summary>The refusal an Update met applying itself to the stored item, reported once its condition holds.</summary>
        public string? UpdateFailure { get; init; }

        public bool Check => After is null && !Delete && !CreatesNothing;
    }

    public TransactWriteItemsResponse TransactWriteItems(TransactWriteItemsRequest request)
    {
        var items = request.TransactItems!;
        if (items.Count > MaxTransactItems)
        {
            throw DynamoDbErrors.ValidationClause($"Value at 'TransactItems' failed to satisfy constraint: Member must have length less than or equal to {MaxTransactItems}");
        }

        // Every element's own members are checked, in request order, before any table is looked up,
        // so which defect a malformed transaction is refused for doesn't depend on the tables.
        var actions = new List<TransactAction>(items.Count);
        var payload = 0L;
        for (var i = 0; i < items.Count; i++)
        {
            var action = ParseTransactAction(items[i], i);
            payload += action.ItemSize;
            actions.Add(action);
        }

        if (payload > MaxTransactionPayloadBytes)
        {
            throw DynamoDbErrors.Validation($"Transaction payload size cannot exceed 4MB. Payload Size: {payload.ToString(CultureInfo.InvariantCulture)}");
        }

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                foreach (var action in actions)
                {
                    RequireWrite(action.PolicyAction, action.Name, action.Item ?? action.Key, action.Condition, action.Update, action.ReturnValuesOnConditionCheckFailure, request.ReturnConsumedCapacity, "TransactWriteItems");
                }
            }

            var now = request.ClientRequestToken is not null ? _cloud.TimeProvider.GetUtcNow() : default;
            string? fingerprint = null;
            if (request.ClientRequestToken is { } token)
            {
                if (Store.TransactionTokens.Count > 0 && now >= Store.EarliestTransactionTokenExpiry)
                {
                    List<string>? expiredKeys = null;
                    var earliest = DateTimeOffset.MaxValue;
                    foreach (var entry in Store.TransactionTokens)
                    {
                        if (entry.Value.ExpiresAt <= now)
                        {
                            (expiredKeys ??= []).Add(entry.Key);
                        }
                        else if (entry.Value.ExpiresAt < earliest)
                        {
                            earliest = entry.Value.ExpiresAt;
                        }
                    }

                    if (expiredKeys is not null)
                    {
                        for (var i = 0; i < expiredKeys.Count; i++)
                        {
                            Store.TransactionTokens.Remove(expiredKeys[i]);
                        }
                    }

                    Store.EarliestTransactionTokenExpiry = earliest;
                }

                // The options that choose what the response reports are part of the request a token stands for.
                fingerprint = ComputeTransactWriteFingerprint(request);
                if (Store.TransactionTokens.TryGetValue(token, out var remembered))
                {
                    if (!string.Equals(remembered.RequestFingerprint, fingerprint, StringComparison.Ordinal))
                    {
                        throw new DynamoDbException("IdempotentParameterMismatchException", "Specified idempotent token was used with different request parameters within the idempotency window");
                    }

                    // The same request again: it already happened, so it writes nothing, and is billed
                    // as the transactional read of the items it addresses.
                    return new TransactWriteItemsResponse { ConsumedCapacity = ReplayCapacity(request.ReturnConsumedCapacity, actions) };
                }
            }

            var writes = new List<TransactWrite>(actions.Count);
            for (var i = 0; i < actions.Count; i++)
            {
                writes.Add(PrepareTransactWrite(actions[i], i, actions.Count, writes));
            }

            // Every condition is read against the items as they stood before the transaction; one
            // that fails cancels the whole transaction.
            List<CancellationReason>? reasons = null;
            for (var i = 0; i < writes.Count; i++)
            {
                var write = writes[i];
                var holds = write.Condition is null || EvaluateConditionInElement(write.Condition, write.Old);
                if (!holds || write.UpdateFailure is not null)
                {
                    if (reasons is null)
                    {
                        reasons = new List<CancellationReason>(writes.Count);
                        for (var j = 0; j < i; j++)
                        {
                            reasons.Add(CancellationReason.None);
                        }
                    }

                    reasons.Add(!holds
                        ? new CancellationReason("ConditionalCheckFailed", DynamoDbConditionalCheckFailedException.DefaultMessage, write.ReturnValuesOnConditionCheckFailure == "ALL_OLD" ? write.Old : null)
                        : new CancellationReason("ValidationError", write.UpdateFailure));
                }
                else if (reasons is not null)
                {
                    reasons.Add(CancellationReason.None);
                }
            }

            if (reasons is not null)
            {
                throw new DynamoDbTransactionCanceledException(reasons);
            }

            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            var wantsMetrics = request.ReturnItemCollectionMetrics == "SIZE";
            Dictionary<DynamoTable, (double Table, Dictionary<string, double>? Indexes)>? units = wantsCapacity ? new() : null;
            Dictionary<DynamoTable, Dictionary<string, double>>? vectorBytes = wantsCapacity ? new() : null;
            Dictionary<string, List<ItemCollectionMetrics>>? metrics = wantsMetrics ? new(StringComparer.Ordinal) : null;
            for (var i = 0; i < writes.Count; i++)
            {
                var write = writes[i];
                if (write.Delete)
                {
                    if (write.Old is not null)
                    {
                        Changed(write.Table, write.Table.Delete(write.Key));
                    }
                }
                else if (write.After is { } item)
                {
                    Changed(write.Table, write.Table.Put(write.Key, item, write.AfterSize));
                }

                if (wantsCapacity)
                {
                    var (tableUnits, indexUnits) = units!.TryGetValue(write.Table, out var sum) ? sum : (0.0, null);
                    tableUnits += write.Check
                        ? ReadUnits(write.Table.BilledSize(write.Old, write.OldSize), consistent: true, transactional: true)
                        : WriteUnits(Math.Max(write.Table.BilledSize(write.Old, write.OldSize), write.After is null ? 0 : write.Table.BilledSize(write.After, write.AfterSize)), transactional: true);
                    if (!write.Check)
                    {
                        // Index entries are written once the transaction commits, at the standard rate.
                        if (IndexWriteUnits(write.Table, write.Old, write.Delete ? null : write.After) is { Count: > 0 } perIndex)
                        {
                            indexUnits ??= new Dictionary<string, double>(StringComparer.Ordinal);
                            foreach (var (index, cost) in perIndex)
                            {
                                indexUnits[index] = (indexUnits.TryGetValue(index, out var indexSum) ? indexSum : 0) + cost;
                            }
                        }

                        if (write.Table.VectorIndexes.Count > 0)
                        {
                            AddVectorWriteBytes(vectorBytes!, write.Table, write.Old, write.Delete ? null : write.After);
                        }
                    }

                    units[write.Table] = (tableUnits, indexUnits);
                }

                if (wantsMetrics && !write.Check && CollectionMetrics(request.ReturnItemCollectionMetrics, write.Table, write.Key) is { } metric)
                {
                    AddCollectionMetric(metrics!, write.Table, metric);
                }

                Record("TransactWriteItems", write.Table.Arn);
            }

            if (request.ClientRequestToken is { } requestToken)
            {
                var expiresAt = now + TransactionTokenLifetime;
                Store.TransactionTokens[requestToken] = new DynamoTransactionToken(fingerprint!, expiresAt);
                if (expiresAt < Store.EarliestTransactionTokenExpiry)
                {
                    Store.EarliestTransactionTokenExpiry = expiresAt;
                }
            }

            List<ConsumedCapacity>? capacity = null;
            if (wantsCapacity && units!.Count > 0)
            {
                capacity = new List<ConsumedCapacity>(units.Count);
                foreach (var u in units)
                {
                    if (Consumed(request.ReturnConsumedCapacity, u.Key, u.Value.Table, write: true, u.Value.Indexes, transactional: true, vectorBytes!.TryGetValue(u.Key, out var vectors) ? vectors : null) is { } consumed)
                    {
                        capacity.Add(consumed);
                    }
                }
            }

            return new TransactWriteItemsResponse
            {
                ConsumedCapacity = capacity is { Count: > 0 } ? capacity : null,
                ItemCollectionMetrics = metrics is { Count: > 0 } ? metrics : null,
            };
        }
    }

    private static string ComputeTransactWriteFingerprint(TransactWriteItemsRequest request)
    {
        using var buffer = InMemoryAws.Http.PooledArrayBufferWriter.Rent();
        using (var pooledWriter = InMemoryAws.Http.PooledUtf8JsonWriter.RentRelaxed(buffer.Writer))
        {
            InMemoryAws.Http.Handlers.DynamoDbJsonSerializers.Write_TransactWriteItemsInput(pooledWriter.Writer, request);
            pooledWriter.Writer.Flush();
        }

#if NET
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(buffer.Writer.WrittenSpan, hash);
        return Convert.ToBase64String(hash);
#else
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(buffer.Writer.WrittenSpan.ToArray()));
#endif
    }

    private static bool EvaluateConditionInElement(ExpressionCondition condition, Dictionary<string, DynamoValue>? item)
    {
        try
        {
            return condition.Evaluate(item);
        }
        catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException" && refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            throw DynamoDbErrors.Validation(refusal.Message[EnvelopePrefix.Length..]);
        }
    }

    /// <summary>
    /// The checks of one TransactWriteItems element that need no table: its table name, its
    /// expressions and their placeholders, and the item a Put carries.
    /// </summary>
    private TransactAction ParseTransactAction(TransactWriteItem item, int at)
    {
        var stated = (item.ConditionCheck is null ? 0 : 1) + (item.Put is null ? 0 : 1) + (item.Delete is null ? 0 : 1) + (item.Update is null ? 0 : 1);
        if (stated != 1)
        {
            throw DynamoDbErrors.Validation("TransactItems can only contain one of Check, Put, Update or Delete");
        }

        (string Member, string? TableName, Dictionary<string, string>? Names, Dictionary<string, DynamoValue>? Values, string? ConditionExpression, string? UpdateExpression, string? ReturnOnFailure) element = item switch
        {
            { ConditionCheck: { } c } => ("conditionCheck", c.TableName, c.ExpressionAttributeNames, c.ExpressionAttributeValues, c.ConditionExpression, null, c.ReturnValuesOnConditionCheckFailure),
            { Put: { } p } => ("put", p.TableName, p.ExpressionAttributeNames, p.ExpressionAttributeValues, p.ConditionExpression, null, p.ReturnValuesOnConditionCheckFailure),
            { Delete: { } d } => ("delete", d.TableName, d.ExpressionAttributeNames, d.ExpressionAttributeValues, d.ConditionExpression, null, d.ReturnValuesOnConditionCheckFailure),
            _ => ("update", item.Update!.TableName, item.Update.ExpressionAttributeNames, item.Update.ExpressionAttributeValues, item.Update.ConditionExpression, item.Update.UpdateExpression, item.Update.ReturnValuesOnConditionCheckFailure),
        };
        var (member, tableName, names, values, conditionExpression, updateExpression, returnOnFailure) = element;

        var name = TransactTableName(tableName!, at, member);
        try
        {
            CheckReturnValuesOnConditionCheckFailure(returnOnFailure);

            // A transaction ignores placeholders when its element states no expression to use them in.
            var expressive = conditionExpression is not null || updateExpression is not null;
            ExpressionAttributes? attributes = null;
            if (expressive)
            {
                attributes = Attributes(
                    names,
                    values,
                    ("UpdateExpression", updateExpression),
                    ("ConditionExpression", conditionExpression));
            }

            var update = updateExpression is null ? null : ExpressionParser.ParseUpdate(updateExpression, attributes!);
            var condition = conditionExpression is null ? null : ExpressionParser.ParseCondition("ConditionExpression", conditionExpression, attributes!);
            if (item.Put is { } p)
            {
                var canonical = CanonicalItem(p.Item!, sized: false, reuseIfUnchanged: true);
                var size = DynamoValueRules.ItemSize(canonical);
                if (size > DynamoValueRules.MaxItemBytes)
                {
                    throw DynamoDbErrors.Validation(DynamoValueRules.ItemSizeExceeded);
                }

                return new TransactAction(name, null, canonical, size, condition, returnOnFailure, null, false);
            }

            return item switch
            {
                { ConditionCheck: { } c } => new TransactAction(name, c.Key, null, 0, condition, returnOnFailure, null, false),
                { Delete: { } d } => new TransactAction(name, d.Key, null, 0, condition, returnOnFailure, null, true),
                _ => new TransactAction(name, item.Update!.Key, null, 0, condition, returnOnFailure, update, false),
            };
        }
        catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException" && refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            throw DynamoDbErrors.Validation(refusal.Message[EnvelopePrefix.Length..]);
        }
    }

    /// <summary>
    /// One action resolved against its table. What the request itself gets wrong (an empty key, an
    /// update past the item size limit) refuses the call; what only the table's schema makes wrong
    /// (a key of the wrong type or size, an index key of the wrong type, an update of a key
    /// attribute) cancels the transaction for this element.
    /// </summary>
    private TransactWrite PrepareTransactWrite(TransactAction action, int at, int count, List<TransactWrite> earlier)
    {
        var table = ActiveTable(action.Name);
        Authorize(table, action.PolicyAction, keyed: action.Item ?? action.Key);
        var hasIndexes = table.GlobalIndexes.Count > 0 || table.LocalIndexes.Count > 0 || table.VectorIndexes.Count > 0;
        DynamoKey key;
        if (action.Item is { } put)
        {
            if (hasIndexes)
            {
                try
                {
                    CheckIndexKeyTypes(table, put, statementOrTransaction: true);
                }
                catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
                {
                    throw CancelTransactionAt(at, count, refusal.Message);
                }

                CheckIndexKeyValues(table, put, update: false);
            }

            CheckKeyValuesNotEmpty(table, put);
            try
            {
                key = KeyFromItem(table, put);
            }
            catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
            {
                throw CancelTransactionAt(at, count, refusal.Message);
            }

            CheckLocalIndexEntrySizes(table, put, action.ItemSize);
        }
        else
        {
            CheckKeyValuesNotEmpty(table, action.Key!);
            CheckKeyNumbers(action.Key!);
            try
            {
                key = KeyFromKeyMap(table, action.Key!, enveloped: false);
            }
            catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
            {
                throw CancelTransactionAt(at, count, refusal.Message);
            }
        }

        table.TryGetWithSize(key, out var old, out var oldSize);
        var after = action.Item;
        var afterSize = action.ItemSize;
        var createsNothing = false;
        string? updateFailure = null;
        if (action.Update is { } update)
        {
            var updateActions = update.Actions;
            for (var i = 0; i < updateActions.Count; i++)
            {
                var attrName = updateActions[i].Path.AttributeName;
                if (table.KeySchema.IsKeyAttribute(attrName))
                {
                    throw CancelTransactionAt(at, count, $"One or more parameter values were invalid: Cannot update attribute {attrName}. This attribute is part of the key");
                }
            }

            // As UpdateItem: the update's own request shape is held to the item limit first, and
            // refuses the whole request. An item that only grows past the limit once the update is
            // applied cancels the transaction instead.
            if (update.RequestShapeBytes() > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.UpdateItemSizeExceeded);
            }

            var updated = old is null ? table.KeySchema.ToAttributes(key) : new Dictionary<string, DynamoValue>(old, StringComparer.Ordinal);
            after = updated;
            try
            {
                update.Apply(updated, itemExists: old is not null, immutableBefore: old);
            }
            catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
            {
                var message = refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal) ? refusal.Message[EnvelopePrefix.Length..] : refusal.Message;
                if (IsStoredItemRefusal(message))
                {
                    // What only the stored item makes wrong (an operand of the wrong type, a path
                    // through a scalar) cancels the transaction with this element's own reason, once
                    // its condition is known to hold.
                    updateFailure = message;
                }
                else
                {
                    throw DynamoDbErrors.Validation(message);
                }
            }
        }

        if (action.Update is { } applied && updateFailure is null)
        {
            var updated = after!;
            if (DynamoValueRules.ExceedsDepth(updated))
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.NestingExceeded);
            }

            afterSize = DynamoValueRules.ItemSize(updated);
            if (afterSize > DynamoValueRules.MaxItemBytes)
            {
                throw CancelTransactionAt(at, count, DynamoValueRules.UpdateItemSizeExceeded);
            }

            if (table.LocalIndexes.Count > 0)
            {
                try
                {
                    CheckLocalIndexEntrySizes(table, updated, afterSize, DynamoValueRules.UpdateItemSizeExceeded);
                }
                catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException" && refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
                {
                    throw DynamoDbErrors.Validation(refusal.Message[EnvelopePrefix.Length..]);
                }
            }

            if (hasIndexes)
            {
                try
                {
                    CheckIndexKeyTypes(table, updated, statementOrTransaction: true);
                }
                catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
                {
                    throw CancelTransactionAt(at, count, refusal.Message);
                }

                CheckIndexKeyValues(table, updated, update: true);
            }

            // As UpdateItem: an update whose every action only takes something away adds no item where there was none.
            if (old is null && applied.Actions.Count > 0)
            {
                createsNothing = true;
                foreach (var attr in updated.Keys)
                {
                    if (!table.KeySchema.IsKeyAttribute(attr))
                    {
                        createsNothing = false;
                        break;
                    }
                }
            }

            if (createsNothing)
            {
                after = null;
                afterSize = 0;
            }
        }
        else if (updateFailure is not null)
        {
            after = null;
            afterSize = 0;
        }

        for (var i = 0; i < earlier.Count; i++)
        {
            if (ReferenceEquals(earlier[i].Table, table) && earlier[i].Key.Equals(key))
            {
                throw DynamoDbErrors.Validation(MultipleOperationsOnOneItem);
            }
        }

        return new TransactWrite
        {
            Table = table,
            Key = key,
            Condition = action.Condition,
            ReturnValuesOnConditionCheckFailure = action.ReturnValuesOnConditionCheckFailure,
            Old = old,
            OldSize = oldSize,
            After = after,
            AfterSize = afterSize,
            Delete = action.Delete,
            CreatesNothing = createsNothing,
            UpdateFailure = updateFailure,
        };
    }

    private static DynamoDbTransactionCanceledException CancelTransactionAt(int at, int count, string rawMessage)
    {
        var message = rawMessage.StartsWith(EnvelopePrefix, StringComparison.Ordinal) ? rawMessage[EnvelopePrefix.Length..] : rawMessage;
        var reasons = new List<CancellationReason>(count);
        for (var i = 0; i < count; i++)
        {
            reasons.Add(i == at ? new CancellationReason("ValidationError", message) : CancellationReason.None);
        }

        return new DynamoDbTransactionCanceledException(reasons);
    }

    /// <summary>Whether an update's refusal comes from the stored item it met rather than from the request.</summary>
    private static bool IsStoredItemRefusal(string message) =>
        message is UpdateProgram.IncorrectOperandType or DocumentPath.InvalidForUpdate or UpdateProgram.MissingOperandAttribute;

    /// <summary>A replayed transaction's capacity: the transactional read of each item it addresses.</summary>
    private List<ConsumedCapacity>? ReplayCapacity(string? returnConsumedCapacity, List<TransactAction> actions)
    {
        var units = new Dictionary<DynamoTable, double>();
        foreach (var action in actions)
        {
            var table = ActiveTable(action.Name);
            var item = table.Get(action.Item is { } put ? KeyFromItem(table, put) : KeyFromKeyMap(table, action.Key!, enveloped: false));
            units[table] = (units.TryGetValue(table, out var running) ? running : 0) + ReadUnits(item is null ? 0 : DynamoValueRules.ItemSize(item), consistent: true, transactional: true);
        }

        var capacity = units.Select(u => Consumed(returnConsumedCapacity, u.Key, u.Value, write: false, transactional: true)).Where(c => c is not null).Select(c => c!).ToList();
        return capacity.Count > 0 ? capacity : null;
    }

    /// <summary>
    /// The table a transaction element names, checked as the element's member: a table ARN in
    /// another region is refused rather than looked up.
    /// </summary>
    private string TransactTableName(string tableName, int at, string member)
    {
        var path = $"transactItems.{(at + 1).ToString(CultureInfo.InvariantCulture)}.member.{member}.tableName";
        if (Arn.TryParse(tableName, out var arn)
            && string.Equals(arn.Service, "dynamodb", StringComparison.Ordinal)
            && !string.Equals(arn.Region, Region, StringComparison.Ordinal))
        {
            throw DynamoDbErrors.ValidationClause(AwsValidation.Clause(tableName, path, "Invalid AWS region"));
        }

        var name = TableName(tableName);
        CheckTableName(name, path);
        return name;
    }

    /// <summary>Whether two key maps name the same attributes with equal values.</summary>
    private static bool SameAttributes(Dictionary<string, DynamoValue> a, Dictionary<string, DynamoValue> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var entry in a)
        {
            if (!b.TryGetValue(entry.Key, out var other) || !entry.Value.Equals(other))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Refuses a key whose key attribute holds an empty string or binary, before the key is matched to the schema.</summary>
    private static void CheckKeyValuesNotEmpty(DynamoTable table, Dictionary<string, DynamoValue> map)
    {
        var hash = table.KeySchema.Hash;
        for (var i = 0; i < hash.Count; i++)
        {
            if (map.TryGetValue(hash[i].Name, out var value))
            {
                CheckKeyValueNotEmpty(hash[i].Name, value);
            }
        }

        var range = table.KeySchema.Range;
        for (var i = 0; i < range.Count; i++)
        {
            if (map.TryGetValue(range[i].Name, out var value))
            {
                CheckKeyValueNotEmpty(range[i].Name, value);
            }
        }
    }

    /// <summary>
    /// Runs a check of one element of a transaction or batch: DynamoDB states what it refuses about
    /// an element's own members bare, outside the validation envelope.
    /// </summary>
    private static T InElement<T>(Func<T> check)
    {
        try
        {
            return check();
        }
        catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException" && refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            throw DynamoDbErrors.Validation(refusal.Message[EnvelopePrefix.Length..]);
        }
    }

    private static void InElement(Action check) => InElement(() =>
    {
        check();
        return true;
    });

    /// <summary>
    /// Runs a check the element at <paramref name="at"/> is held to against its table's schema: a
    /// refusal cancels the transaction, with a <c>ValidationError</c> reason for that element.
    /// </summary>
    private static T CancelledBy<T>(int at, int count, Func<T> check)
    {
        try
        {
            return check();
        }
        catch (DynamoDbException refusal) when (refusal.ErrorCode == "ValidationException")
        {
            var message = refusal.Message.StartsWith(EnvelopePrefix, StringComparison.Ordinal) ? refusal.Message[EnvelopePrefix.Length..] : refusal.Message;
            throw new DynamoDbTransactionCanceledException(Enumerable.Range(0, count)
                .Select(i => i == at ? new CancellationReason("ValidationError", message) : CancellationReason.None)
                .ToList());
        }
    }

    private static void CancelledBy(int at, int count, Action check) => CancelledBy(at, count, () =>
    {
        check();
        return true;
    });
}
