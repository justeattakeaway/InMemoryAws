using InMemoryAws.DynamoDb.Expressions;
using InMemoryAws.DynamoDb.Model;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// Vector indexes and <c>SearchVectors</c>: defining an index (CreateTable, UpdateTable), the
/// checks every write's vector attributes pass, what a write costs each index, and the search.
/// </summary>
internal sealed partial class InternalDynamoDbClient
{
    private const int MaxVectorIndexes = 5;

    /// <summary>The attributes a vector index's INCLUDE projection may hold, the vector attribute among them.</summary>
    private const int MaxVectorProjectedAttributes = 20;

    /// <summary>The <c>INLINE_FILTER</c> attributes a vector index's search schema may name.</summary>
    private const int MaxInlineFilters = 18;

    private const int MaxTopK = 100;

    /// <summary>The smallest number of bytes a vector write or search is metered at.</summary>
    private const double MinVectorRequestBytes = 1024;

    private const string VectorIndexesNeedOnDemand = "Vector indexes are only supported for PAY_PER_REQUEST tables";

    private const string OneIndexAtATime = "Subscriber limit exceeded: Only 1 online index can be created or deleted simultaneously per table";

    /// <summary>
    /// A vector index as a CreateTable <c>VectorIndexes</c> element or an UpdateTable
    /// <c>Create</c> action defines it, checked against the attribute definitions its search
    /// schema resolves against.
    /// </summary>
    private static DynamoVectorIndex ParseVectorIndex(
        string tableArn,
        string? indexName,
        string? vectorAttribute,
        long? dimensions,
        string? distanceFunction,
        Model.Projection? projection,
        List<SearchSchemaElement>? searchSchema,
        IReadOnlyList<DynamoKeyAttribute> definitions)
    {
        if (dimensions is not (>= 1 and <= DynamoVectorIndex.MaxDimensions))
        {
            throw DynamoDbErrors.InvalidParameter($"Number of dimensions must be between 1 and {DynamoVectorIndex.MaxDimensions.ToString(CultureInfo.InvariantCulture)} inclusive.");
        }

        // An INCLUDE projection's limit of 20 counts the vector attribute too, so 20 names are one too many.
        if (projection is { ProjectionType: "INCLUDE", NonKeyAttributes: { } nonKey } && nonKey.Count + 1 > MaxVectorProjectedAttributes)
        {
            throw DynamoDbErrors.InvalidParameter(
                $"Number of projected attributes for a vector index exceeds limit of {MaxVectorProjectedAttributes.ToString(CultureInfo.InvariantCulture)}, "
                + $"number of projected attributes:{(nonKey.Count + 1).ToString(CultureInfo.InvariantCulture)}");
        }

        var elements = new List<DynamoSearchSchemaElement>();
        if (searchSchema is not null)
        {
            var hashes = searchSchema.Count(e => e.SearchSchemaElementType == DynamoSearchSchemaElement.Hash);
            if (hashes > 1)
            {
                throw DynamoDbErrors.InvalidParameter($"Value '{hashes.ToString(CultureInfo.InvariantCulture)}' at 'SearchSchema' failed to satisfy constraint: Member must have HASH count less than or equal to 1");
            }

            var inlineFilters = searchSchema.Count(e => e.SearchSchemaElementType == DynamoSearchSchemaElement.InlineFilter);
            if (inlineFilters > MaxInlineFilters)
            {
                throw DynamoDbErrors.InvalidParameter($"Value '{inlineFilters.ToString(CultureInfo.InvariantCulture)}' at 'SearchSchema' failed to satisfy constraint: Member must have INLINE_FILTER count less than or equal to {MaxInlineFilters.ToString(CultureInfo.InvariantCulture)}");
            }

            foreach (var element in searchSchema)
            {
                var definition = definitions.FirstOrDefault(d => string.Equals(d.Name, element.AttributeName, StringComparison.Ordinal))
                    ?? throw DynamoDbErrors.InvalidParameter("One element in SearchSchema is not defined in attribute definitions");
                if (elements.Any(e => string.Equals(e.Name, definition.Name, StringComparison.Ordinal)))
                {
                    throw DynamoDbErrors.InvalidParameter($"Duplicate value in attribute name: {definition.Name}");
                }

                elements.Add(new DynamoSearchSchemaElement(definition, element.SearchSchemaElementType!));
            }
        }

        return new DynamoVectorIndex
        {
            Name = indexName!,
            Arn = $"{tableArn}/index/{indexName}",
            VectorAttribute = vectorAttribute!,
            Dimensions = (int)dimensions.Value,
            DistanceFunction = distanceFunction!,
            Projection = ParseProjection(projection),
            SearchSchema = elements,
        };
    }

