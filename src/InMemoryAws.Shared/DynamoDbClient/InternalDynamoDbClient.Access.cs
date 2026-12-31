using InMemoryAws.DynamoDb.Expressions;
using InMemoryAws.DynamoDb.Model;
using InMemoryAws.DynamoDb.PartiQL;
using InMemoryAws.Iam;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// What callers the cloud's IAM knows may do: their own policies, and the policy of the table or stream they
/// act on. Asked before a table is looked up, so a caller that may not act on a table isn't told whether it exists.
/// </summary>
internal sealed partial class InternalDynamoDbClient
{
    /// <summary>What the request's caller may do; <see langword="null"/> when it is the account's root user (unless the cloud tracks usage), or made no HTTP request.</summary>
    internal CallerAccess? Access { get; init; }

    /// <summary>What a request on items asks, as DynamoDB's condition keys give it.</summary>
    private sealed class RequestedItems
    {
        /// <summary>The keys, or whole items, the request names: their partition keys and their attributes' names.</summary>
        public IEnumerable<Dictionary<string, DynamoValue>?> Items { get; init; } = [];

        /// <summary>The comparisons of a key condition (a Query's, or a PartiQL statement's equalities).</summary>
        public IReadOnlyList<KeyComparison> Comparisons { get; init; } = [];

        /// <summary>The attributes the request asks for, or names in an expression.</summary>
        public IEnumerable<string> Attributes { get; init; } = [];

        public string? Select { get; init; }

        public string? ReturnValues { get; init; }

        public string? ReturnConsumedCapacity { get; init; }

        /// <summary>The transaction the request is an element of.</summary>
        public string? EnclosingOperation { get; init; }

        /// <summary>Of a PartiQL SELECT: its condition, which is a scan's unless it keys the partition.</summary>
        public PartiQLSelect? Statement { get; init; }
    }

    /// <summary>
    /// Refuses the request with <c>AccessDeniedException</c> unless its caller may do <paramref name="action"/>
    /// on the table, or on the index named, whether or not it exists.
    /// </summary>
    private void Require(string action, string tableName, string? indexName = null, Action<IamRequestContext>? describe = null)
    {
        if (Access is not null)
        {
            RequireOn(action, TableArn(tableName) + (indexName is null ? "" : "/index/" + indexName), describe);
        }
    }

    /// <summary>As <see cref="Require(string, string, string?, Action{IamRequestContext}?)"/>, for a request on items.</summary>
    private void Require(string action, string tableName, string? indexName, RequestedItems request)
    {
        var table = FindTable(tableName);
        var schema = (indexName is null ? null : table?.FindIndex(indexName)?.KeySchema) ?? table?.KeySchema;
        var partition = schema?.Hash[0].Name;
        Require(action, tableName, indexName, context =>
        {
            var leading = request.Items
                .Select(item => partition is not null && item?.TryGetValue(partition, out var value) == true ? value : null)
                .Concat(request.Comparisons.Where(c => c.Operator == KeyOperator.Equal && c.Attribute == partition).Select(c => c.Operands[0]));
            context
                .Set("dynamodb:LeadingKeys", leading.Select(KeyText).OfType<string>().Distinct(StringComparer.Ordinal))
                .Set("dynamodb:Attributes", request.Items
                    .SelectMany(item => item?.Keys.AsEnumerable() ?? [])
                    .Concat(request.Comparisons.Select(c => c.Attribute))
                    .Concat(request.Attributes)
                    .Distinct(StringComparer.Ordinal))
                .Set("dynamodb:Select", request.Select)
                .Set("dynamodb:ReturnValues", request.ReturnValues)
                .Set("dynamodb:ReturnConsumedCapacity", request.ReturnConsumedCapacity)
                .Set("dynamodb:EnclosingOperation", request.EnclosingOperation);
            if (request.Statement is { } statement)
            {
                var keyed = partition is not null && statement.Where is { } where && KeysPartition(where, partition);
                context.Set("dynamodb:FullTableScan", keyed ? "false" : "true");
            }
        });
    }

    /// <summary>
    /// Refuses the request unless its caller may do <paramref name="action"/> on the resource of this ARN: a
    /// table, one of its indexes or its stream, each held to the policy it has, or anything else of DynamoDB's.
    /// </summary>
    private void RequireOn(string action, string? resourceArn, Action<IamRequestContext>? describe = null)
    {
        if (Access is not { } access)
        {
            return;
        }

        var resource = string.IsNullOrEmpty(resourceArn) ? "*" : resourceArn!;
        var (held, tags) = Held(resource);
        var name = "dynamodb:" + action;
        if (access.Refusal(name, resource, held?.Applied(_cloud.TimeProvider.GetUtcNow()).Policy, context =>
            {
                context.SetResourceTags(tags);
                describe?.Invoke(context);
            }) is { } refusal)
        {
            throw DynamoDbErrors.AccessDenied(access.Denied(name, resource, refusal));
        }
    }

    /// <summary>The policy and tags of the table or stream an ARN names, or whose index it names.</summary>
    private (DynamoResourcePolicy? Policy, List<KeyValuePair<string, string>> Tags) Held(string arn)
    {
        if (Store.Streams.TryGetValue(arn, out var stream))
        {
            return (stream.ResourcePolicy, stream.Tags);
        }

        var tables = TableArn("");
        if (!arn.StartsWith(tables, StringComparison.Ordinal))
        {
            return (null, []);
        }

        var path = arn[tables.Length..].Split('/');
        return (path.Length == 1 || path[1] == "index") && FindTable(path[0]) is { } table
            ? (table.ResourcePolicy, table.Tags)
            : (null, []);
    }

