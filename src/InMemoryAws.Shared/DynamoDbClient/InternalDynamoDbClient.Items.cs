using InMemoryAws.DynamoDb.Expressions;
using InMemoryAws.DynamoDb.Model;

namespace InMemoryAws.DynamoDb;

/// <summary>Single-item operations: PutItem, GetItem, UpdateItem and DeleteItem.</summary>
internal sealed partial class InternalDynamoDbClient
{
    private const int MaxPartitionKeyBytes = 2048;
    private const int MaxSortKeyBytes = 1024;
    private const long MaxExpressionAttributeValuesBytes = 2 * 1024 * 1024;

    public PutItemResponse PutItem(PutItemRequest request)
    {
        var name = TableName(request.TableName!);
        CheckReturnValuesOnConditionCheckFailure(request.ReturnValuesOnConditionCheckFailure);
        if ((request.Expected is { Count: > 0 } || request.ConditionalOperator is not null) && request.ConditionExpression is not null)
        {
            LegacyConditions.CheckNoMix(
                [("Expected", request.Expected is { Count: > 0 }), ("ConditionalOperator", request.ConditionalOperator is not null)],
                [("ConditionExpression", true)]);
        }

        var attributes = request.ExpressionAttributeNames is not null || request.ExpressionAttributeValues is not null || request.ConditionExpression is not null
            ? Attributes(request.ExpressionAttributeNames, request.ExpressionAttributeValues, ("ConditionExpression", request.ConditionExpression))
            : null;
        if (request.ReturnValues is not (null or "NONE" or "ALL_OLD"))
        {
            throw DynamoDbErrors.ValidationClause("ReturnValues can only be ALL_OLD or NONE");
        }

        // PutItem sizes the item only once it has found the table (BatchWriteItem sizes it first).
        var item = CanonicalItem(request.Item!, sized: false, reuseIfUnchanged: true);
        var condition = WriteCondition(request.ConditionExpression, request.Expected, request.ConditionalOperator, attributes);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireWrite("PutItem", name, item, condition, returnValues: request.ReturnValues, returnConsumedCapacity: request.ReturnConsumedCapacity);
            }