    /// <summary>
    /// Every vector index on one attribute must use the same dimensions: <paramref name="index"/>
    /// against the table's (or the request's) others.
    /// </summary>
    private static void CheckVectorDimensions(DynamoVectorIndex index, IEnumerable<DynamoVectorIndex> others)
    {
        if (others.Any(o => string.Equals(o.VectorAttribute, index.VectorAttribute, StringComparison.Ordinal) && o.Dimensions != index.Dimensions))
        {
            throw DynamoDbErrors.InvalidParameter($"Conflicting attribute definition for '{index.VectorAttribute}'. All VectorIndexes on the same vector attribute must use the same dimensions.");
        }
    }

    /// <summary>CreateTable's vector indexes, added to <paramref name="table"/>; the attributes their search schemas name are added to <paramref name="used"/>.</summary>
    private static void AddVectorIndexes(DynamoTable table, List<VectorIndex>? vectorIndexes, List<DynamoKeyAttribute> definitions, HashSet<string> indexNames, HashSet<string> used)
    {
        if (vectorIndexes is not { Count: > 0 })
        {
            return;
        }

        if (vectorIndexes.Count > MaxVectorIndexes)
        {
            throw DynamoDbErrors.InvalidParameter($"VectorIndex count exceeds the per-table limit of {MaxVectorIndexes.ToString(CultureInfo.InvariantCulture)}");
        }

        if (table.BillingMode != "PAY_PER_REQUEST")
        {
            throw DynamoDbErrors.InvalidParameter(VectorIndexesNeedOnDemand);
        }

        foreach (var definition in vectorIndexes)
        {
            if (!indexNames.Add(definition.IndexName!))
            {
                throw DynamoDbErrors.InvalidParameter($"Duplicate index name: {definition.IndexName}");
            }

            var index = ParseVectorIndex(
                table.Arn,
                definition.IndexName,
                definition.VectorAttribute?.AttributeName,
                definition.Dimensions,
                definition.DistanceFunction,
                definition.Projection,
                definition.SearchSchema,
                definitions);
            CheckVectorDimensions(index, table.VectorIndexes);
            used.UnionWith(index.SearchSchema.Select(e => e.Name));
            table.VectorIndexes.Add(index);
        }
    }

    /// <summary>At most one index, secondary or vector, is created or deleted by an UpdateTable.</summary>
    private static void CheckVectorIndexUpdates(List<VectorIndexUpdate>? updates, List<GlobalSecondaryIndexUpdate>? indexUpdates)
    {
        var builds = (updates?.Count ?? 0) + (indexUpdates?.Count(u => u.Create is not null || u.Delete is not null) ?? 0);
        if (updates is { Count: > 0 } && builds > 1)
        {
            throw DynamoDbErrors.LimitExceeded(OneIndexAtATime);
        }
    }

    /// <summary>
    /// An index is created or deleted only while no other index, global or vector, is being
    /// created or deleted: the one online index build at a time is shared by both kinds.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="except">The index the update is about, whose own build doesn't count.</param>
    private static void CheckNoIndexInTransition(DynamoTable table, object? except = null)
    {
        if (table.VectorIndexes.Any(v => v != except && v.Status != "ACTIVE")
            || table.GlobalIndexes.Any(i => i != except && i.Status != "ACTIVE"))
        {
            throw DynamoDbErrors.LimitExceeded(OneIndexAtATime);
        }
    }

