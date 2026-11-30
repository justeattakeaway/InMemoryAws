using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the item-level checks (UpdateItem's update and condition expressions) repeat in their own
/// helpers: the one-key on-demand table, its <c>_until_active</c> wait and <c>_drop_table</c>
/// cleanup, the <c>_refusal</c> that catches a <c>ClientError</c>, a consistent read, and comparing
/// sets without regard to member order.
/// </summary>
public static partial class DynamoDbItemChecks
{
    /// <summary><c>("ConditionalCheckFailedException", "The conditional request failed")</c>.</summary>
    public static readonly (string Code, string Message) ConditionFailed =
        ("ConditionalCheckFailedException", "The conditional request failed");

    /// <summary>The refusal of an update action whose stored operand has the wrong type.</summary>
    public const string IncorrectOperandType = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// <c>ddb.create_table(TableName=table, AttributeDefinitions=[{keyName: S}], KeySchema=[{keyName: HASH}],
    /// BillingMode="PAY_PER_REQUEST", Tags=[{"Key": "sim2real", "Value": check}])</c>.
    /// </summary>
    public static Task<CreateTableResponse> CreateKeyedTable(this IAmazonDynamoDB ddb, string table, string keyName, string check)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition(keyName, ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement(keyName, KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = check }],
        });
    }

    /// <summary>
    /// The checks' <c>_until_active</c>: DescribeTable every <paramref name="intervalSeconds"/> until the
    /// table is ACTIVE, failing with <paramref name="timedOut"/>(last status) once
    /// <paramref name="timeoutSeconds"/> have passed.
    /// </summary>
    public static async Task UntilActive(
        this IAmazonDynamoDB ddb,
        string table,
        double timeoutSeconds,
        Func<string?, string> timedOut,
        double intervalSeconds = 2)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(timedOut);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
        while (true)
        {
            var status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            if (status == "ACTIVE")
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(timedOut(status));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    /// <summary>
    /// The checks' <c>_drop_table</c> cleanup: DeleteTable, where <c>ResourceNotFoundException</c> means
    /// it is already gone, then (when <paramref name="waitMaxAttempts"/> is set) the
    /// <c>table_not_exists</c> waiter with a 2-second delay.
    /// </summary>
    public static Func<Task> DropTable(IAmazonDynamoDB ddb, string table, int waitMaxAttempts = 0) => async () =>
    {
        try
        {
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        if (waitMaxAttempts > 0)
        {
            await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: waitMaxAttempts);
        }
    };

    /// <summary><c>ddb.get_item(TableName=table, Key=key, ConsistentRead=True).get("Item")</c>.</summary>
    public static async Task<Dictionary<string, AttributeValue>?> ConsistentItem(
        this IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = key, ConsistentRead = true })).Item;
    }

    /// <summary>
    /// The checks' <c>_refusal</c>: the error <paramref name="call"/> raises. A call that succeeds fails
    /// the check with <paramref name="accepted"/>(the answer's repr).
    /// </summary>
    public static async Task<AwsError> Refusal<T>(Func<Task<T>> call, Func<string, string> accepted)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(accepted);
        var (answer, error) = await FidelityContext.Capture(call);
        return error ?? throw Fail(accepted(Py.Repr(Answer(answer))));
    }

    /// <summary><c>(code, message)</c> of a refusal: <c>exc.response["Error"]["Code"], ...["Message"]</c>.</summary>
    public static (string? Code, string? Message) CodeAndMessage(this AwsError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return (error.Code, error.Message);
    }

    /// <summary><c>exc.response.get("Item")</c>: the old item a failed condition hands back with <c>ALL_OLD</c>.</summary>
    public static Dictionary<string, AttributeValue>? OldItem(this AwsError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return (error.Exception as ConditionalCheckFailedException)?.Item;
    }

    /// <summary>Python's <c>sorted()</c> of a binary set's members: bytes in unsigned lexicographic order.</summary>
    public static List<byte[]> SortedBytes(IEnumerable<MemoryStream>? members) =>
        SortedBytes(members?.Select(m => m.ToArray()) ?? []);

    /// <summary>Python's <c>sorted()</c> of <c>bytes</c>.</summary>
    public static List<byte[]> SortedBytes(IEnumerable<byte[]> members)
    {
        var list = members.ToList();
        list.Sort((a, b) => a.AsSpan().SequenceCompareTo(b));
        return list;
    }

    /// <summary>Python's <c>sorted()</c> of <c>str</c> (code point order, which ordinal order is for these checks).</summary>
    public static List<string> Sorted(IEnumerable<string>? members)
    {
        var list = (members ?? []).ToList();
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    /// <summary>
    /// The item with the members of each top-level set sorted (strings and numbers as text, binaries
    /// by bytes), so <see cref="Py.Equal"/> compares sets without regard to order, as the checks'
    /// <c>_sorted_sets</c> and <c>_as_comparable</c> do.
    /// </summary>
    public static Dictionary<string, AttributeValue>? WithSortedSets(Dictionary<string, AttributeValue>? item)
    {
        if (item is null)
        {
            return null;
        }

        var sorted = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        foreach (var (name, value) in item)
        {
            sorted[name] = value switch
            {
                { SS: not null } => SS([.. Sorted(value.SS)]),
                { NS: not null } => NS([.. Sorted(value.NS)]),
                { BS: not null } => BS([.. SortedBytes(value.BS)]),
                _ => value,
            };
        }

        return sorted;
    }

    /// <summary>An answer as boto3 would show it: an UpdateItem response's <c>Attributes</c>, when it has any.</summary>
    private static object? Answer(object? answer) => answer switch
    {
        UpdateItemResponse { Attributes.Count: > 0 } update => new Dictionary<string, object?> { ["Attributes"] = update.Attributes },
        UpdateItemResponse => new Dictionary<string, object?>(),
        _ => answer,
    };
}