            var table = ActiveTable(name);
            Authorize(table, "PutItem", keyed: item);
            var itemSize = DynamoValueRules.ItemSize(item);
            if (itemSize > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.ItemSizeExceeded);
            }

            if (table.VectorIndexes.Count > 0)
            {
                item = WithVectorsAsWritten(table, item, request.Item!);
                itemSize = DynamoValueRules.ItemSize(item);
            }

            CheckIndexKeys(table, item, update: false);
            var key = KeyFromItem(table, item);
            CheckLocalIndexEntrySizes(table, item, itemSize);
            table.TryGetWithSize(key, out var old, out var oldSize);
            CheckCondition(condition, old, request.ReturnValuesOnConditionCheckFailure);
            var change = table.Put(key, item, itemSize);
            Changed(table, change);
            Record("PutItem", table.Arn);
            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            return new PutItemResponse
            {
                Attributes = request.ReturnValues == "ALL_OLD" ? old : null,
                ConsumedCapacity = wantsCapacity
                    ? Consumed(
                        request.ReturnConsumedCapacity,
                        table,
                        WriteUnits(Math.Max(table.BilledSize(old, oldSize), table.BilledSize(item, itemSize))),
                        write: true,
                        IndexWriteUnits(table, old, item),
                        vectorBytes: VectorWriteBytes(table, old, item))
                    : null,
                ItemCollectionMetrics = CollectionMetrics(request.ReturnItemCollectionMetrics, table, key),
            };
        }
    }

    public GetItemResponse GetItem(GetItemRequest request)
    {
        var name = TableName(request.TableName!);
        if (request.AttributesToGet is not null && request.ProjectionExpression is not null)
        {
            LegacyConditions.CheckNoMix([("AttributesToGet", true)], [("ProjectionExpression", true)]);
        }

        IReadOnlyList<DocumentPath>? projection = null;
        if (request.ExpressionAttributeNames is not null || request.ProjectionExpression is not null)
        {
            var attributes = ReadAttributes(request.ExpressionAttributeNames, null, request.ProjectionExpression);
            if (request.ProjectionExpression is not null)
            {
                projection = ExpressionParser.ParseProjection(request.ProjectionExpression, attributes);
            }
        }

        CheckAttributesToGet(request.AttributesToGet);

        CheckKeyValues(request.Key!, enveloped: false);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireRead("GetItem", name, [request.Key], projection, request.AttributesToGet, request.ReturnConsumedCapacity);
            }

            var table = ActiveTable(name);
            Authorize(table, "GetItem", keyed: request.Key);
            var key = KeyFromKeyMap(table, request.Key!, enveloped: false);
            table.TryGetWithSize(key, out var item, out var itemSize);
            var consistent = request.ConsistentRead ?? false;
            Record("GetItem", table.Arn);
            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            return new GetItemResponse
            {
                Item = item is null ? null : Project(item, projection, request.AttributesToGet),
                ConsumedCapacity = wantsCapacity
                    ? Consumed(request.ReturnConsumedCapacity, table, ReadUnits(table.BilledSize(item, itemSize), consistent), write: false)
                    : null,
            };
        }
    }

    public DeleteItemResponse DeleteItem(DeleteItemRequest request)
    {
        var name = TableName(request.TableName!);
        CheckReturnValuesOnConditionCheckFailure(request.ReturnValuesOnConditionCheckFailure);
        if ((request.Expected is { Count: > 0 } || request.ConditionalOperator is not null) && request.ConditionExpression is not null)
        {
            LegacyConditions.CheckNoMix(
                [("Expected", request.Expected is { Count: > 0 }), ("ConditionalOperator", request.ConditionalOperator is not null)],
                [("ConditionExpression", true)]);
        }

        var attributes = request.ExpressionAttributeNames is not null || request.ExpressionAttributeValues is not null || request.ConditionExpression is not null
            ? Attributes(request.ExpressionAttributeNames, request.ExpressionAttributeValues, ("ConditionExpression", request.ConditionExpression))
            : null;
        if (request.ReturnValues is not (null or "NONE" or "ALL_OLD"))
        {
            throw DynamoDbErrors.ValidationClause("ReturnValues can only be ALL_OLD or NONE");
        }

        var condition = WriteCondition(request.ConditionExpression, request.Expected, request.ConditionalOperator, attributes);
        CheckKeyValues(request.Key!, enveloped: true);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireWrite("DeleteItem", name, request.Key, condition, returnValues: request.ReturnValues, returnConsumedCapacity: request.ReturnConsumedCapacity);
            }

            var table = ActiveTable(name);
            Authorize(table, "DeleteItem", keyed: request.Key);
            var key = KeyFromKeyMap(table, request.Key!);
            table.TryGetWithSize(key, out var old, out var oldSize);
            CheckCondition(condition, old, request.ReturnValuesOnConditionCheckFailure);
            if (old is not null)
            {
                Changed(table, table.Delete(key));
            }

            Record("DeleteItem", table.Arn);
            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            return new DeleteItemResponse
            {
                Attributes = request.ReturnValues == "ALL_OLD" ? old : null,
                ConsumedCapacity = wantsCapacity
                    ? Consumed(
                        request.ReturnConsumedCapacity,
                        table,
                        WriteUnits(table.BilledSize(old, oldSize)),
                        write: true,
                        IndexWriteUnits(table, old, null),
                        vectorBytes: VectorWriteBytes(table, old, null))
                    : null,
                ItemCollectionMetrics = CollectionMetrics(request.ReturnItemCollectionMetrics, table, key),
            };
        }
    }

    public UpdateItemResponse UpdateItem(UpdateItemRequest request)
    {
        var name = TableName(request.TableName!);
        CheckReturnValuesOnConditionCheckFailure(request.ReturnValuesOnConditionCheckFailure);
        if ((request.AttributeUpdates is { Count: > 0 } || request.Expected is { Count: > 0 } || request.ConditionalOperator is not null)
            && (request.UpdateExpression is not null || request.ConditionExpression is not null))
        {
            LegacyConditions.CheckNoMix(
                [
                    ("AttributeUpdates", request.AttributeUpdates is { Count: > 0 }),
                    ("Expected", request.Expected is { Count: > 0 }),
                    ("ConditionalOperator", request.ConditionalOperator is not null),
                ],
                [("UpdateExpression", request.UpdateExpression is not null), ("ConditionExpression", request.ConditionExpression is not null)]);
        }

        var attributes = request.ExpressionAttributeNames is not null
            || request.ExpressionAttributeValues is not null
            || request.UpdateExpression is not null
            || request.ConditionExpression is not null
            ? Attributes(
                request.ExpressionAttributeNames,
                request.ExpressionAttributeValues,
                ("UpdateExpression", request.UpdateExpression),
                ("ConditionExpression", request.ConditionExpression))
            : null;

        UpdateProgram? update = null;
        if (request.UpdateExpression is not null)
        {
            update = ExpressionParser.ParseUpdate(request.UpdateExpression, attributes!);
        }
        else if (request.AttributeUpdates is { Count: > 0 } attributeUpdates)
        {
            foreach (var value in attributeUpdates.Values)
            {
                if (value.Value is not null)
                {
                    value.Value = DynamoValueRules.Canonicalize(value.Value);
                }
            }

            update = UpdateProgram.FromAttributeUpdates(attributeUpdates);
        }

        var condition = WriteCondition(request.ConditionExpression, request.Expected, request.ConditionalOperator, attributes);

        lock (Store.Gate)
        {
            if (Access is not null)
            {
                RequireWrite("UpdateItem", name, request.Key, condition, update, request.ReturnValues, request.ReturnConsumedCapacity);
            }

            var table = ActiveTable(name);
            Authorize(table, "UpdateItem", keyed: request.Key);
            var key = KeyFromKeyMap(table, request.Key!);
            table.TryGetWithSize(key, out var old, out var oldSize);

            // The update's request shape is held to the item limit before the condition is read.
            if (request.UpdateExpression is not null && update!.RequestShapeBytes() > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.UpdateItemSizeExceeded);
            }

            CheckCondition(condition, old, request.ReturnValuesOnConditionCheckFailure);

            var updated = old is null
                ? table.KeySchema.ToAttributes(key)
                : new Dictionary<string, DynamoValue>(old, StringComparer.Ordinal);
            List<DocumentPath>? changed = null;
            if (update is not null)
            {
                var actions = update.Actions;
                for (var i = 0; i < actions.Count; i++)
                {
                    var attrName = actions[i].Path.AttributeName;
                    if (table.KeySchema.IsKeyAttribute(attrName))
                    {
                        throw DynamoDbErrors.InvalidParameter($"Cannot update attribute {attrName}. This attribute is part of the key");
                    }
                }

                changed = update.Apply(updated, itemExists: old is not null, immutableBefore: old);
            }

            CheckIndexKeys(table, updated, update: true, update);
            if (DynamoValueRules.ExceedsDepth(updated))
            {
                throw DynamoDbErrors.ValidationClause(DynamoValueRules.NestingExceeded);
            }

            var updatedSize = DynamoValueRules.ItemSize(updated);
            if (updatedSize > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(DynamoValueRules.UpdateItemSizeExceeded);
            }

            CheckLocalIndexEntrySizes(table, updated, updatedSize, DynamoValueRules.UpdateItemSizeExceeded);

            // An update whose every action only takes something away adds no item where there was none.
            var createsNothing = false;
            if (old is null && update is { Actions.Count: > 0 })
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

            if (!createsNothing)
            {
                var change = table.Put(key, updated, updatedSize);
                Changed(table, change);
            }

            Record("UpdateItem", table.Arn);

            Dictionary<string, DynamoValue>? returned = request.ReturnValues switch
            {
                _ when createsNothing => null,
                "ALL_OLD" => old,
                "ALL_NEW" => updated,
                "UPDATED_OLD" => old is null ? null : NonEmpty(ItemProjection.Apply(old, changed ?? [])),
                "UPDATED_NEW" => NonEmpty(ItemProjection.Apply(updated, PresentPaths(updated, changed))),
                _ => null,
            };

            var wantsCapacity = request.ReturnConsumedCapacity is not (null or "NONE");
            return new UpdateItemResponse
            {
                Attributes = returned,
                ConsumedCapacity = wantsCapacity
                    ? Consumed(
                        request.ReturnConsumedCapacity,
                        table,
                        WriteUnits(Math.Max(table.BilledSize(old, oldSize), createsNothing ? 0 : table.BilledSize(updated, updatedSize))),
                        write: true,
                        IndexWriteUnits(table, old, createsNothing ? null : updated),
                        vectorBytes: VectorWriteBytes(table, old, createsNothing ? null : updated))
                    : null,
                ItemCollectionMetrics = createsNothing ? null : CollectionMetrics(request.ReturnItemCollectionMetrics, table, key),
            };
        }
    }

    private static List<DocumentPath> PresentPaths(Dictionary<string, DynamoValue> updated, List<DocumentPath>? changed)
    {
        if (changed is null || changed.Count == 0)
        {
            return [];
        }

        var present = new List<DocumentPath>(changed.Count);
        for (var i = 0; i < changed.Count; i++)
        {
            if (changed[i].Get(updated) is not null)
            {
                present.Add(changed[i]);
            }
        }

        return present;
    }

    private static Dictionary<string, DynamoValue>? NonEmpty(Dictionary<string, DynamoValue> item) => item.Count == 0 ? null : item;

    // Shared by the item, batch and transaction operations.

    private static void CheckReturnValuesOnConditionCheckFailure(string? value)
    {
        if (value is not (null or "NONE" or "ALL_OLD"))
        {
            throw DynamoDbErrors.Validation("ReturnValuesOnConditionCheckFailure can only be ALL_OLD or NONE");
        }
    }

    private static void CheckAttributesToGet(List<string>? attributesToGet)
    {
        if (attributesToGet is null)
        {
            return;
        }

        var duplicate = attributesToGet.GroupBy(a => a, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw DynamoDbErrors.InvalidParameter($"Duplicate value in attribute name: {duplicate.Key}");
        }
    }

    /// <summary>
    /// The request's expression attributes, checked against its expressions before any is read,
    /// with every value canonicalized.
    /// </summary>
    private static ExpressionAttributes Attributes(
        Dictionary<string, string>? names,
        Dictionary<string, DynamoValue>? values,
        params (string Member, string? Expression)[] expressions)
    {
        var attributes = new ExpressionAttributes(names, values);
        try
        {
            attributes.CheckAllReferenced(expressions);
        }
        catch (DynamoDbException unused) when (values is not null && unused.Message.Contains("unused in expressions", StringComparison.Ordinal))
        {
            // A value nested too deeply is refused ahead of a placeholder the request doesn't use.
            if (values.Values.Any(v => v.Depth() > DynamoValueRules.MaxDepth))
            {
                throw DynamoDbErrors.ValidationClause(DynamoValueRules.NestingExceeded);
            }

            throw;
        }

        if (values is not null)
        {
            var totalBytes = 0L;
            var updating = false;
            var enveloped = false;
            for (var i = 0; i < expressions.Length; i++)
            {
                if (expressions[i].Expression is not null)
                {
                    if (expressions[i].Member == "UpdateExpression")
                    {
                        updating = true;
                    }

                    if (ExpressionErrors.IsEnveloped(expressions[i].Member))
                    {
                        enveloped = true;
                    }
                }
            }

            foreach (var entry in values)
            {
                totalBytes += entry.Value.Size();
            }

            if (totalBytes > MaxExpressionAttributeValuesBytes)
            {
                throw DynamoDbErrors.ValidationClause("ExpressionAttributeValues exceeds max size");
            }

            List<(string Key, DynamoValue Value)>? updates = null;
            foreach (var entry in values)
            {
                var value = entry.Value;
                if (value.Depth() > DynamoValueRules.MaxDepth)
                {
                    throw DynamoDbErrors.ValidationClause(DynamoValueRules.NestingExceeded);
                }

                if (!updating && value.Size() > DynamoValueRules.MaxItemBytes)
                {
                    // A value no item can hold: an update words it as the item it would grow.
                    throw DynamoDbErrors.Validation(updating
                        ? DynamoValueRules.UpdateItemSizeExceeded
                        : DynamoValueRules.ItemSizeExceeded);
                }

                var canonical = DynamoValueRules.Canonicalize(value, enveloped);
                if (!ReferenceEquals(canonical, value))
                {
                    (updates ??= []).Add((entry.Key, canonical));
                }
            }

            if (updates is not null)
            {
                for (var i = 0; i < updates.Count; i++)
                {
                    values[updates[i].Key] = updates[i].Value;
                }
            }
        }

        return attributes;
    }

    /// <summary>
    /// A read's expression attributes, checked against its expressions as <see cref="Attributes"/>
    /// checks them, except that a projection DynamoDB refuses is reported ahead of a placeholder
    /// the request doesn't use.
    /// </summary>
    private static ExpressionAttributes ReadAttributes(
        Dictionary<string, string>? names,
        Dictionary<string, DynamoValue>? values,
        string? projectionExpression,
        params (string Member, string? Expression)[] expressions)
    {
        try
        {
            return Attributes(names, values, [.. expressions, ("ProjectionExpression", projectionExpression)]);
        }
        catch (DynamoDbException unused) when (projectionExpression is not null && unused.Message.Contains("unused in expressions", StringComparison.Ordinal))
        {
            ExpressionParser.ParseProjection(projectionExpression, new ExpressionAttributes(names, values));
            throw;
        }
    }

    /// <summary>
    /// An item a write carries, held to DynamoDB's value rules and canonicalized; unless
    /// <paramref name="sized"/> is false, also refused when it is over 400 KB.
    /// </summary>
    private static Dictionary<string, DynamoValue> CanonicalItem(Dictionary<string, DynamoValue> item, bool sized = true, bool reuseIfUnchanged = false)
    {
        if (DynamoValueRules.ExceedsDepth(item))
        {
            throw DynamoDbErrors.ValidationClause(DynamoValueRules.NestingExceeded);
        }

        var canonical = DynamoValueRules.CanonicalizeItem(item, enveloped: true, reuseIfUnchanged: reuseIfUnchanged);
        if (sized)
        {
            CheckItemSize(canonical);
        }

        return canonical;
    }

    /// <summary>Refuses an item over 400 KB.</summary>
    private static void CheckItemSize(Dictionary<string, DynamoValue> item)
    {
        if (DynamoValueRules.ItemSize(item) > DynamoValueRules.MaxItemBytes)
        {
            throw DynamoDbErrors.Validation(DynamoValueRules.ItemSizeExceeded);
        }
    }

    /// <summary>A write's condition: its <c>ConditionExpression</c> or legacy <c>Expected</c>, or none.</summary>
    private static ExpressionCondition? WriteCondition(
        string? conditionExpression,
        Dictionary<string, ExpectedAttributeValue>? expected,
        string? conditionalOperator,
        ExpressionAttributes? attributes)
    {
        if (conditionExpression is not null)
        {
            return ExpressionParser.ParseCondition("ConditionExpression", conditionExpression, attributes!);
        }

        if (expected is { Count: > 0 })
        {
            LegacyConditions.CheckConditionalOperatorValue(conditionalOperator, "Expected");
            var values = expected.Values.SelectMany(e => e.AttributeValueList ?? []).Concat(expected.Values.Where(e => e.Value is not null).Select(e => e.Value!));
            if (values.Any(v => v.Depth() > DynamoValueRules.MaxDepth))
            {
                throw DynamoDbErrors.ValidationClause(DynamoValueRules.NestingExceeded);
            }

            foreach (var entry in expected.Values)
            {
                if (entry.Value is not null)
                {
                    entry.Value = DynamoValueRules.Canonicalize(entry.Value);
                }

                if (entry.AttributeValueList is not null)
                {
                    entry.AttributeValueList = entry.AttributeValueList.Select(v => DynamoValueRules.Canonicalize(v)).ToList();
                }
            }

            return LegacyConditions.FromExpected(expected, conditionalOperator);
        }

        LegacyConditions.CheckConditionalOperator(conditionalOperator, "Expected", 0);
        return null;
    }

    private static void CheckCondition(ExpressionCondition? condition, Dictionary<string, DynamoValue>? item, string? returnValuesOnConditionCheckFailure)
    {
        if (condition is not null && !condition.Evaluate(item))
        {
            throw new DynamoDbConditionalCheckFailedException(returnValuesOnConditionCheckFailure == "ALL_OLD" ? item : null);
        }
    }

    private static Dictionary<string, DynamoValue> Project(
        Dictionary<string, DynamoValue> item,
        IReadOnlyList<DocumentPath>? projection,
        List<string>? attributesToGet) =>
        projection is not null ? ItemProjection.Apply(item, projection)
        : attributesToGet is not null ? ItemProjection.Attributes(item, attributesToGet)
        : item;

    /// <summary>
    /// A key is held to the set rules before it is matched to the table's schema; a read states
    /// what it refuses bare, a write in the validation envelope.
    /// </summary>
    private static void CheckKeyValues(Dictionary<string, DynamoValue> key, bool enveloped)
    {
        foreach (var entry in key)
        {
            DynamoValueRules.CheckSetRules(entry.Value, enveloped);
        }
    }

    /// <summary>
    /// Refuses a key holding a number DynamoDB can't store. A transaction states this for the
    /// whole request rather than cancelling the element, so it is checked ahead of the element's
    /// schema checks.
    /// </summary>
    private static void CheckKeyNumbers(Dictionary<string, DynamoValue> key)
    {
        foreach (var entry in key)
        {
            if (entry.Value.Type == DynamoType.N)
            {
                DynamoValueRules.ParseNumber(entry.Value.N, enveloped: false);
            }
        }
    }

    /// <summary>
    /// The key a <c>Key</c> member names: exactly the table's key attributes, of their declared
    /// types. A read states a number's refusal bare, a write inside the validation envelope.
    /// </summary>
    private static DynamoKey KeyFromKeyMap(DynamoTable table, Dictionary<string, DynamoValue> key, bool enveloped = true)
    {
        // A set's own rules are checked before the key is matched to the schema.
        CheckKeyValues(key, enveloped);

        var schema = table.KeySchema;
        var expected = schema.Sort is null ? 1 : 2;
        if (key.Count != expected
            || !key.TryGetValue(schema.Partition.Name, out var partition)
            || partition.Type != schema.Partition.Type)
        {
            throw DynamoDbErrors.KeySchemaMismatch();
        }

        DynamoValue? sort = null;
        if (schema.Sort is not null && (!key.TryGetValue(schema.Sort.Name, out sort) || sort.Type != schema.Sort.Type))
        {
            throw DynamoDbErrors.KeySchemaMismatch();
        }

        return new DynamoKey(KeyValue(schema.Partition.Name, partition, MaxPartitionKeyBytes, enveloped), sort is null ? null : KeyValue(schema.Sort!.Name, sort, MaxSortKeyBytes, enveloped));
    }

    /// <summary>The primary key of an item a write carries: every key attribute present, of its declared type.</summary>
    private static DynamoKey KeyFromItem(DynamoTable table, Dictionary<string, DynamoValue> item, bool batch = false)
    {
        DynamoValue Attribute(DynamoKeyAttribute attribute, int maxBytes)
        {
            if (!item.TryGetValue(attribute.Name, out var value))
            {
                throw batch ? DynamoDbErrors.KeySchemaMismatch() : DynamoDbErrors.InvalidParameter($"Missing the key {attribute.Name} in the item");
            }

            if (value.Type != attribute.Type)
            {
                throw batch ? DynamoDbErrors.KeySchemaMismatch() : DynamoDbErrors.InvalidParameter($"Type mismatch for key {attribute.Name} expected: {attribute.Type} actual: {value.Type}");
            }

            return KeyValue(attribute.Name, value, maxBytes);
        }

        var schema = table.KeySchema;
        return new DynamoKey(Attribute(schema.Partition, MaxPartitionKeyBytes), schema.Sort is null ? null : Attribute(schema.Sort, MaxSortKeyBytes));
    }

    /// <summary>A key attribute's value: non-empty, a storable number, within the key size limit.</summary>
    private static DynamoValue KeyValue(string attribute, DynamoValue value, int maxBytes, bool enveloped = true)
    {
        CheckKeyValueNotEmpty(attribute, value);
        if (value.Type == DynamoType.N)
        {
            value = DynamoValueRules.Canonicalize(value, enveloped);
        }

        if (value.Size() > maxBytes)
        {
            throw DynamoDbErrors.InvalidParameter(maxBytes == MaxPartitionKeyBytes
                ? $"Size of hashkey has exceeded the maximum size limit of{MaxPartitionKeyBytes} bytes"
                : $"Aggregated size of all range keys has exceeded the size limit of {MaxSortKeyBytes} bytes");
        }

        return value;
    }

    /// <summary>A key attribute's value can't be an empty string or binary.</summary>
    private static void CheckKeyValueNotEmpty(string attribute, DynamoValue value)
    {
        if ((value.Type == DynamoType.S && value.S.Length == 0) || (value.Type == DynamoType.B && value.B.Length == 0))
        {
            throw DynamoDbErrors.Validation($"One or more parameter values are not valid. The AttributeValue for a key attribute cannot contain an empty {(value.Type == DynamoType.S ? "string" : "binary")} value. Key: {attribute}");
        }
    }

    /// <summary>Refuses an item whose secondary index key attribute has another type than the index declares, or is empty.</summary>
    private static void CheckIndexKeys(DynamoTable table, Dictionary<string, DynamoValue> item, bool update, UpdateProgram? program = null, bool statement = false)
    {
        if (table.GlobalIndexes.Count == 0 && table.LocalIndexes.Count == 0 && table.VectorIndexes.Count == 0)
        {
            return;
        }

        CheckIndexKeyTypes(table, item, statementOrTransaction: statement, program);
        CheckIndexKeyValues(table, item, update);
    }

    /// <summary>
    /// Refuses an item of a batch as <see cref="CheckIndexKeys"/> does, except for a vector some
    /// vector index can't take: that refusal is returned, because it is the item's alone.
    /// </summary>
    private static string? CheckBatchIndexKeys(DynamoTable table, Dictionary<string, DynamoValue> item)
    {
        CheckIndexKeyTypesOnly(table, item);
        if (table.VectorIndexes.Count > 0 && VectorRefusal(table, item, statementOrTransaction: false) is { } refusal)
        {
            return refusal;
        }

        CheckIndexKeyValues(table, item, update: false);
        return null;
    }

    /// <summary>
    /// Refuses an item whose secondary index key attribute has another type than the index
    /// declares (global indexes are checked first), or that a vector index can't take.
    /// </summary>
    private static void CheckIndexKeyTypes(DynamoTable table, Dictionary<string, DynamoValue> item, bool statementOrTransaction, UpdateProgram? program = null)
    {
        if (table.GlobalIndexes.Count > 0 || table.LocalIndexes.Count > 0)
        {
            CheckIndexKeyTypesOnly(table, item);
        }

        if (table.VectorIndexes.Count > 0 && VectorRefusal(table, item, statementOrTransaction, program) is { } refusal)
        {
            throw DynamoDbErrors.Validation(refusal);
        }
    }

    /// <summary>
    /// Refuses an item whose secondary index key attribute has another type than the index
    /// declares, or is over the key size limit for its role (2048 bytes for a partition key,
    /// 1024 for a sort key).
    /// </summary>
    private static void CheckIndexKeyTypesOnly(DynamoTable table, Dictionary<string, DynamoValue> item)
    {
        CheckIndexListKeyTypes(table, table.GlobalIndexes, item);
        CheckIndexListKeyTypes(table, table.LocalIndexes, item);
    }

    private static void CheckIndexListKeyTypes(DynamoTable table, List<DynamoIndex> indexes, Dictionary<string, DynamoValue> item)
    {
        for (var i = 0; i < indexes.Count; i++)
        {
            var index = indexes[i];
            CheckIndexRoleKeyTypes(table, index, index.KeySchema.Hash, MaxPartitionKeyBytes, item);
            CheckIndexRoleKeyTypes(table, index, index.KeySchema.Range, MaxSortKeyBytes, item);
        }
    }

    private static void CheckIndexRoleKeyTypes(DynamoTable table, DynamoIndex index, IReadOnlyList<DynamoKeyAttribute> attributes, int maxBytes, Dictionary<string, DynamoValue> item)
    {
        for (var i = 0; i < attributes.Count; i++)
        {
            var attribute = attributes[i];
            if (table.KeySchema.IsKeyAttribute(attribute.Name) || !item.TryGetValue(attribute.Name, out var value))
            {
                continue;
            }

            if (value.Type != attribute.Type)
            {
                throw DynamoDbErrors.InvalidParameter($"Type mismatch for Index Key {attribute.Name} Expected: {attribute.Type} Actual: {value.Type} IndexName: {index.Name}");
            }

            // An index key is held to the table key's limits: 2048 bytes for a HASH attribute, 1024 for a RANGE one.
            var size = value.Type is DynamoType.S or DynamoType.B ? value.Size() : 0;
            if (size > maxBytes)
            {
                throw DynamoDbErrors.InvalidParameter(
                    $"Size limit exceeded for Index Key {attribute.Name} Actual Size: {size.ToString(System.Globalization.CultureInfo.InvariantCulture)} bytes Max Size: {maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)} bytes IndexName: {index.Name}");
            }
        }
    }

    /// <summary>Refuses an item whose secondary index key attribute (or vector index <c>HASH</c> attribute) is an empty string or binary.</summary>
    private static void CheckIndexKeyValues(DynamoTable table, Dictionary<string, DynamoValue> item, bool update)
    {
        CheckIndexListKeyValues(table, table.LocalIndexes, item, update);
        CheckIndexListKeyValues(table, table.GlobalIndexes, item, update);

        for (var i = 0; i < table.VectorIndexes.Count; i++)
        {
            var v = table.VectorIndexes[i];
            var schema = v.SearchSchema;
            for (var j = 0; j < schema.Count; j++)
            {
                var element = schema[j];
                if (element.Type == DynamoSearchSchemaElement.Hash)
                {
                    CheckSingleIndexKeyValue(table, v.Name, element.Name, item, update);
                }
            }
        }
    }

    private static void CheckIndexListKeyValues(DynamoTable table, List<DynamoIndex> indexes, Dictionary<string, DynamoValue> item, bool update)
    {
        for (var i = 0; i < indexes.Count; i++)
        {
            var index = indexes[i];
            var hash = index.KeySchema.Hash;
            for (var j = 0; j < hash.Count; j++)
            {
                CheckSingleIndexKeyValue(table, index.Name, hash[j].Name, item, update);
            }

            var range = index.KeySchema.Range;
            for (var j = 0; j < range.Count; j++)
            {
                CheckSingleIndexKeyValue(table, index.Name, range[j].Name, item, update);
            }
        }
    }

    private static void CheckSingleIndexKeyValue(DynamoTable table, string indexName, string attribute, Dictionary<string, DynamoValue> item, bool update)
    {
        if (table.KeySchema.IsKeyAttribute(attribute) || !item.TryGetValue(attribute, out var value))
        {
            return;
        }

        if ((value.Type == DynamoType.S && value.S.Length == 0) || (value.Type == DynamoType.B && value.B.Length == 0))
        {
            var kind = value.Type == DynamoType.S ? "string" : "binary";
            throw DynamoDbErrors.Validation(update
                ? $"One or more parameter values are not valid. The update expression attempted to update a secondary index key to a value that is not supported. The AttributeValue for a key attribute cannot contain an empty {kind} value."
                : $"One or more parameter values are not valid. A value specified for a secondary index key is not supported. The AttributeValue for a key attribute cannot contain an empty {kind} value. IndexName: {indexName}, IndexKey: {attribute}");
        }
    }

    /// <summary>
    /// Refuses an item that, with its entry in a local secondary index, passes the item size limit:
    /// the limit holds for an item and each of its local index entries together.
    /// </summary>
    private static void CheckLocalIndexEntrySizes(DynamoTable table, Dictionary<string, DynamoValue> item, string message = DynamoValueRules.ItemSizeExceeded)
    {
        if (table.LocalIndexes.Count == 0)
        {
            return;
        }

        CheckLocalIndexEntrySizes(table, item, DynamoValueRules.ItemSize(item), message);
    }

    private static void CheckLocalIndexEntrySizes(DynamoTable table, Dictionary<string, DynamoValue> item, long size, string message = DynamoValueRules.ItemSizeExceeded)
    {
        if (table.LocalIndexes.Count == 0)
        {
            return;
        }

        for (var i = 0; i < table.LocalIndexes.Count; i++)
        {
            var index = table.LocalIndexes[i];
            if (index.KeySchema.KeyOf(item) is not null && size + DynamoValueRules.ItemSize(ProjectForIndex(table, index, item)) > DynamoValueRules.MaxItemBytes)
            {
                throw DynamoDbErrors.Validation(message);
            }
        }
    }

    private static ItemCollectionMetrics? CollectionMetrics(string? returnItemCollectionMetrics, DynamoTable table, DynamoKey key)
    {
        if (returnItemCollectionMetrics != "SIZE" || table.LocalIndexes.Count == 0)
        {
            return null;
        }

        return new ItemCollectionMetrics
        {
            ItemCollectionKey = new Dictionary<string, DynamoValue>(StringComparer.Ordinal) { [table.KeySchema.Partition.Name] = key.Partition },
            SizeEstimateRangeGB = [0.0, 1.0],
        };
    }

    /// <summary>Hands a write to the table's stream, if it has one enabled, and to its replicas, if it has any.</summary>
    private void Changed(DynamoTable table, DynamoItemChange change)
    {
        if (!(table.StreamEnabled && table.LatestStream is { Enabled: true }) && table.Replication is null)
        {
            return;
        }

        var now = _cloud.TimeProvider.GetUtcNow();
        if (table.StreamEnabled && table.LatestStream is { Enabled: true } stream)
        {
            stream.Append(change, table, now);
        }

        table.Replication?.Replicate(table, change, now);
    }
}