    /// <summary>
    /// Checks a vector index update against the table as it stands, under the table's
    /// <paramref name="billingMode"/> once this request applies, and returns the change to make
    /// and, for a delete, how the response describes the index it removes.
    /// </summary>
    private (Action Apply, VectorIndexDescription? Deleted) PrepareVectorIndexUpdate(
        DynamoTable table,
        VectorIndexUpdate update,
        List<AttributeDefinition>? definitions,
        string billingMode)
    {
        if (update.Create is { } create)
        {
            if (billingMode != "PAY_PER_REQUEST")
            {
                throw DynamoDbErrors.InvalidParameter(VectorIndexesNeedOnDemand);
            }

            if (table.HasIndexNamed(create.IndexName!))
            {
                throw DynamoDbErrors.Validation("Attempting to create an index which already exists");
            }

            CheckNoIndexInTransition(table);
            if (table.VectorIndexes.Count >= MaxVectorIndexes)
            {
                throw DynamoDbErrors.InvalidParameter($"VectorIndex count exceeds the per-table limit of {MaxVectorIndexes.ToString(CultureInfo.InvariantCulture)}");
            }

            // The search schema resolves against the table's definitions and the request's.
            var known = table.AttributeDefinitions.ToList();
            foreach (var definition in definitions ?? [])
            {
                if (table.DeclaredType(definition.AttributeName!) is null)
                {
                    known.Add(new DynamoKeyAttribute(definition.AttributeName!, ParseScalarType(definition.AttributeType)));
                }
            }

            var index = ParseVectorIndex(table.Arn, create.IndexName, create.VectorAttribute?.AttributeName, create.Dimensions, create.DistanceFunction, create.Projection, create.SearchSchema, known);
            CheckVectorDimensions(index, table.VectorIndexes);
            return (() =>
            {
                foreach (var element in index.SearchSchema)
                {
                    if (table.DeclaredType(element.Name) is null)
                    {
                        table.AttributeDefinitions.Add(element.Attribute);
                    }
                }

                var delay = _cloud.DynamoDbVectorIndexCreationDelay;
                if (delay > TimeSpan.Zero)
                {
                    var now = _cloud.TimeProvider.GetUtcNow();
                    index.Status = "CREATING";
                    index.BackfillingAt = now + TimeSpan.FromTicks(delay.Ticks / 2);
                    index.ActiveAt = now + delay;
                }

                table.VectorIndexes.Add(index);
                table.Backfill(index);
            }, null);
        }

        if (update.Delete is { } delete)
        {
            var index = table.FindVectorIndex(delete.IndexName!)
                ?? throw DynamoDbErrors.ResourceNotFound($"Requested resource not found: Index {delete.IndexName} for table {table.Name}");
            if (index.Allocating)
            {
                throw DynamoDbErrors.ResourceInUse($"Attempt to change a resource which is still in use: Index creation is in resource allocation phase. Retry deletion during backfilling phase or when the index is active. Table: {table.Name} Index: {index.Name}");
            }

            CheckNoIndexInTransition(table, except: index);

            var deleted = DescribeVectorIndex(index);
            deleted.IndexStatus = "DELETING";
            deleted.Backfilling = null;
            return (() =>
            {
                table.VectorIndexes.Remove(index);
                var stillUsed = table.UsedAttributeNames();
                table.AttributeDefinitions.RemoveAll(a => !stillUsed.Contains(a.Name));
            }, deleted);
        }

        return (() => { }, null);
    }

    private static VectorIndexDescription DescribeVectorIndex(DynamoVectorIndex index) => new()
    {
        IndexName = index.Name,
        SearchSchema = index.SearchSchema.Count == 0
            ? null
            : index.SearchSchema.Select(e => new SearchSchemaElement { AttributeName = e.Name, SearchSchemaElementType = e.Type }).ToList(),
        Projection = ProjectionModel(index.Projection),
        VectorAttribute = new VectorAttributeDefinition { AttributeName = index.VectorAttribute },
        Dimensions = index.Dimensions,
        DistanceFunction = index.DistanceFunction,
        IndexStatus = index.Status,
        Backfilling = index.Backfilling ? true : null,
        IndexSizeBytes = index.SizeBytes,
        ItemCount = index.ItemCount,
        IndexArn = index.Arn,
    };

