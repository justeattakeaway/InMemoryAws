using Amazon.DynamoDBv2.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>Python's dict spread over items, as the checks build one item from another.</summary>
public static class DynamoDbItemSpread
{
    /// <summary><c>{**item, "name": value, ...}</c>: a copy with <paramref name="entries"/> added or replaced.</summary>
    public static Dictionary<string, AttributeValue> Plus(
        this Dictionary<string, AttributeValue> item, params (string Name, AttributeValue Value)[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var result = new Dictionary<string, AttributeValue>(item, StringComparer.Ordinal);
        foreach (var (name, value) in entries)
        {
            result[name] = value;
        }

        return result;
    }
}
