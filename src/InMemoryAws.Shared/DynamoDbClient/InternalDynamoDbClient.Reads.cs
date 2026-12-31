using InMemoryAws.DynamoDb.Expressions;
using InMemoryAws.DynamoDb.Model;

namespace InMemoryAws.DynamoDb;

/// <summary>Query and Scan, of a table or one of its secondary indexes.</summary>
internal sealed partial class InternalDynamoDbClient
{
    /// <summary>A Query or Scan stops once it has read this much, and answers with a LastEvaluatedKey.</summary>
    private const long MaxPageBytes = 1024 * 1024;

    /// <summary>What a Query or Scan asks for, gathered from either.</summary>
    private sealed class ReadPlan
    {
        public required DynamoTable Table { get; init; }

        public DynamoIndex? Index { get; init; }

        public required string Select { get; init; }

        public IReadOnlyList<DocumentPath>? Projection { get; init; }

        public List<string>? AttributesToGet { get; init; }

        public ExpressionCondition? Filter { get; init; }

        public int? Limit { get; init; }

        public bool Consistent { get; init; }

        public string? ReturnConsumedCapacity { get; init; }

        /// <summary>The key schema the read is ordered by: the index's, or the table's.</summary>
        public DynamoKeySchema OrderSchema => Index?.KeySchema ?? Table.KeySchema;
    }

    public QueryResponse Query(QueryRequest request)
    {
        var name = TableName(request.TableName!);
        if ((request.AttributesToGet is not null
             || request.QueryFilter is { Count: > 0 }
             || request.ConditionalOperator is not null
             || (request.KeyConditions is { Count: > 0 } && request.KeyConditionExpression is not null))
            && (request.ProjectionExpression is not null
                || request.FilterExpression is not null
                || request.KeyConditionExpression is not null))
        {
            LegacyConditions.CheckNoMix(
                [
                    ("AttributesToGet", request.AttributesToGet is not null),
                    ("QueryFilter", request.QueryFilter is { Count: > 0 }),
                    ("ConditionalOperator", request.ConditionalOperator is not null),

                    // KeyConditions is replaced only by KeyConditionExpression: it may go with a filter or projection expression.
                    ("KeyConditions", request.KeyConditions is { Count: > 0 } && request.KeyConditionExpression is not null),
                ],
                [
                    ("ProjectionExpression", request.ProjectionExpression is not null),
                    ("FilterExpression", request.FilterExpression is not null),
                    ("KeyConditionExpression", request.KeyConditionExpression is not null),
                ]);
        }

        List<KeyComparison>? preParsed = null;
        if (request.KeyConditionExpression is not null)
        {
            preParsed = KeyCondition.CheckOperandsBeforeUndefined(request.KeyConditionExpression, new ExpressionAttributes(request.ExpressionAttributeNames, request.ExpressionAttributeValues));
        }

        var attributes = ReadAttributes(
            request.ExpressionAttributeNames,
            request.ExpressionAttributeValues,
            request.ProjectionExpression,
            ("KeyConditionExpression", request.KeyConditionExpression),
            ("FilterExpression", request.FilterExpression));

        if (request.FilterExpression is null)
        {
            // A ConditionalOperator with too few QueryFilter conditions is refused before the key condition is looked for.
            LegacyConditions.CheckConditionalOperator(request.ConditionalOperator, "QueryFilter", request.QueryFilter?.Count ?? 0);
        }

        List<KeyComparison> comparisons;
        if (request.KeyConditionExpression is not null)
        {
            comparisons = preParsed ?? KeyCondition.Parse(request.KeyConditionExpression, attributes);
        }
        else if (request.KeyConditions is { Count: > 0 } keyConditions)
        {
            comparisons = KeyCondition.FromLegacy(keyConditions);
        }
        else
        {
            throw DynamoDbErrors.Validation(KeyCondition.Required);
        }

        var filter = ReadFilter("FilterExpression", request.FilterExpression, "QueryFilter", request.QueryFilter, request.ConditionalOperator, attributes);
        var projection = request.ProjectionExpression is null ? null : ExpressionParser.ParseProjection(request.ProjectionExpression, attributes);
        CheckAttributesToGet(request.AttributesToGet);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireSearch("Query", name, request.IndexName, comparisons, request.Select, projection, request.AttributesToGet, filter, request.ReturnConsumedCapacity);
            }