    // Writes

    /// <summary>
    /// The canonical item a write carries, with each vector attribute as the request wrote it:
    /// DynamoDB keeps a vector's numbers as written (<c>1.0</c> reads back <c>1.0</c>, where any
    /// other number reads back <c>1</c>), once they have passed the number rules like any other.
    /// </summary>
    private static Dictionary<string, DynamoValue> WithVectorsAsWritten(DynamoTable table, Dictionary<string, DynamoValue> canonical, Dictionary<string, DynamoValue> written)
    {
        var replaced = false;
        foreach (var index in table.VectorIndexes)
        {
            if (written.TryGetValue(index.VectorAttribute, out var value) && value.Type == DynamoType.L && canonical.ContainsKey(index.VectorAttribute))
            {
                canonical[index.VectorAttribute] = value;
                replaced = true;
            }
        }

        if (replaced)
        {
            DynamoValueRules.CheckItemLimits(canonical);
        }

        return canonical;
    }

    /// <summary>
    /// Why some vector index can't take an item's vector attribute: not a list, a list of another
    /// length than the index's dimensions, or holding something other than a 32-bit float; null when
    /// they all can. A search attribute of another type than its index declares is refused at once.
    /// UpdateItem passes its <paramref name="program"/>: DynamoDB says what is wrong with a vector
    /// the request sent whole, but only that one the update computed violates the schema.
    /// </summary>
    private static string? VectorRefusal(DynamoTable table, Dictionary<string, DynamoValue> item, bool statementOrTransaction, UpdateProgram? program = null)
    {
        foreach (var index in table.VectorIndexes)
        {
            if (index.Refusal(item, statementOrTransaction) is { } refusal)
            {
                return program is null || program.SetsToSentValue(index.VectorAttribute) ? refusal : "Schema violation";
            }

            foreach (var element in index.SearchSchema)
            {
                if (!table.KeySchema.IsKeyAttribute(element.Name) && item.TryGetValue(element.Name, out var value) && value.Type != element.Attribute.Type)
                {
                    throw DynamoDbErrors.InvalidParameter($"Type mismatch for Index Key {element.Name} Expected: {element.Attribute.Type} Actual: {value.Type} IndexName: {index.Name}");
                }
            }
        }

        return null;
    }

    /// <summary>
    /// What an item write costs each vector index whose entry it changes: the index's
    /// <c>VectorWriteRequestBytes</c>, at least <see cref="MinVectorRequestBytes"/>. An index whose
    /// entry (vector and projected attributes) the write leaves as it was costs nothing. Null when
    /// no index is charged.
    /// </summary>
    private static Dictionary<string, double>? VectorWriteBytes(DynamoTable table, IReadOnlyDictionary<string, DynamoValue>? before, IReadOnlyDictionary<string, DynamoValue>? after)
    {
        Dictionary<string, double>? charged = null;
        foreach (var index in table.VectorIndexes)
        {
            var oldEntry = before is not null && index.HoldsVector(before) ? index.Entry(table.KeySchema, before) : null;
            var newEntry = after is not null && index.HoldsVector(after) ? index.Entry(table.KeySchema, after) : null;
            if (oldEntry is null && newEntry is null)
            {
                continue;
            }

            if (oldEntry is not null && newEntry is not null && SameEntry(oldEntry, newEntry))
            {
                continue;
            }

            var bytes = table.BilledSize(newEntry ?? oldEntry);
            (charged ??= new Dictionary<string, double>(StringComparer.Ordinal))[index.Name] = Math.Max(MinVectorRequestBytes, bytes);
        }

        return charged;
    }

