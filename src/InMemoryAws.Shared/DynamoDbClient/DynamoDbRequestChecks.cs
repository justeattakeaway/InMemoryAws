using System.Text.Json;
using InMemoryAws.DynamoDb.Model;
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
    public static void Check(object request, List<string> violations)
    {
        _ = request;
        _ = violations;
    }

    public static void Check(PutItemRequest request, List<string> violations)
    {
        // An attribute name past its length is refused in DynamoDB's own words, not as the item map's key constraint.
        var tooLong = violations.FindIndex(v => v.EndsWith("' at 'item' failed to satisfy constraint: Map keys must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal));
        if (tooLong >= 0)
        {
            violations[tooLong] = NameTooLarge;
        }
        else if (request.Item?.Keys.Any(name => Encoding.UTF8.GetByteCount(name) > MaxAttributeNameLength) == true)
        {
            // The limit is on UTF-8 bytes, so a name of fewer characters can pass it too.
            violations.Add(NameTooLarge);
        }

        // So is a map key at any depth of the item's values, empty or past its length.
        if (MapKeyRefusal(request.Item?.Values) is { } mapKey)
        {
            violations.Add(mapKey);
        }

        CheckReturnValues(request.ReturnValues, violations);
    }

    public static void Check(CreateTableRequest request, List<string> violations)
    {
        // A tag value past 256 characters is refused on its own, in DynamoDB's tagging words.
        if (request.Tags?.FirstOrDefault(t => t.Value is { Length: > 256 }) is { } tooLong)
        {
            throw DynamoDbErrors.Validation($"The Tag Value provided is invalid, Value: {tooLong.Value}");
        }

        StateAttributeTypes(violations);
    }

    public static void Check(ListTagsOfResourceRequest request, List<string> violations)
    {
        _ = request;
        // A ResourceArn is held to the ARN rules (TableForResource), not to the model's length bounds.
        violations.RemoveAll(v => v.Contains("' at 'resourceArn' failed to satisfy constraint: Member must have length ", StringComparison.Ordinal));
    }

    public static void Check(UntagResourceRequest request, List<string> violations)
    {
        _ = violations;
        // A tag key outside its length bounds is refused in DynamoDB's tagging words.
        if (request.TagKeys?.FirstOrDefault(k => k is not { Length: >= 1 and <= MaxTagKeyLength }) is { } invalid)
        {
            throw DynamoDbErrors.Validation($"The Tag Key provided is invalid, Key: {invalid}");
        }
    }

    public static void Check(CreateBackupRequest request, List<string> violations)
    {
        // An empty TableName is held to the table-name rules, not the ARN's minimum length.
        var empty = violations.FindIndex(v => v == AwsValidation.Clause(string.Empty, "tableName", "Member must have length greater than or equal to 1"));
        if (empty >= 0)
        {
            violations[empty] = AwsValidation.Clause(string.Empty, "tableName", "Member must have length greater than or equal to 3");
            violations.Insert(empty + 1, AwsValidation.Clause(string.Empty, "tableName", "Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+"));
        }
    }

    public static void Check(DeleteBackupRequest request, List<string> violations)
    {
        _ = violations;
        // A BackupArn that is not a backup's ARN is refused as such, whatever its length.
        if (request.BackupArn is { } arn && !IsTableSubresourceArn(arn, "backup"))
        {
            throw DynamoDbErrors.Validation("Invalid Backup ARN");
        }
    }

    public static void Check(DescribeImportRequest request, List<string> violations)
    {
        // An ImportArn outside its length bounds, or not an import's ARN, is refused as an invalid ARN.
        if (request.ImportArn is { } arn && (violations.Count > 0 || !IsTableSubresourceArn(arn, "import")))
        {
            throw DynamoDbErrors.Validation("Invalid Import ARN");
        }
    }

    public static void Check(DescribeContributorInsightsRequest request, List<string> violations)
    {
        _ = violations;
        // An IndexName of the wrong length is refused in DynamoDB's words; its characters as the model states them.
        if (request.IndexName is { Length: < 3 or > 255 })
        {
            throw DynamoDbErrors.Validation("IndexName must be at least 3 characters long and at most 255 characters long");
        }
    }

    public static void Check(UpdateTableRequest request, List<string> violations) => StateAttributeTypes(violations);

    public static void Check(UpdateItemRequest request, List<string> violations)
    {
        // AttributeUpdates names an attribute past its length, or no attribute at all, in DynamoDB's own words.
        var tooLong = violations.FindIndex(v => v.EndsWith("' at 'attributeUpdates' failed to satisfy constraint: Map keys must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal));
        if (tooLong >= 0)
        {
            violations[tooLong] = "Attribute name is too large, must be less than 65536 bytes";
        }
        else if (request.AttributeUpdates?.ContainsKey(string.Empty) == true)
        {
            violations.Add("Empty attribute name");
        }

        CheckReturnValues(request.ReturnValues, violations);
    }

    /// <summary>SearchVectors states a <c>ReturnConsumedCapacity</c> outside its enum bare, not in the validation envelope.</summary>
    public static void Check(SearchVectorsRequest request, List<string> violations)
    {
        var returnConsumedCapacity = violations.Find(v => v.Contains("' at 'returnConsumedCapacity' failed to satisfy constraint", StringComparison.Ordinal));
        if (returnConsumedCapacity is not null)
        {
            throw DynamoDbErrors.Validation(returnConsumedCapacity);
        }

        _ = request;
    }

    public static void Check(DeleteItemRequest request, List<string> violations)
    {
        // An expression attribute name past its length is refused in DynamoDB's own words, naming its placeholder.
        var tooLong = violations.FindIndex(v => v.EndsWith("' at 'expressionAttributeNames' failed to satisfy constraint: Map value must satisfy constraint: [Member must have length less than or equal to 65535]", StringComparison.Ordinal));
        if (tooLong >= 0 && LongNamePlaceholder(request.ExpressionAttributeNames) is { } placeholder)
        {
            violations[tooLong] = $"Attribute name is too large, must be less than 65536 bytes for key {placeholder}";
        }

        CheckReturnValues(request.ReturnValues, violations);
    }

    public static void Check(QueryRequest request, List<string> violations)
    {
        var clauses = new List<string>();
        if (request.AttributesToGet is { Count: 0 })
        {
            clauses.Add(WireClause("AttributesToGet", "Member must have length greater than or equal to 1"));
        }

        if (request.Limit is < 1)
        {
            clauses.Add(WireClause("Limit", "Member must have value greater than or equal to 1"));
        }

        AwsValidation.ThrowIfAny(clauses);
        ThrowComparisonOperatorBare(violations, "keyConditions");
    }

    /// <summary>Scan states a <c>TotalSegments</c> over its maximum in the item-request form: the wire name, no value.</summary>
    public static void Check(ScanRequest request, List<string> violations)
    {
        var tooMany = violations.FindIndex(v => v.EndsWith("' at 'totalSegments' failed to satisfy constraint: Member must have value less than or equal to 1000000", StringComparison.Ordinal));
        if (tooMany >= 0)
        {
            violations[tooMany] = WireClause("TotalSegments", "Member must have value less than or equal to 1000000");
        }

        ThrowComparisonOperatorBare(violations, "scanFilter");

        // A map key inside a ScanFilter value, empty or past its length, is refused bare.
        if (MapKeyRefusal(request.ScanFilter?.Values.SelectMany(c => c.AttributeValueList ?? [])) is { } mapKey)
        {
            throw DynamoDbErrors.Validation(mapKey);
        }
    }

    public static void Check(BatchGetItemRequest request, List<string> violations)
    {
        if (request.RequestItems is not { } requestItems)
        {
            return;
        }

        var clauses = new List<string>();
        if (requestItems.Count < 1)
        {
            clauses.Add(WireClause("RequestItems", "Member must have length greater than or equal to 1"));
        }
        else if (requestItems.Count > 100)
        {
            clauses.Add(WireClause("RequestItems", "Member must have length less than or equal to 100"));
        }

        foreach (var (table, keys) in requestItems)
        {
            if (keys.Keys is { Count: < 1 or > 100 } list)
            {
                clauses.Add(WireClause($"RequestItems.{table}.member.Keys", list.Count < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 100"));
            }

            if (keys.AttributesToGet is { Count: 0 })
            {
                clauses.Add(WireClause($"RequestItems.{table}.member.AttributesToGet", "Member must have length greater than or equal to 1"));
            }
        }

        AwsValidation.ThrowIfAny(clauses);

        // An attribute name past its length, in AttributesToGet or as an expression attribute
        // name, is refused bare, in DynamoDB's own words.
        foreach (var keys in requestItems.Values)
        {
            if (keys.AttributesToGet?.Any(name => name.Length > MaxAttributeNameLength) == true)
            {
                throw DynamoDbErrors.Validation("Attribute name is too large, must be less than 65536 bytes");
            }

            if (LongNamePlaceholder(keys.ExpressionAttributeNames) is { } placeholder)
            {
                throw DynamoDbErrors.Validation($"Attribute name is too large, must be less than 65536 bytes for key {placeholder}");
            }
        }

        // A key that is no table name is checked against the table name's own constraints,
        // and BatchGetItem echoes the request map as the JSON it arrived as.
        if (requestItems.Keys.Any(IsNotTableName))
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                DynamoDbJsonSerializers.Write_BatchGetRequestMap(writer, requestItems);
            }

            violations.Add(AwsValidation.Clause(Encoding.UTF8.GetString(buffer.ToArray()), "requestItems", TableNameKeys));
        }
    }

    public static void Check(BatchWriteItemRequest request, List<string> violations)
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

        if (requestItems.Keys.Any(IsNotTableName))
        {
            violations.Insert(0, AwsValidation.Clause(JavaRendering.Map(requestItems, item => JavaRendering.List(item, i => i.ToString())), "requestItems", TableNameKeys));
        }

        // An item's attribute name past 65535 UTF-8 bytes is refused bare, not as the item map's key constraint.
        if (requestItems.Values.Any(writes => writes.Any(w => w.PutRequest?.Item?.Keys.Any(name => Encoding.UTF8.GetByteCount(name) > MaxAttributeNameLength) == true)))
        {
            throw DynamoDbErrors.Validation(NameTooLarge);
        }
    }

    public static void Check(TransactGetItemsRequest request, List<string> violations)
    {
        var clauses = new List<string>();
        if (request.TransactItems is { Count: < 1 or > 100 } items)
        {
            clauses.Add(WireClause("TransactItems", items.Count < 1
                ? "Member must have length greater than or equal to 1"
                : "Member must have length less than or equal to 100"));
        }

        // A Get's TableName outside the member's bounds is named by its zero-based index, in the
        // item-request form; within them, a name that is no ARN meets the table-name rules later.
        for (var i = 0; i < (request.TransactItems?.Count ?? 0); i++)
        {
            if (request.TransactItems![i].Get?.TableName is { Length: < 1 or > 1024 } name)
            {
                clauses.Add(WireClause($"TransactItems.{i.ToString(CultureInfo.InvariantCulture)}.member.Get.TableName", name.Length < 1
                    ? "Member must have length greater than or equal to 1"
                    : "Member must have length less than or equal to 1024"));
            }
        }

        AwsValidation.ThrowIfAny(clauses);

        // An expression attribute name past its length is refused bare, naming its placeholder.
        foreach (var item in request.TransactItems ?? [])
        {
            ThrowIfLongName(item.Get?.ExpressionAttributeNames);
        }

        _ = violations;
    }

    public static void Check(TransactWriteItemsRequest request, List<string> violations)
    {
        var clauses = new List<string>();
        if (request.TransactItems is { Count: < 1 or > 100 } items)
        {
            clauses.Add(WireClause("TransactItems", items.Count < 1
                ? "Member must have length greater than or equal to 1"
                : "Member must have length less than or equal to 100"));
        }

        if (request.ClientRequestToken is { Length: < 1 or > 36 } token)
        {
            clauses.Add(WireClause("ClientRequestToken", token.Length < 1
                ? "Member must have length greater than or equal to 1"
                : "Member must have length less than or equal to 36"));
        }

        // A TableName past its length names its item by a zero-based index.
        for (var i = 0; i < (request.TransactItems?.Count ?? 0); i++)
        {
            var item = request.TransactItems![i];
            foreach (var (kind, tableName) in new[]
            {
                ("ConditionCheck", item.ConditionCheck?.TableName),
                ("Put", item.Put?.TableName),
                ("Delete", item.Delete?.TableName),
                ("Update", item.Update?.TableName),
            })
            {
                if (tableName is { Length: > MaxTableArnLength })
                {
                    clauses.Add(WireClause(
                        $"TransactItems.{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}.member.{kind}.TableName",
                        "Member must have length less than or equal to 1024"));
                }
            }
        }

        AwsValidation.ThrowIfAny(clauses);

        // Each action's attribute names are refused bare, in DynamoDB's own words: an expression
        // attribute name past its length (naming its placeholder), then a map key, at any depth of
        // the Put's item or of an expression attribute value, that is empty or past its length.
        foreach (var item in request.TransactItems ?? [])
        {
            ThrowIfLongName(item.Put?.ExpressionAttributeNames ?? item.Delete?.ExpressionAttributeNames
                ?? item.Update?.ExpressionAttributeNames ?? item.ConditionCheck?.ExpressionAttributeNames);
            var values = new[]
            {
                item.Put?.Item,
                item.Put?.ExpressionAttributeValues,
                item.Delete?.ExpressionAttributeValues,
                item.Update?.ExpressionAttributeValues,
                item.ConditionCheck?.ExpressionAttributeValues,
            }.SelectMany(map => map?.Values ?? Enumerable.Empty<DynamoValue>());
            if (MapKeyRefusal(values) is { } mapKey)
            {
                throw DynamoDbErrors.Validation(mapKey);
            }
        }

        if (request.TransactItems?.Any(i => i.ConditionCheck is null && i.Put is null && i.Delete is null && i.Update is null) == true)
        {
            violations.Insert(0, AwsValidation.Clause(string.Empty, "transactItems", "TransactWriteRequest should contain Delete or Put or Update or ConditionCheck"));
        }
    }

    /// <summary>
    /// <c>ReturnValues</c> is checked by DynamoDB itself: alone, its refusal names neither the value
    /// nor the member, and states the set in DynamoDB's own order and spelling.
    /// </summary>
    private static void CheckReturnValues(string? returnValues, List<string> violations)
    {
        if (returnValues is not null
            && violations.Count == 1
            && violations[0].StartsWith($"Value '{returnValues}' at 'returnValues' ", StringComparison.Ordinal))
        {
            violations[0] = ReturnValuesRequirement;
        }
    }

    /// <summary>DynamoDB states the attribute types in an order of its own, not the model's.</summary>
    private static void StateAttributeTypes(List<string> violations)
    {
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

    /// <summary>
    /// The refusal of the first map key, at any depth of <paramref name="values"/>, that is no
    /// attribute name: empty, or past 65535 UTF-8 bytes. Null when every key is one.
    /// </summary>
    private static string? MapKeyRefusal(IEnumerable<DynamoValue>? values)
    {
        foreach (var value in values ?? [])
        {
            if (value.Type == DynamoType.M)
            {
                foreach (var (name, nested) in value.M)
                {
                    if (name.Length == 0)
                    {
                        return "Empty attribute name";
                    }

                    if (Encoding.UTF8.GetByteCount(name) > MaxAttributeNameLength)
                    {
                        return NameTooLarge;
                    }
                }

                if (MapKeyRefusal(value.M.Values) is { } refusal)
                {
                    return refusal;
                }
            }
            else if (value.Type == DynamoType.L && MapKeyRefusal(value.L) is { } refusal)
            {
                return refusal;
            }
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
    /// A legacy condition map (<paramref name="member"/>: <c>keyConditions</c>, <c>scanFilter</c>) whose
    /// <c>ComparisonOperator</c> is outside its enum is refused bare, not in the validation envelope.
    /// </summary>
    private static void ThrowComparisonOperatorBare(List<string> violations, string member)
    {
        var clause = violations.Find(v =>
            v.Contains($"' at '{member}.", StringComparison.Ordinal)
            && v.Contains(".member.comparisonOperator' failed to satisfy constraint: Member must satisfy enum value set: ", StringComparison.Ordinal));
        if (clause is not null)
        {
            throw DynamoDbErrors.Validation(clause);
        }
    }

    private const int MaxTableArnLength = 1024;

    private const int MaxTagKeyLength = 128;

    /// <summary>The first expression attribute name placeholder whose attribute name is past its length, or null.</summary>
    private static string? LongNamePlaceholder(Dictionary<string, string>? names) =>
        names?.FirstOrDefault(entry => entry.Value.Length > MaxAttributeNameLength).Key;

    private static bool IsNotTableName(string key) =>
        !key.StartsWith("arn:", StringComparison.Ordinal)
        && (key.Length is < 3 or > 255 || key.Any(c => !(c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '.' or '-')));

    private static string WireClause(string member, string requirement) =>
        $"Value at '{member}' failed to satisfy constraint: {requirement}";
}
