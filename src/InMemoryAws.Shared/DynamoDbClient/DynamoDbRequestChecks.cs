using System.Text.Json;
using InMemoryAws.DynamoDb.Model;
using InMemoryAws.Http;
using InMemoryAws.Http.Handlers;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// The refusals of a request's shape that DynamoDB words its own way rather than as its model's
/// generic constraint clauses. The generated dispatcher calls <c>Check</c> after collecting the
/// model's violations and before throwing them.
/// </summary>
/// <remarks>
/// The keyed reads and the transactions (Query, BatchGetItem, TransactGetItems,
/// TransactWriteItems) state a collection or number past its bound in the item-request form: the
/// member by its wire name and no value (<c>Value at 'Limit' failed to satisfy constraint: ...</c>),
/// and such a refusal is the only one the call reports.
/// </remarks>
internal static class DynamoDbRequestChecks
{
    private const string TableNameKeys =
        "Map keys must satisfy constraint: [Member must have length less than or equal to 255, "
        + "Member must have length greater than or equal to 3, Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+]";

    /// <summary>The value set DynamoDB states when it checks <c>ReturnValues</c> itself, in its own order and spelling.</summary>
    private const string ReturnValuesRequirement =
        "Failed to satisfy constraint: Member must satisfy enum value set: [ALL_OLD, UPDATED_OLD, ALL_NEW, UPDATE_NEW, NONE]";

    /// <summary>Operations DynamoDB words no differently from its model.</summary>
    public static void Check(object request, ref List<string>? violations)
    {
        _ = request;
        _ = violations;
    }