    /// <summary>Adds what an item write costs each vector index to a running per-table, per-index total.</summary>
    private static void AddVectorWriteBytes(
        Dictionary<DynamoTable, Dictionary<string, double>> totals,
        DynamoTable table,
        IReadOnlyDictionary<string, DynamoValue>? before,
        IReadOnlyDictionary<string, DynamoValue>? after)
    {
        if (VectorWriteBytes(table, before, after) is not { } charged)
        {
            return;
        }

        if (!totals.TryGetValue(table, out var sums))
        {
            totals[table] = sums = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        foreach (var (index, bytes) in charged)
        {
            sums[index] = (sums.TryGetValue(index, out var sum) ? sum : 0) + bytes;
        }
    }

    // SearchVectors

    public SearchVectorsResponse SearchVectors(SearchVectorsRequest request)
    {
        var name = TableName(request.TableName!);
        if (request.TopK is > MaxTopK)
        {
            throw DynamoDbErrors.Validation($"Provided TopK value '{request.TopK.Value.ToString(CultureInfo.InvariantCulture)}' is out of valid range. The value must be between 1 and {MaxTopK.ToString(CultureInfo.InvariantCulture)} inclusive");
        }

        var attributes = ReadAttributes(
            request.ExpressionAttributeNames,
            request.ExpressionAttributeValues,
            request.ProjectionExpression,
            ("SearchConditionExpression", request.SearchConditionExpression));
        var projection = request.ProjectionExpression is null ? null : ExpressionParser.ParseProjection(request.ProjectionExpression, attributes);
        var condition = request.SearchConditionExpression is null
            ? null
            : ExpressionParser.ParseCondition("SearchConditionExpression", request.SearchConditionExpression, attributes);
        var query = SearchVector(request.SearchVector!);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireSearch("SearchVectors", name, request.IndexName, [], null, projection, null, condition, request.ReturnConsumedCapacity);
            }

            var table = ActiveTable(name);
            Authorize(table, "SearchVectors", IndexArn(table, request.IndexName));

            // An index still being built can't be searched: it is answered as no index at all.
            var index = table.FindVectorIndex(request.IndexName!) is { Status: "ACTIVE" } found
                ? found
                : throw DynamoDbErrors.Validation($"The table does not have the specified index: {request.IndexName}");
            if (query.Length != index.Dimensions)
            {
                throw DynamoDbErrors.Validation($"Input search vector dimension {query.Length.ToString(CultureInfo.InvariantCulture)} does not match vector index dimension {index.Dimensions.ToString(CultureInfo.InvariantCulture)}");
            }

            CheckSearchCondition(index, condition);

            var lowerIsCloser = index.LowerIsCloser;
            var scored = new List<(DynamoKey Key, Dictionary<string, DynamoValue> Item, float[] Vector, float Score)>();
            foreach (var (key, vector) in index.ReadVectors())
            {
                var item = table.Get(key)!;
                if (condition is null || condition.Evaluate(item))
                {
                    scored.Add((key, item, vector, index.Score(query, vector)));
                }
            }

            var nearest = scored
                .OrderBy(s => lowerIsCloser ? s.Score : -s.Score)
                .ThenBy(s => s.Key, DynamoKey.Comparer)
                .Take(request.TopK ?? MaxTopK)
                .ToList();

            var results = new List<SearchResultItem>(nearest.Count);
            var bytes = 4.0 * index.Dimensions;
            foreach (var (_, item, vector, score) in nearest)
            {
                // The index's entry, without the vector unless the projection asks for it. The
                // index keeps the vector as 32-bit floats, so that is the vector it hands back.
                var entry = index.Entry(table.KeySchema, item);
                if (entry.ContainsKey(index.VectorAttribute))
                {
                    entry[index.VectorAttribute] = DynamoValue.FromList([.. vector.Select(f => DynamoValue.FromNumberText(Float32Text(f)))]);
                }

                var returned = projection is null
                    ? entry.Where(e => !string.Equals(e.Key, index.VectorAttribute, StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal)
                    : ItemProjection.Apply(entry, projection);
                bytes += table.BilledSize(returned);
                results.Add(new SearchResultItem { Item = returned, Score = score });
            }

            Record("SearchVectors", table.Arn);
            return new SearchVectorsResponse
            {
                SearchResults = results,
                ConsumedCapacity = request.ReturnConsumedCapacity is "TOTAL" or "INDEXES"
                    ? new VectorCapacity { VectorSearchRequestBytes = Math.Max(MinVectorRequestBytes, bytes) }
                    : null,
            };
        }
    }