            var plan = Plan("Query", name, request.IndexName, request.Select, projection, request.AttributesToGet, filter, request.Limit, request.ConsistentRead, request.ReturnConsumedCapacity, request.FilterExpression ?? (request.QueryFilter is { Count: > 0 } ? "QueryFilter" : null));
            var keyCondition = KeyCondition.Resolve(comparisons, plan.OrderSchema, plan.Table.DeclaredType);
            CheckFilterHasNoKeys(plan, filter);
            CheckFilterProjected(plan, filter);
            var start = StartKey(plan, request.ExclusiveStartKey, scan: false);
            if (start is not null && !DynamoKeyOrder.Compare(start.Order.Partition, keyCondition.Partition).Equals(0))
            {
                throw DynamoDbErrors.Validation("The provided starting key is outside query boundaries based on provided conditions");
            }

            if (start is not null && !keyCondition.MatchesSort(plan.OrderSchema.Sort is null ? null : start.Order.Sort))
            {
                throw DynamoDbErrors.Validation("The provided starting key does not match the range key predicate");
            }

            var forward = request.ScanIndexForward ?? true;
            var result = ReadQuery(plan, keyCondition, forward, start);
            Record("Query", plan.Table.Arn);
            return new QueryResponse
            {
                Items = result.Items,
                Count = result.Count,
                ScannedCount = result.ScannedCount,
                LastEvaluatedKey = result.LastEvaluatedKey,
                ConsumedCapacity = result.ConsumedCapacity,
            };
        }
    }

    public ScanResponse Scan(ScanRequest request)
    {
        var name = TableName(request.TableName!);
        if (request.Segment is not null && request.TotalSegments is null)
        {
            throw DynamoDbErrors.Validation("The TotalSegments parameter is required but was not present in the request when Segment parameter is present");
        }

        if (request.TotalSegments is not null && request.Segment is null)
        {
            throw DynamoDbErrors.Validation("The Segment parameter is required but was not present in the request when parameter TotalSegments is present");
        }

        if (request.Segment is { } segment && segment >= request.TotalSegments)
        {
            throw DynamoDbErrors.Validation("The Segment parameter is zero-based and must be less than parameter TotalSegments");
        }

        if ((request.AttributesToGet is not null
             || request.ScanFilter is { Count: > 0 }
             || request.ConditionalOperator is not null)
            && (request.ProjectionExpression is not null || request.FilterExpression is not null))
        {
            LegacyConditions.CheckNoMix(
                [
                    ("AttributesToGet", request.AttributesToGet is not null),
                    ("ScanFilter", request.ScanFilter is { Count: > 0 }),
                    ("ConditionalOperator", request.ConditionalOperator is not null),
                ],
                [
                    ("ProjectionExpression", request.ProjectionExpression is not null),
                    ("FilterExpression", request.FilterExpression is not null),
                ]);
        }

        var attributes = request.ExpressionAttributeNames is not null
            || request.ExpressionAttributeValues is not null
            || request.ProjectionExpression is not null
            || request.FilterExpression is not null
            ? ReadAttributes(
                request.ExpressionAttributeNames,
                request.ExpressionAttributeValues,
                request.ProjectionExpression,
                ("FilterExpression", request.FilterExpression))
            : null;
        var filter = ReadFilter("FilterExpression", request.FilterExpression, "ScanFilter", request.ScanFilter, request.ConditionalOperator, attributes);
        var projection = request.ProjectionExpression is null ? null : ExpressionParser.ParseProjection(request.ProjectionExpression, attributes!);
        CheckAttributesToGet(request.AttributesToGet);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireSearch("Scan", name, request.IndexName, [], request.Select, projection, request.AttributesToGet, filter, request.ReturnConsumedCapacity);
            }

            var plan = Plan("Scan", name, request.IndexName, request.Select, projection, request.AttributesToGet, filter, request.Limit, request.ConsistentRead, request.ReturnConsumedCapacity, request.FilterExpression ?? (request.ScanFilter is { Count: > 0 } ? "ScanFilter" : null));
            CheckFilterKeyPathsScalar(plan, filter);
            var start = StartKey(plan, request.ExclusiveStartKey, scan: true);
            if (request.Segment is { } wanted)
            {
                var total = request.TotalSegments!.Value;
                if (start is not null && SegmentOf(start.Table.Partition, total) != wanted)
                {
                    throw DynamoDbErrors.Validation($"The provided starting key is invalid: Invalid ExclusiveStartKey. Please use ExclusiveStartKey with correct Segment. TotalSegments: {total} Segment: {wanted}");
                }
            }

            var result = ReadScan(plan, start, request.Segment, request.TotalSegments);
            Record("Scan", plan.Table.Arn);
            return new ScanResponse
            {
                Items = result.Items,
                Count = result.Count,
                ScannedCount = result.ScannedCount,
                LastEvaluatedKey = result.LastEvaluatedKey,
                ConsumedCapacity = result.ConsumedCapacity,
            };
        }
    }

    /// <summary>The segment of a parallel scan an item falls in, from a stable hash of its partition key.</summary>
    private static int SegmentOf(DynamoValue partition, int totalSegments)
    {
        var text = partition.Type switch
        {
            DynamoType.S => "S" + partition.S,
            DynamoType.N => "N" + partition.N,
            _ => "B" + Convert.ToBase64String(partition.B),
        };
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash = unchecked((hash ^ b) * 16777619u);
        }

        return (int)(hash % (uint)totalSegments);
    }

    private static ExpressionCondition? ReadFilter(
        string expressionMember,
        string? expression,
        string legacyMember,
        Dictionary<string, Model.Condition>? legacy,
        string? conditionalOperator,
        ExpressionAttributes? attributes)
    {
        if (expression is not null)
        {
            return ExpressionParser.ParseCondition(expressionMember, expression, attributes!);
        }

        if (legacy is { Count: > 0 })
        {
            foreach (var condition in legacy.Values)
            {
                if (condition.AttributeValueList is not null)
                {
                    condition.AttributeValueList = condition.AttributeValueList.Select(v => DynamoValueRules.Canonicalize(v, enveloped: false)).ToList();
                }
            }

            return LegacyConditions.FromFilter(legacyMember, legacy, conditionalOperator);
        }

        LegacyConditions.CheckConditionalOperator(conditionalOperator, legacyMember, 0);
        return null;
    }

    /// <param name="action">The operation, <c>Query</c> or <c>Scan</c>, as the table's policy names it.</param>
    private ReadPlan Plan(
        string action,
        string tableName,
        string? indexName,
        string? select,
        IReadOnlyList<DocumentPath>? projection,
        List<string>? attributesToGet,
        ExpressionCondition? filter,
        int? limit,
        bool? consistentRead,
        string? returnConsumedCapacity,
        string? filterMember)
    {
        var table = ActiveTable(tableName);

        // A read of an index acts on the index's ARN, under the table's policy, whether or not the index exists.
        Authorize(table, action, IndexArn(table, indexName));
        DynamoIndex? index = null;
        if (indexName is not null)
        {
            // A vector index is read only by SearchVectors.
            if (table.FindVectorIndex(indexName) is not null)
            {
                throw DynamoDbErrors.Validation($"{action} operation not supported on this index type.");
            }

            // An index still CREATING (being backfilled) can't be read: it is refused as if it didn't exist.
            index = table.FindIndex(indexName);
            if (index is null || index.Status == "CREATING")
            {
                throw DynamoDbErrors.Validation($"The table does not have the specified index: {indexName}");
            }

            if (index.IsGlobal && consistentRead == true)
            {
                throw DynamoDbErrors.Validation("Consistent reads are not supported on global secondary indexes");
            }
        }

        var specific = projection is not null || attributesToGet is not null;
        var chosen = select ?? (specific ? "SPECIFIC_ATTRIBUTES" : index is not null ? "ALL_PROJECTED_ATTRIBUTES" : "ALL_ATTRIBUTES");
        if (specific && chosen != "SPECIFIC_ATTRIBUTES")
        {
            throw DynamoDbErrors.ValidationClause($"Cannot specify the {(projection is not null ? "ProjectionExpression" : "AttributesToGet")} when choosing to get {(chosen == "COUNT" ? "only the Count" : chosen)}");
        }

        if (chosen == "SPECIFIC_ATTRIBUTES" && !specific)
        {
            throw DynamoDbErrors.ValidationClause("Must specify the AttributesToGet or ProjectionExpression when choosing to get SPECIFIC_ATTRIBUTES");
        }

        if (chosen == "ALL_PROJECTED_ATTRIBUTES" && index is null)
        {
            throw DynamoDbErrors.ValidationClause("ALL_PROJECTED_ATTRIBUTES can be used only when Querying using an IndexName");
        }

        if (index is { IsGlobal: true })
        {
            if (chosen == "ALL_ATTRIBUTES" && index.Projection.Type != "ALL")
            {
                throw DynamoDbErrors.InvalidParameter($"Select type ALL_ATTRIBUTES is not supported for global secondary index {index.Name} because its projection type is not ALL");
            }

            var requested = projection?.Select(p => p.AttributeName) ?? attributesToGet ?? Enumerable.Empty<string>();
            var missing = requested.Where(a => !IndexProjects(table, index, a)).Distinct(StringComparer.Ordinal).ToList();
            if (missing.Count > 0)
            {
                throw DynamoDbErrors.InvalidParameter($"Global secondary index {index.Name} does not project [{string.Join(", ", missing)}]");
            }
        }

        _ = filterMember;
        return new ReadPlan
        {
            Table = table,
            Index = index,
            Select = chosen,
            Projection = projection,
            AttributesToGet = attributesToGet,
            Filter = filter,
            Limit = limit,
            Consistent = consistentRead ?? false,
            ReturnConsumedCapacity = returnConsumedCapacity,
        };
    }

    /// <summary>
    /// Whether a local index read fetches each item from the table: "If any of the requested
    /// attributes are not projected into the local secondary index, DynamoDB fetches each of
    /// these attributes from the parent table", which a filter's attributes need as well.
    /// </summary>
    private static bool FetchesFromTable(ReadPlan plan)
    {
        if (plan.Index is not { IsGlobal: false } index || index.Projection.Type == "ALL" || plan.Select == "COUNT" && plan.Filter is null)
        {
            return false;
        }

        var needed = (plan.Projection?.Select(p => p.AttributeName) ?? plan.AttributesToGet ?? Enumerable.Empty<string>())
            .Concat(plan.Filter is null ? [] : FilterAttributes(plan.Filter));
        return plan.Select == "ALL_ATTRIBUTES" || needed.Any(a => !IndexProjects(plan.Table, index, a));
    }

    /// <summary>The top-level attributes a filter reads.</summary>
    private static IEnumerable<string> FilterAttributes(ExpressionCondition condition) =>
        FilterPaths(condition).Select(p => p.AttributeName);

    /// <summary>The document paths a filter reads.</summary>
    private static IEnumerable<DocumentPath> FilterPaths(ExpressionCondition condition)
    {
        IEnumerable<DocumentPath> Operand(Operand operand) => operand switch
        {
            PathOperand path => [path.Path],
            SizeOperand size => [size.Path],
            _ => [],
        };

        return condition switch
        {
            CompareCondition c => Operand(c.Left).Concat(Operand(c.Right)),
            BetweenCondition b => Operand(b.Value).Concat(Operand(b.Low)).Concat(Operand(b.High)),
            InCondition i => Operand(i.Value).Concat(i.Candidates.SelectMany(Operand)),
            ExistsCondition e => [e.Path],
            AttributeTypeCondition t => [t.Path, .. Operand(t.Type)],
            BeginsWithCondition b => Operand(b.Value).Concat(Operand(b.Prefix)),
            ContainsCondition c => Operand(c.Haystack).Concat(Operand(c.Needle)),
            LegacyComparison l => [DocumentPath.Attribute(l.Attribute)],
            _ => condition.Children.SelectMany(FilterPaths),
        };
    }

    /// <summary>A Scan's filter can name a key attribute, but not a path into one: keys are scalars.</summary>
    private static void CheckFilterKeyPathsScalar(ReadPlan plan, ExpressionCondition? filter)
    {
        if (filter is null)
        {
            return;
        }

        var schema = plan.Table.KeySchema;
        foreach (var path in FilterPaths(filter))
        {
            if (!path.IsTopLevel && schema.IsKeyAttribute(path.AttributeName))
            {
                throw DynamoDbErrors.Validation($"Key attributes must be scalars; list random access '[]' and map lookup '.' are not allowed: Key: {path.AttributeName}");
            }
        }
    }

    /// <summary>
    /// A Query of a secondary index can't filter on an attribute the index doesn't project (a
    /// Scan of it can, and the attribute is simply never there).
    /// </summary>
    private static void CheckFilterProjected(ReadPlan plan, ExpressionCondition? filter)
    {
        if (plan.Index is not { } index || filter is null || index.Projection.Type == "ALL")
        {
            return;
        }

        var missing = FilterAttributes(filter).Where(a => !IndexProjects(plan.Table, index, a)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw DynamoDbErrors.InvalidParameter($"Secondary index {index.Name} does not project one or more filter attributes: [{string.Join(", ", missing)}]");
        }
    }

    /// <summary>A Query's filter can't name the key attributes of what it queries.</summary>
    private static void CheckFilterHasNoKeys(ReadPlan plan, ExpressionCondition? filter)
    {
        if (filter is null)
        {
            return;
        }

        var schema = plan.OrderSchema;
        foreach (var attribute in FilterAttributes(filter))
        {
            if (schema.IsKeyAttribute(attribute))
            {
                throw DynamoDbErrors.Validation($"Filter Expression can only contain non-primary key attributes: Primary key attribute: {attribute}");
            }
        }
    }

    /// <summary>One item a read considers: its key in the read's order, its table key, the item, and its cached size.</summary>
    private readonly record struct Candidate(DynamoKey OrderKey, DynamoKey TableKey, Dictionary<string, DynamoValue> Item, long CachedSize);

    /// <summary>Where an ExclusiveStartKey resumes: the read-order key and table key it names.</summary>
    private sealed record ResumePoint(DynamoKey Order, DynamoKey Table);

    private static ResumePoint? StartKey(ReadPlan plan, Dictionary<string, DynamoValue>? start, bool scan)
    {
        if (start is null)
        {
            return null;
        }

        var expected = plan.Table.KeySchema.Attributes.Concat(plan.Index?.KeySchema.Attributes ?? []).Select(a => a.Name).Distinct(StringComparer.Ordinal).ToList();
        if (start.Count != expected.Count || !expected.All(start.ContainsKey))
        {
            throw DynamoDbErrors.Validation("The provided starting key is invalid");
        }

        // An empty key value: a Scan of a table with secondary indexes words it as an index key's.
        var firstIndex = plan.Table.GlobalIndexes.Count > 0 ? plan.Table.GlobalIndexes[0]
            : plan.Table.LocalIndexes.Count > 0 ? plan.Table.LocalIndexes[0]
            : null;
        foreach (var name in expected)
        {
            var value = start[name];
            if ((value.Type == DynamoType.S && value.S.Length == 0) || (value.Type == DynamoType.B && value.B.Length == 0))
            {
                if (scan && firstIndex is not null)
                {
                    throw DynamoDbErrors.Validation($"One or more parameter values are not valid. A value specified for a secondary index key is not supported. The AttributeValue for a key attribute cannot contain an empty {(value.Type == DynamoType.S ? "string" : "binary")} value. IndexName: {firstIndex.Name}, IndexKey: {name}");
                }

                CheckKeyValueNotEmpty(name, value);
            }
        }

        var canonical = DynamoValueRules.CanonicalizeItem(start, enveloped: false);
        var table = plan.Table.KeySchema.KeyOf(canonical);
        var order = plan.Index is null ? table : plan.Index.KeySchema.KeyOf(canonical);
        if (table is null || order is null)
        {
            // A key element of another type than the schema declares is no key of that schema
            // either: the same sentence as a missing or extra attribute, with nothing appended.
            throw DynamoDbErrors.Validation("The provided starting key is invalid");
        }

        return new ResumePoint(order, table);
    }

    private sealed record ReadResult(List<Dictionary<string, DynamoValue>>? Items, int Count, int ScannedCount, Dictionary<string, DynamoValue>? LastEvaluatedKey, ConsumedCapacity? ConsumedCapacity);

    private static ReadResult ReadScan(ReadPlan plan, ResumePoint? start, int? segment, int? totalSegments)
    {
        var state = new ReadAccumulator(plan);
        if (plan.Index is null)
        {
            var table = plan.Table;
            if (table.Keys.Count > 0)
            {
                IEnumerable<DynamoKey> keys;
                if (start is null)
                {
                    keys = table.Keys;
                }
                else if (DynamoKey.Comparer.Compare(start.Table, table.Keys.Max!) >= 0)
                {
                    keys = [];
                }
                else
                {
                    keys = table.Keys.GetViewBetween(start.Table, table.Keys.Max!);
                }

                if (keys is SortedSet<DynamoKey> set)
                {
                    foreach (var k in set)
                    {
                        if (start is not null && k.Equals(start.Table))
                        {
                            continue;
                        }

                        if (segment is { } wanted && SegmentOf(k.Partition, totalSegments!.Value) != wanted)
                        {
                            continue;
                        }

                        table.TryGetWithSize(k, out var item, out var size);
                        if (!state.TryAccept(new Candidate(k, k, item!, size)))
                        {
                            break;
                        }
                    }
                }
            }
        }
        else
        {
            var table = plan.Table;
            var from = start is null ? null : new DynamoIndexEntry(start.Order, start.Table);
            foreach (var entry in plan.Index.Entries)
            {
                if (from is not null && DynamoIndexEntry.Comparer.Compare(entry, from) <= 0)
                {
                    continue;
                }

                if (segment is { } wanted && SegmentOf(entry.TableKey.Partition, totalSegments!.Value) != wanted)
                {
                    continue;
                }

                table.TryGetWithSize(entry.TableKey, out var item, out var size);
                if (!state.TryAccept(new Candidate(entry.IndexKey, entry.TableKey, item!, size)))
                {
                    break;
                }
            }
        }

        return state.Finish();
    }

    private static ReadResult ReadQuery(ReadPlan plan, KeyCondition condition, bool forward, ResumePoint? start)
    {
        var state = new ReadAccumulator(plan);
        var hasSort = plan.OrderSchema.Sort is not null;
        var table = plan.Table;
        var from = start is null ? null : new DynamoIndexEntry(start.Order, start.Table);

        if (plan.Index is null)
        {
            var view = table.Keys.GetViewBetween(DynamoKey.PartitionStart(condition.Partition), DynamoKey.PartitionEnd(condition.Partition));
            if (forward)
            {
                foreach (var k in view)
                {
                    if (from is not null && DynamoKey.Comparer.Compare(k, start!.Table) <= 0)
                    {
                        continue;
                    }

                    if (!condition.MatchesSort(hasSort ? k.Sort : null))
                    {
                        continue;
                    }

                    table.TryGetWithSize(k, out var item, out var size);
                    if (!state.TryAccept(new Candidate(k, k, item!, size)))
                    {
                        break;
                    }
                }
            }
            else
            {
                foreach (var k in view.Reverse())
                {
                    if (from is not null && DynamoKey.Comparer.Compare(k, start!.Table) >= 0)
                    {
                        continue;
                    }

                    if (!condition.MatchesSort(hasSort ? k.Sort : null))
                    {
                        continue;
                    }

                    table.TryGetWithSize(k, out var item, out var size);
                    if (!state.TryAccept(new Candidate(k, k, item!, size)))
                    {
                        break;
                    }
                }
            }
        }
        else
        {
            var view = plan.Index.Entries.GetViewBetween(
                DynamoIndexEntry.Bound(DynamoKey.PartitionStart(condition.Partition)),
                DynamoIndexEntry.Bound(DynamoKey.PartitionEnd(condition.Partition)));
            var entries = forward ? (IEnumerable<DynamoIndexEntry>)view : view.Reverse();
            foreach (var e in entries)
            {
                if (from is not null)
                {
                    var order = DynamoIndexEntry.Comparer.Compare(e, from);
                    if (forward ? order <= 0 : order >= 0)
                    {
                        continue;
                    }
                }

                if (!condition.MatchesSort(hasSort ? e.IndexKey.Sort : null))
                {
                    continue;
                }

                table.TryGetWithSize(e.TableKey, out var item, out var size);
                if (!state.TryAccept(new Candidate(e.IndexKey, e.TableKey, item!, size)))
                {
                    break;
                }
            }
        }

        return state.Finish();
    }

    /// <summary>
    /// Accumulates candidates as DynamoDB does: up to <c>Limit</c> items (before the filter) or 1 MB,
    /// whichever comes first; then filters and projects what it read.
    /// </summary>
    private struct ReadAccumulator
    {
        private readonly ReadPlan _plan;
        private readonly bool _fetches;
        private readonly bool _isCount;
        private readonly List<Dictionary<string, DynamoValue>>? _items;
        private int _count;
        private int _scanned;
        private long _bytes;
        private double _fetchedUnits;
        private Candidate _last;
        private bool _hasLast;
        private bool _stopped;

        public ReadAccumulator(ReadPlan plan)
        {
            _plan = plan;
            _fetches = FetchesFromTable(plan);
            _isCount = plan.Select == "COUNT";
            _items = _isCount ? null : new List<Dictionary<string, DynamoValue>>();
            _count = 0;
            _scanned = 0;
            _bytes = 0;
            _fetchedUnits = 0;
            _last = default;
            _hasLast = false;
            _stopped = false;
        }

        public bool TryAccept(in Candidate candidate)
        {
            if (_plan.Limit is { } limit && _scanned >= limit)
            {
                _stopped = true;
                return false;
            }

            if (_bytes >= MaxPageBytes)
            {
                _stopped = true;
                return false;
            }

            var isTableRead = _plan.Index is null;
            var source = isTableRead || !_plan.Index!.IsGlobal || _plan.Index.Projection.Type == "ALL"
                ? candidate.Item
                : ProjectForIndex(_plan.Table, _plan.Index, candidate.Item);
            var indexView = isTableRead ? source : ProjectForIndex(_plan.Table, _plan.Index!, candidate.Item);
            _scanned++;
            _bytes += isTableRead
                ? _plan.Table.BilledSize(source, candidate.CachedSize)
                : _plan.Table.BilledSize(indexView);
            if (_fetches)
            {
                _fetchedUnits += ReadUnits(_plan.Table.BilledSize(candidate.Item, candidate.CachedSize), _plan.Consistent);
            }

            _last = candidate;
            _hasLast = true;
            if (_plan.Filter is not null && !_plan.Filter.Evaluate(source))
            {
                return true;
            }

            _count++;
            if (_isCount)
            {
                return true;
            }

            _items!.Add(_plan.Projection is not null ? ItemProjection.Apply(source, _plan.Projection)
                : _plan.AttributesToGet is not null ? ItemProjection.Attributes(source, _plan.AttributesToGet)
                : _plan.Select == "ALL_PROJECTED_ATTRIBUTES" ? indexView
                : source);
            return true;
        }

        public readonly ReadResult Finish()
        {
            var stopped = _stopped;
            if (!stopped && _plan.Limit is { } exact && _scanned == exact && _hasLast)
            {
                // DynamoDB stops at the limit without looking ahead, so it answers with the key it stopped at.
                stopped = true;
            }

            if (!stopped && _bytes >= MaxPageBytes && _hasLast)
            {
                // Likewise for the 1 MB budget: the item that crosses it ends the page, even when it is the last one.
                stopped = true;
            }

            Dictionary<string, DynamoValue>? lastEvaluatedKey = null;
            if (stopped && _hasLast)
            {
                lastEvaluatedKey = _plan.Table.KeySchema.ToAttributes(_last.TableKey);
                if (_plan.Index is not null)
                {
                    foreach (var entry in _plan.Index.KeySchema.ToAttributes(_last.OrderKey))
                    {
                        lastEvaluatedKey[entry.Key] = entry.Value;
                    }
                }
            }

            ConsumedCapacity? consumed = null;
            if (_plan.ReturnConsumedCapacity is not (null or "NONE"))
            {
                var units = ReadUnits(_bytes, _plan.Consistent);
                consumed = _plan.Index is null
                    ? Consumed(_plan.ReturnConsumedCapacity, _plan.Table, units, write: false)
                    : Consumed(_plan.ReturnConsumedCapacity, _plan.Table, _fetchedUnits, write: false, new Dictionary<string, double>(StringComparer.Ordinal) { [_plan.Index.Name] = units });
            }

            return new ReadResult(_items, _count, _scanned, lastEvaluatedKey, consumed);
        }
    }
}