    public static void Check(PutItemRequest request, ref List<string>? violations)
    {
        // An attribute name past its length is refused in DynamoDB's own words, not as the item map's key constraint.
        var tooLong = violations?.FindIndex(static v => v.EndsWith("' at 'item' failed to satisfy constraint: Map keys must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal)) ?? -1;
        if (tooLong >= 0)
        {
            violations![tooLong] = NameTooLarge;
        }
        else if (request.Item is { } item && HasLongAttributeName(item))
        {
            // The limit is on UTF-8 bytes, so a name of fewer characters can pass it too.
            AwsValidation.AddViolation(ref violations, NameTooLarge);
        }

        // So is a map key at any depth of the item's values, empty or past its length.
        if (request.Item is { } putItem && MapKeyRefusal(putItem) is { } mapKey)
        {
            AwsValidation.AddViolation(ref violations, mapKey);
        }

        StateLongName(request.ExpressionAttributeNames, violations);
        CheckReturnValues(request.ReturnValues, violations);
    }

    public static void Check(CreateTableRequest request, ref List<string>? violations)
    {
        // A tag value past 256 characters is refused on its own, in DynamoDB's tagging words.
        if (request.Tags is { } tags)
        {
            for (var i = 0; i < tags.Count; i++)
            {
                if (tags[i].Value is { Length: > 256 } value)
                {
                    throw DynamoDbErrors.Validation($"The Tag Value provided is invalid, Value: {value}");
                }
            }
        }

        StateAttributeTypes(violations);
    }

    public static void Check(ListTagsOfResourceRequest request, ref List<string>? violations)
    {
        _ = request;
        // A ResourceArn is held to the ARN rules (TableForResource), not to the model's length bounds.
        violations?.RemoveAll(static v => v.Contains("' at 'resourceArn' failed to satisfy constraint: Member must have length ", StringComparison.Ordinal));
    }

    public static void Check(UntagResourceRequest request, ref List<string>? violations)
    {
        _ = violations;
        // A tag key outside its length bounds is refused in DynamoDB's tagging words.
        if (request.TagKeys is { } keys)
        {
            for (var i = 0; i < keys.Count; i++)
            {
                if (keys[i] is not { Length: >= 1 and <= MaxTagKeyLength })
                {
                    throw DynamoDbErrors.Validation($"The Tag Key provided is invalid, Key: {keys[i]}");
                }
            }
        }
    }

    public static void Check(CreateBackupRequest request, ref List<string>? violations)
    {
        if (violations is null)
        {
            return;
        }

        // An empty TableName is held to the table-name rules, not the ARN's minimum length.
        var empty = violations.FindIndex(static v => v == AwsValidation.Clause(string.Empty, "tableName", "Member must have length greater than or equal to 1"));
        if (empty >= 0)
        {
            violations[empty] = AwsValidation.Clause(string.Empty, "tableName", "Member must have length greater than or equal to 3");
            violations.Insert(empty + 1, AwsValidation.Clause(string.Empty, "tableName", "Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+"));
        }
    }

    public static void Check(DeleteBackupRequest request, ref List<string>? violations)
    {
        _ = violations;
        // A BackupArn that is not a backup's ARN is refused as such, whatever its length.
        if (request.BackupArn is { } arn && !IsTableSubresourceArn(arn, "backup"))
        {
            throw DynamoDbErrors.Validation("Invalid Backup ARN");
        }
    }

    public static void Check(DescribeImportRequest request, ref List<string>? violations)
    {
        // An ImportArn outside its length bounds, or not an import's ARN, is refused as an invalid ARN.
        if (request.ImportArn is { } arn && (violations is { Count: > 0 } || !IsTableSubresourceArn(arn, "import")))
        {
            throw DynamoDbErrors.Validation("Invalid Import ARN");
        }
    }

    public static void Check(DescribeContributorInsightsRequest request, ref List<string>? violations)
    {
        _ = violations;
        // An IndexName of the wrong length is refused in DynamoDB's words; its characters as the model states them.
        if (request.IndexName is { Length: < 3 or > 255 })
        {
            throw DynamoDbErrors.Validation("IndexName must be at least 3 characters long and at most 255 characters long");
        }
    }

    public static void Check(UpdateTableRequest request, ref List<string>? violations) => StateAttributeTypes(violations);

    public static void Check(UpdateItemRequest request, ref List<string>? violations)
    {
        // AttributeUpdates names an attribute past its length, or no attribute at all, in DynamoDB's own words.
        var tooLong = violations?.FindIndex(static v => v.EndsWith("' at 'attributeUpdates' failed to satisfy constraint: Map keys must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal)) ?? -1;
        if (tooLong >= 0)
        {
            violations![tooLong] = "Attribute name is too large, must be less than 65536 bytes";
        }
        else if (request.AttributeUpdates?.ContainsKey(string.Empty) == true)
        {
            AwsValidation.AddViolation(ref violations, "Empty attribute name");
        }

        StateLongName(request.ExpressionAttributeNames, violations);
        CheckReturnValues(request.ReturnValues, violations);
    }

    /// <summary>SearchVectors states a <c>ReturnConsumedCapacity</c> outside its enum bare, not in the validation envelope.</summary>
    public static void Check(SearchVectorsRequest request, ref List<string>? violations)
    {
        var returnConsumedCapacity = violations?.Find(static v => v.Contains("' at 'returnConsumedCapacity' failed to satisfy constraint", StringComparison.Ordinal));
        if (returnConsumedCapacity is not null)
        {
            throw DynamoDbErrors.Validation(returnConsumedCapacity);
        }

        _ = request;
    }

    public static void Check(DeleteItemRequest request, ref List<string>? violations)
    {
        StateLongName(request.ExpressionAttributeNames, violations);
        CheckReturnValues(request.ReturnValues, violations);
    }

    public static void Check(GetItemRequest request, ref List<string>? violations)
    {
        _ = violations;
        ThrowIfLongName(request.ExpressionAttributeNames);
    }

    public static void Check(QueryRequest request, ref List<string>? violations)
    {
        List<string>? clauses = null;
        if (request.AttributesToGet is { Count: 0 })
        {
            AwsValidation.AddViolation(ref clauses, WireClause("AttributesToGet", "Member must have length greater than or equal to 1"));
        }

        if (request.Limit is < 1)
        {
            AwsValidation.AddViolation(ref clauses, WireClause("Limit", "Member must have value greater than or equal to 1"));
        }

        AwsValidation.ThrowIfAny(clauses);
        ThrowIfLongName(request.ExpressionAttributeNames);
        ThrowComparisonOperatorBare(violations, "keyConditions");
    }

    /// <summary>Scan states a <c>TotalSegments</c> over its maximum in the item-request form: the wire name, no value.</summary>
    public static void Check(ScanRequest request, ref List<string>? violations)
    {
        if (violations is not null)
        {
            var tooMany = violations.FindIndex(static v => v.EndsWith("' at 'totalSegments' failed to satisfy constraint: Member must have value less than or equal to 1000000", StringComparison.Ordinal));
            if (tooMany >= 0)
            {
                violations[tooMany] = WireClause("TotalSegments", "Member must have value less than or equal to 1000000");
            }

            ThrowComparisonOperatorBare(violations, "scanFilter");
        }

        // A map key inside a ScanFilter value, empty or past its length, is refused bare.
        if (request.ScanFilter is { } scanFilter)
        {
            foreach (var condition in scanFilter.Values)
            {
                if (condition.AttributeValueList is { } list && MapKeyRefusal(list) is { } mapKey)
                {
                    throw DynamoDbErrors.Validation(mapKey);
                }
            }
        }
    }

    public static void Check(BatchGetItemRequest request, ref List<string>? violations)
    {
        if (request.RequestItems is not { } requestItems)
        {
            return;
        }

        List<string>? clauses = null;
        if (requestItems.Count < 1)
        {
            AwsValidation.AddViolation(ref clauses, WireClause("RequestItems", "Member must have length greater than or equal to 1"));
        }
        else if (requestItems.Count > 100)
        {
            AwsValidation.AddViolation(ref clauses, WireClause("RequestItems", "Member must have length less than or equal to 100"));
        }

        foreach (var entry in requestItems)
        {
            var keys = entry.Value;
            if (keys.Keys is { Count: < 1 or > 100 } list)
            {
                AwsValidation.AddViolation(ref clauses, WireClause($"RequestItems.{entry.Key}.member.Keys", list.Count < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 100"));
            }

            if (keys.AttributesToGet is { Count: 0 })
            {
                AwsValidation.AddViolation(ref clauses, WireClause($"RequestItems.{entry.Key}.member.AttributesToGet", "Member must have length greater than or equal to 1"));
            }
        }

        AwsValidation.ThrowIfAny(clauses);

        // An attribute name past its length, in AttributesToGet or as an expression attribute
        // name, is refused bare, in DynamoDB's own words.
        foreach (var keys in requestItems.Values)
        {
            if (keys.AttributesToGet is { } attrs)
            {
                for (var i = 0; i < attrs.Count; i++)
                {
                    if (attrs[i].Length > MaxAttributeNameLength)
                    {
                        throw DynamoDbErrors.Validation("Attribute name is too large, must be less than 65536 bytes");
                    }
                }
            }

            ThrowIfLongName(keys.ExpressionAttributeNames);
        }

        // A key that is no table name is checked against the table name's own constraints,
        // and BatchGetItem echoes the request map as the JSON it arrived as.
        foreach (var key in requestItems.Keys)
        {
            if (IsNotTableName(key))
            {
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    DynamoDbJsonSerializers.Write_BatchGetRequestMap(writer, requestItems);
                }

                AwsValidation.AddViolation(ref violations, AwsValidation.Clause(Encoding.UTF8.GetString(buffer.ToArray()), "requestItems", TableNameKeys));
                break;
            }
        }
    }

    public static void Check(BatchWriteItemRequest request, ref List<string>? violations)
    {
        if (request.RequestItems is not { } requestItems)
        {
            return;
        }

        if (requestItems.Count == 0)
        {
            throw DynamoDbErrors.Validation("The requestItems parameter is required for BatchWriteItem");
        }

        if (requestItems.Count > 25)
        {
            // BatchWriteItem names its map by the validator's path, but echoes no value either.
            AwsValidation.ThrowIfAny(["Value at 'requestItems' failed to satisfy constraint: Member must have length less than or equal to 25"]);
        }

        foreach (var key in requestItems.Keys)
        {
            if (IsNotTableName(key))
            {
                (violations ??= []).Insert(0, AwsValidation.Clause(JavaRendering.Map(requestItems, item => JavaRendering.List(item, i => i.ToString())), "requestItems", TableNameKeys));
                break;
            }
        }

        // An item's attribute name past 65535 UTF-8 bytes is refused bare, not as the item map's key constraint.
        foreach (var writes in requestItems.Values)
        {
            for (var i = 0; i < writes.Count; i++)
            {
                if (writes[i].PutRequest?.Item is { } item && HasLongAttributeName(item))
                {
                    throw DynamoDbErrors.Validation(NameTooLarge);
                }
            }
        }
    }

    public static void Check(TransactGetItemsRequest request, ref List<string>? violations)
    {
        List<string>? clauses = null;
        if (request.TransactItems is { } items)
        {
            if (items.Count is < 1 or > 100)
            {
                AwsValidation.AddViolation(ref clauses, WireClause("TransactItems", items.Count < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 100"));
            }

            // A Get's TableName outside the member's bounds is named by its zero-based index, in the
            // item-request form; within them, a name that is no ARN meets the table-name rules later.
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Get?.TableName is { Length: < 1 or > 1024 } name)
                {
                    AwsValidation.AddViolation(ref clauses, WireClause($"TransactItems.{i.ToString(CultureInfo.InvariantCulture)}.member.Get.TableName", name.Length < 1
                        ? "Member must have length greater than or equal to 1"
                        : "Member must have length less than or equal to 1024"));
                }
            }
        }

        AwsValidation.ThrowIfAny(clauses);

        // An expression attribute name past its length is refused bare, naming its placeholder.
        if (request.TransactItems is { } transactItems)
        {
            for (var i = 0; i < transactItems.Count; i++)
            {
                ThrowIfLongName(transactItems[i].Get?.ExpressionAttributeNames);
            }
        }

        _ = violations;
    }

    public static void Check(TransactWriteItemsRequest request, ref List<string>? violations)
    {
        List<string>? clauses = null;
        if (request.TransactItems is { } items)
        {
            if (items.Count is < 1 or > 100)
            {
                AwsValidation.AddViolation(ref clauses, WireClause("TransactItems", items.Count < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 100"));
            }

            if (request.ClientRequestToken is { Length: < 1 or > 36 } token)
            {
                AwsValidation.AddViolation(ref clauses, WireClause("ClientRequestToken", token.Length < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 36"));
            }

            // A TableName past its length names its item by a zero-based index.
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                CheckTransactTableNameLength(i, "ConditionCheck", item.ConditionCheck?.TableName, ref clauses);
                CheckTransactTableNameLength(i, "Put", item.Put?.TableName, ref clauses);
                CheckTransactTableNameLength(i, "Delete", item.Delete?.TableName, ref clauses);
                CheckTransactTableNameLength(i, "Update", item.Update?.TableName, ref clauses);
            }
        }
        else if (request.ClientRequestToken is { Length: < 1 or > 36 } token)
        {
            AwsValidation.AddViolation(ref clauses, WireClause("ClientRequestToken", token.Length < 1
                ? "Member must have length greater than or equal to 1"
                : "Member must have length less than or equal to 36"));
        }

        AwsValidation.ThrowIfAny(clauses);

        // Each action's attribute names are refused bare, in DynamoDB's own words: an expression
        // attribute name past its length (naming its placeholder), then a map key, at any depth of
        // the Put's item or of an expression attribute value, that is empty or past its length.
        if (request.TransactItems is { } transactItems)
        {
            var hasEmpty = false;
            for (var i = 0; i < transactItems.Count; i++)
            {
                var item = transactItems[i];
                if (item.ConditionCheck is null && item.Put is null && item.Delete is null && item.Update is null)
                {
                    hasEmpty = true;
                    continue;
                }

                ThrowIfLongName(item.Put?.ExpressionAttributeNames ?? item.Delete?.ExpressionAttributeNames
                    ?? item.Update?.ExpressionAttributeNames ?? item.ConditionCheck?.ExpressionAttributeNames);

                if (MapKeyRefusal(item.Put?.Item) is { } r1) throw DynamoDbErrors.Validation(r1);
                if (MapKeyRefusal(item.Put?.ExpressionAttributeValues) is { } r2) throw DynamoDbErrors.Validation(r2);
                if (MapKeyRefusal(item.Delete?.ExpressionAttributeValues) is { } r3) throw DynamoDbErrors.Validation(r3);
                if (MapKeyRefusal(item.Update?.ExpressionAttributeValues) is { } r4) throw DynamoDbErrors.Validation(r4);
                if (MapKeyRefusal(item.ConditionCheck?.ExpressionAttributeValues) is { } r5) throw DynamoDbErrors.Validation(r5);
            }

            if (hasEmpty)
            {
                (violations ??= []).Insert(0, AwsValidation.Clause(string.Empty, "transactItems", "TransactWriteRequest should contain Delete or Put or Update or ConditionCheck"));
            }
        }
    }

    private static void CheckTransactTableNameLength(int index, string kind, string? tableName, ref List<string>? clauses)
    {
        if (tableName is { Length: > MaxTableArnLength })
        {
            AwsValidation.AddViolation(ref clauses, WireClause(
                $"TransactItems.{index.ToString(CultureInfo.InvariantCulture)}.member.{kind}.TableName",
                "Member must have length less than or equal to 1024"));
        }
    }

    /// <summary>
    /// <c>ReturnValues</c> is checked by DynamoDB itself: alone, its refusal names neither the value
    /// nor the member, and states the set in DynamoDB's own order and spelling.
    /// </summary>
    private static void CheckReturnValues(string? returnValues, List<string>? violations)
    {
        if (returnValues is not null
            && violations is { Count: 1 }
            && violations[0].StartsWith($"Value '{returnValues}' at 'returnValues' ", StringComparison.Ordinal))
        {
            violations[0] = ReturnValuesRequirement;
        }
    }

    /// <summary>DynamoDB states the attribute types in an order of its own, not the model's.</summary>
    private static void StateAttributeTypes(List<string>? violations)
    {
        if (violations is null)
        {
            return;
        }

        for (var i = 0; i < violations.Count; i++)
        {
            if (violations[i].EndsWith(".attributeType' failed to satisfy constraint: Member must satisfy enum value set: [S, N, B]", StringComparison.Ordinal))
            {
                violations[i] = violations[i][..^"[S, N, B]".Length] + "[B, N, S]";
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="arn"/> is shaped as the ARN of one of a table's
    /// <paramref name="kind"/> resources: <c>arn:{partition}:dynamodb:{region}:{account}:table/{table}/{kind}/{id}</c>.
    /// </summary>
    private static bool IsTableSubresourceArn(string arn, string kind)
    {
        var fields = arn.Split([':'], 6);
        if (fields.Length != 6
            || !string.Equals(fields[0], "arn", StringComparison.Ordinal)
            || !string.Equals(fields[2], "dynamodb", StringComparison.Ordinal)
            || fields.Skip(1).Take(4).Any(f => f.Length == 0))
        {
            return false;
        }

        var resource = fields[5].Split('/');
        return resource.Length == 4
            && string.Equals(resource[0], "table", StringComparison.Ordinal)
            && string.Equals(resource[2], kind, StringComparison.Ordinal)
            && resource[1].Length > 0
            && resource[3].Length > 0;
    }

    private const int MaxAttributeNameLength = 65535;

    private const string NameTooLarge = "Attribute name is too large, must be less than 65536 bytes";

    private static bool HasLongAttributeName(Dictionary<string, DynamoValue> item)
    {
        foreach (var entry in item)
        {
            // A UTF-16 string of length <= 21845 can never exceed 65535 UTF-8 bytes (at most 3 bytes/char).
            if (entry.Key.Length > MaxAttributeNameLength / 3 && Encoding.UTF8.GetByteCount(entry.Key) > MaxAttributeNameLength)
            {
                return true;
            }
        }

        return false;
    }

    private static string? MapKeyRefusal(Dictionary<string, DynamoValue>? map)
    {
        if (map is null)
        {
            return null;
        }

        foreach (var entry in map)
        {
            if (MapKeyRefusalValue(entry.Value) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    private static string? MapKeyRefusal(IReadOnlyList<DynamoValue> list)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (MapKeyRefusalValue(list[i]) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    private static string? MapKeyRefusalValue(DynamoValue value)
    {
        if (value.Type == DynamoType.M)
        {
            if (value.M is Dictionary<string, DynamoValue> dict)
            {
                foreach (var entry in dict)
                {
                    if (entry.Key.Length == 0)
                    {
                        return "Empty attribute name";
                    }

                    if (entry.Key.Length > MaxAttributeNameLength / 3 && Encoding.UTF8.GetByteCount(entry.Key) > MaxAttributeNameLength)
                    {
                        return NameTooLarge;
                    }
                }

                foreach (var entry in dict)
                {
                    if (MapKeyRefusalValue(entry.Value) is { } refusal)
                    {
                        return refusal;
                    }
                }
            }
            else
            {
                foreach (var entry in value.M)
                {
                    if (entry.Key.Length == 0)
                    {
                        return "Empty attribute name";
                    }

                    if (entry.Key.Length > MaxAttributeNameLength / 3 && Encoding.UTF8.GetByteCount(entry.Key) > MaxAttributeNameLength)
                    {
                        return NameTooLarge;
                    }
                }

                foreach (var entry in value.M)
                {
                    if (MapKeyRefusalValue(entry.Value) is { } refusal)
                    {
                        return refusal;
                    }
                }
            }
        }
        else if (value.Type == DynamoType.L)
        {
            return MapKeyRefusal(value.L);
        }

        return null;
    }

    /// <summary>Refuses, bare, an expression attribute name past its length, naming its placeholder.</summary>
    private static void ThrowIfLongName(Dictionary<string, string>? names)
    {
        if (LongNamePlaceholder(names) is { } placeholder)
        {
            throw DynamoDbErrors.Validation($"{NameTooLarge} for key {placeholder}");
        }
    }

    /// <summary>
    /// Restates the single-item writes' refusal of an expression attribute name past its length in
    /// DynamoDB's own words, naming its placeholder: unlike the reads and transactions
    /// (<see cref="ThrowIfLongName"/>), inside the validation envelope.
    /// </summary>
    private static void StateLongName(Dictionary<string, string>? names, List<string>? violations)
    {
        var tooLong = violations?.FindIndex(static v => v.EndsWith("' at 'expressionAttributeNames' failed to satisfy constraint: Map value must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal)) ?? -1;
        if (tooLong >= 0 && LongNamePlaceholder(names) is { } placeholder)
        {
            violations![tooLong] = $"{NameTooLarge} for key {placeholder}";
        }
    }

    /// <summary>
    /// A legacy condition map (<paramref name="member"/>: <c>keyConditions</c>, <c>scanFilter</c>) whose
    /// <c>ComparisonOperator</c> is outside its enum is refused bare, not in the validation envelope.
    /// </summary>
    private static void ThrowComparisonOperatorBare(List<string>? violations, string member)
    {
        if (violations is null)
        {
            return;
        }

        for (var i = 0; i < violations.Count; i++)
        {
            var v = violations[i];
            if (v.Contains($"' at '{member}.", StringComparison.Ordinal)
                && v.Contains(".member.comparisonOperator' failed to satisfy constraint: Member must satisfy enum value set: ", StringComparison.Ordinal))
            {
                throw DynamoDbErrors.Validation(v);
            }
        }
    }

    private const int MaxTableArnLength = 1024;

    private const int MaxTagKeyLength = 128;

    /// <summary>The first expression attribute name placeholder whose attribute name is past its length, or null.</summary>
    private static string? LongNamePlaceholder(Dictionary<string, string>? names)
    {
        if (names is null)
        {
            return null;
        }

        foreach (var entry in names)
        {
            if (entry.Value.Length > MaxAttributeNameLength)
            {
                return entry.Key;
            }
        }

        return null;
    }

    private static bool IsNotTableName(string key)
    {
        if (key.StartsWith("arn:", StringComparison.Ordinal))
        {
            return false;
        }

        if (key.Length is < 3 or > 255)
        {
            return true;
        }

        for (var i = 0; i < key.Length; i++)
        {
            var c = key[i];
            if (!(c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '.' or '-'))
            {
                return true;
            }
        }

        return false;
    }

    private static string WireClause(string member, string requirement) =>
        $"Value at '{member}' failed to satisfy constraint: {requirement}";
}