    /// <summary>
    /// A 32-bit float as the index renders it: the shortest text that reads back as the same float,
    /// a whole number with <c>.0</c> (16777217 is held, and answered, as <c>16777216.0</c>).
    /// </summary>
    private static string Float32Text(float value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.IndexOfAny(['.', 'E', 'e']) < 0 ? text + ".0" : text;
    }

    /// <summary>The query vector as 32-bit floats; every element must be a number one can hold.</summary>
    private static float[] SearchVector(List<DynamoValue> values)
    {
        var vector = new float[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i].Type != DynamoType.N || !DynamoVectorIndex.TryFloat(values[i].N, out vector[i]))
            {
                throw DynamoDbErrors.Validation("Search vector contains invalid values. All values in the search vector must be a 32-bit floating-point number attribute");
            }
        }

        return vector;
    }

    /// <summary>One condition of a <c>SearchConditionExpression</c>: an attribute, its operator (null for an existence function) and the values it takes.</summary>
    private readonly record struct SearchCondition(string Attribute, string? Operator, IReadOnlyList<DynamoValue> Values, bool InOrNot);

    /// <summary>
    /// Refuses a search condition the index can't filter by, in DynamoDB's order: conditions of a
    /// shape no index takes, then the <c>HASH</c> attribute's (one top-level equality), then each
    /// condition's attribute and value types against the search schema.
    /// </summary>
    private static void CheckSearchCondition(DynamoVectorIndex index, ExpressionCondition? condition)
    {
        if (condition is null)
        {
            if (index.HashElement is not null)
            {
                throw DynamoDbErrors.Validation("SearchConditionExpression must be provided when SearchSchema has a HASH key");
            }

            return;
        }

        var conditions = new List<SearchCondition>();
        AddSearchConditions(condition, inOrNot: false, conditions);
        if (index.HashElement is { } hash)
        {
            CheckHashCondition(hash.Name, conditions);
        }

        foreach (var search in conditions)
        {
            if (index.SchemaElement(search.Attribute) is not { Attribute.Type: var declared })
            {
                throw DynamoDbErrors.Validation($"SearchConditionExpression must not contain any attributes that is not in SearchSchema. Invalid attribute: {search.Attribute}");
            }

            if (declared != DynamoType.N && search.Operator is ("<" or "<=" or ">" or ">=" or "BETWEEN"))
            {
                throw DynamoDbErrors.Validation($"SearchConditionExpression allows this operator only on Number (N) attributes; operator: {search.Operator}, attribute: {search.Attribute}, attribute type: {declared}");
            }

            foreach (var value in search.Values)
            {
                if (value.Type != declared)
                {
                    throw DynamoDbErrors.Validation($"Type of '{search.Attribute}' attribute in SearchConditionExpression ({value.Type}) does not match type in search schema ({declared})");
                }
            }
        }
    }

    /// <summary>The <c>HASH</c> attribute takes exactly one condition: an equality, joined to the rest by AND.</summary>
    private static void CheckHashCondition(string hash, List<SearchCondition> conditions)
    {
        var onHash = conditions.FindAll(c => string.Equals(c.Attribute, hash, StringComparison.Ordinal));
        if (onHash.Count == 0)
        {
            throw DynamoDbErrors.Validation("SearchConditionExpression must have all HASH attributes in configured SearchSchema");
        }

        if (onHash.Exists(static c => c.InOrNot || c.Operator != "="))
        {
            throw DynamoDbErrors.Validation($"SearchConditionExpression must use = on the HASH attribute, not inside OR or NOT; HASH attribute: {hash}");
        }

        if (onHash.Count > 1)
        {
            throw DynamoDbErrors.Validation("SearchConditionExpression must contain only one condition on the HASH attribute; to search more than one HASH value, make one SearchVectors call for each value");
        }
    }

    /// <summary>Lists an expression's conditions in the order it states them, refusing those a search can't evaluate.</summary>
    private static void AddSearchConditions(ExpressionCondition node, bool inOrNot, List<SearchCondition> conditions)
    {
        switch (node)
        {
            case AndCondition or OrCondition or NotCondition:
                foreach (var inner in node.Children)
                {
                    AddSearchConditions(inner, inOrNot || node is not AndCondition, conditions);
                }

                break;
            case CompareCondition compare:
            {
                if (compare.Left is PathOperand && compare.Right is PathOperand)
                {
                    throw InvalidSearch("Invalid condition in SearchConditionExpression: Multiple attribute names used in one condition");
                }

                var (subject, value) = compare.Right is PathOperand ? (compare.Right, compare.Left) : (compare.Left, compare.Right);
                conditions.Add(new SearchCondition(SearchAttribute(subject), Symbol(compare.Operator), SearchValues([value], string.Empty), inOrNot));
                break;
            }

            case BetweenCondition between:
                conditions.Add(new SearchCondition(
                    SearchAttribute(between.Value),
                    "BETWEEN",
                    SearchValues([between.Low, between.High], "The BETWEEN operator bounds must be expression attribute values (:value), not attribute names"),
                    inOrNot));
                break;
            case InCondition members:
                conditions.Add(new SearchCondition(
                    SearchAttribute(members.Value),
                    "IN",
                    SearchValues(members.Candidates, "The IN operator list must contain only expression attribute values (:value), not attribute names"),
                    inOrNot));
                break;
            case ExistsCondition exists:
                conditions.Add(new SearchCondition(SearchAttribute(new PathOperand(exists.Path)), null, [], inOrNot));
                break;
            case BeginsWithCondition:
                throw FunctionNotAllowed("begins_with");
            case ContainsCondition:
                throw FunctionNotAllowed("contains");
            case AttributeTypeCondition:
                throw FunctionNotAllowed("attribute_type");
            default:
                throw InvalidComparator();
        }

        static string Symbol(CompareOperator op) => op switch
        {
            CompareOperator.Equal => "=",
            CompareOperator.NotEqual => "<>",
            CompareOperator.Less => "<",
            CompareOperator.LessOrEqual => "<=",
            CompareOperator.Greater => ">",
            _ => ">=",
        };
    }

    /// <summary>The top-level attribute a search condition is on.</summary>
    private static string SearchAttribute(Operand operand) => operand switch
    {
        PathOperand { Path.IsTopLevel: true } path => path.Path.AttributeName,
        PathOperand => throw InvalidSearch("SearchConditionExpression cannot have conditions on nested attributes"),
        SizeOperand => throw FunctionNotAllowed("size"),
        _ => throw InvalidComparator(),
    };

    /// <summary>The literal values a search condition takes; an attribute among them is refused as <paramref name="attributeRefusal"/>.</summary>
    private static List<DynamoValue> SearchValues(IReadOnlyList<Operand> operands, string attributeRefusal)
    {
        var values = new List<DynamoValue>(operands.Count);
        foreach (var operand in operands)
        {
            values.Add(operand switch
            {
                ValueOperand value => value.Value,
                SizeOperand => throw FunctionNotAllowed("size"),
                _ => throw InvalidSearch(attributeRefusal),
            });
        }

        return values;
    }

    private static DynamoDbException FunctionNotAllowed(string function) =>
        InvalidSearch($"The function is not allowed in a search condition; function: {function}");

    private static DynamoDbException InvalidComparator() => InvalidSearch("Invalid comparator used in SearchConditionExpression");

    private static DynamoDbException InvalidSearch(string detail) => ExpressionErrors.Invalid("SearchConditionExpression", detail);
}