    /// <summary>A write of one item: its key or the item, and what its condition and update read or change.</summary>
    private void RequireWrite(
        string action,
        string tableName,
        Dictionary<string, DynamoValue>? keyOrItem,
        ExpressionCondition? condition,
        UpdateProgram? update = null,
        string? returnValues = null,
        string? returnConsumedCapacity = null,
        string? enclosingOperation = null) =>
        Require(action, tableName, null, new RequestedItems
        {
            Items = [keyOrItem],
            Attributes = Named(condition).Concat(Named(update)),
            ReturnValues = returnValues,
            ReturnConsumedCapacity = returnConsumedCapacity,
            EnclosingOperation = enclosingOperation,
        });

    /// <summary>A read of items by their keys.</summary>
    private void RequireRead(
        string action,
        string tableName,
        IEnumerable<Dictionary<string, DynamoValue>?> keys,
        IReadOnlyList<DocumentPath>? projection,
        List<string>? attributesToGet,
        string? returnConsumedCapacity,
        string? enclosingOperation = null) =>
        Require(action, tableName, null, new RequestedItems
        {
            Items = keys,
            Attributes = Named(projection, attributesToGet),
            Select = projection is null && attributesToGet is null ? "ALL_ATTRIBUTES" : "SPECIFIC_ATTRIBUTES",
            ReturnConsumedCapacity = returnConsumedCapacity,
            EnclosingOperation = enclosingOperation,
        });

    /// <summary>A Query, Scan or SearchVectors. A read that doesn't say what to select is held to what it gets.</summary>
    private void RequireSearch(
        string action,
        string tableName,
        string? indexName,
        IReadOnlyList<KeyComparison> comparisons,
        string? select,
        IReadOnlyList<DocumentPath>? projection,
        List<string>? attributesToGet,
        ExpressionCondition? filter,
        string? returnConsumedCapacity) =>
        Require(action, tableName, indexName, new RequestedItems
        {
            Comparisons = comparisons,
            Attributes = Named(projection, attributesToGet).Concat(Named(filter)),
            Select = select
                ?? (projection is not null || attributesToGet is not null ? "SPECIFIC_ATTRIBUTES"
                    : indexName is not null ? "ALL_PROJECTED_ATTRIBUTES"
                    : "ALL_ATTRIBUTES"),
            ReturnConsumedCapacity = returnConsumedCapacity,
        });

    /// <summary>A PartiQL statement: its verb is the action, on the table, or on the index it reads.</summary>
    private void RequireStatement(PartiQLStatement statement, string? returnConsumedCapacity, string? enclosingOperation = null)
    {
        if (Access is null)
        {
            return;
        }

        var select = statement as PartiQLSelect;
        Require("PartiQL" + (statement.IsRead || statement is PartiQLExists ? "Select" : StatementVerb(statement)), statement.Table, select?.Index, new RequestedItems
        {
            Items = [(statement as PartiQLInsert)?.Item],
            Comparisons = statement.Equalities.Select(e => new KeyComparison(e.Attribute, KeyOperator.Equal, "=", [e.Value])).ToList(),
            Attributes = Named(statement.Where)
                .Concat(Named((statement as PartiQLUpdate)?.Update))
                .Concat(select?.Projection?.Select(p => p.Path.AttributeName) ?? []),
            Select = select is null ? null : select.Projection is null ? "ALL_ATTRIBUTES" : "SPECIFIC_ATTRIBUTES",
            ReturnConsumedCapacity = returnConsumedCapacity,
            EnclosingOperation = enclosingOperation,
            Statement = select,
        });
    }

    private static IEnumerable<string> Named(IReadOnlyList<DocumentPath>? projection, List<string>? attributesToGet) =>
        projection?.Select(path => path.AttributeName) ?? attributesToGet ?? [];

    private static IEnumerable<string> Named(ExpressionCondition? condition) => condition is null ? [] : FilterAttributes(condition);

    /// <summary>The attributes an update changes, and those it reads.</summary>
    private static IEnumerable<string> Named(UpdateProgram? update)
    {
        static IEnumerable<string> Read(SetOperand? operand) => operand switch
        {
            PathSetOperand path => [path.Path.AttributeName],
            IfNotExistsOperand either => [either.Path.AttributeName, .. Read(either.Fallback)],
            ListAppendOperand append => [.. Read(append.First), .. Read(append.Second)],
            GroupSetOperand group => [.. Read(group.Value.Left), .. Read(group.Value.Right)],
            _ => [],
        };

        return update is null
            ? []
            : update.Actions.SelectMany(action => action is SetAction set
                ? [set.Path.AttributeName, .. Read(set.Value.Left), .. Read(set.Value.Right)]
                : new[] { action.Path.AttributeName });
    }

    /// <summary>The tags of a request, as condition keys.</summary>
    private static Action<IamRequestContext> Tagging(IEnumerable<Tag>? tags) => context =>
        context.SetRequestTags((tags ?? []).Select(tag => new KeyValuePair<string, string>(tag.Key ?? "", tag.Value ?? "")));

    /// <summary>A key's value as a condition key has it; <see langword="null"/> for a value no key can have.</summary>
    private static string? KeyText(DynamoValue? value) => value?.Type switch
    {
        DynamoType.S => value.S,
        DynamoType.N => value.N,
        DynamoType.B => Convert.ToBase64String(value.B),
        _ => null,
    };

    /// <summary>Refuses a policy that names a user or role that isn't there.</summary>
    private void CheckPolicyPrincipals(string policy, string resourceArn)
    {
        if (_cloud.Iam.Principals.RefusesMissing(policy, resourceArn))
        {
            throw DynamoDbErrors.Validation("One or more parameter values were invalid: Invalid principal in policy document.");
        }
    }
}
