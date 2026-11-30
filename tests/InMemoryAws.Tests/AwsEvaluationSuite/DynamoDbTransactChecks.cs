using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the transaction checks compare: cancellation reasons as boto3 hands them back, and a
/// table's items by partition key (their <c>_stored</c> over every Scan page).
/// </summary>
public static class DynamoDbTransactChecks
{
    /// <summary><c>exc.response["CancellationReasons"]</c> as boto3 hands it back: each reason with only the members present.</summary>
    public static List<Dictionary<string, object?>>? BotoReasons(this AwsError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.CancellationReasons()?.Select(BotoReason).ToList();
    }

    /// <summary>A cancellation reason as boto3 hands it back: <c>{"Item": ..., "Code": ..., "Message": ...}</c>, absent members left out.</summary>
    public static Dictionary<string, object?> BotoReason(CancellationReason reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (reason.Item is not null)
        {
            result["Item"] = reason.Item;
        }

        if (reason.Code is not null)
        {
            result["Code"] = reason.Code;
        }

        if (reason.Message is not null)
        {
            result["Message"] = reason.Message;
        }

        return result;
    }

    /// <summary>
    /// A reason as a check writes it: <c>{"Code": code}</c>, plus <c>"Message"</c> and <c>"Item"</c>
    /// when given, to compare with <see cref="BotoReason"/> through <see cref="Py.Equal"/>.
    /// </summary>
    public static Dictionary<string, object?> Reason(string code, string? message = null, Dictionary<string, AttributeValue>? item = null)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (item is not null)
        {
            result["Item"] = item;
        }

        result["Code"] = code;
        if (message is not null)
        {
            result["Message"] = message;
        }

        return result;
    }

    /// <summary>
    /// The checks' <c>_stored</c>: every item in <paramref name="table"/> by its string partition key
    /// <paramref name="keyName"/>, read strongly consistent across all Scan pages.
    /// </summary>
    public static async Task<Dictionary<string, Dictionary<string, AttributeValue>>> StoredByKey(
        IAmazonDynamoDB ddb, string table, string keyName = "pk")
    {
        var found = new Dictionary<string, Dictionary<string, AttributeValue>>(StringComparer.Ordinal);
        foreach (var item in (await SeededTable.ScanAll(ddb, table)).Items)
        {
            found[item[keyName].S] = item;
        }

        return found;
    }
}
