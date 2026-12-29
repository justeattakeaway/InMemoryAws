using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the guarded-update checks do with items as Python dicts: spread one into another, and compare sets nested in them.</summary>
public static class DynamoDbItemDicts
{
    /// <summary><c>{**item, name: value, ...}</c>: a copy of the item with these attributes added or replaced.</summary>
    public static Dictionary<string, AttributeValue> Spread(
        IReadOnlyDictionary<string, AttributeValue> item, params (string Name, AttributeValue Value)[] entries)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(entries);
        var copy = new Dictionary<string, AttributeValue>(item, StringComparer.Ordinal);
        foreach (var (name, value) in entries)
        {
            copy[name] = value;
        }

        return copy;
    }

    /// <summary>
    /// The checks' <c>_canon</c>: an attribute value with set members sorted at every depth, since a
    /// set is returned in no fixed order.
    /// </summary>
    public static AttributeValue CanonicalSets(AttributeValue value) => value switch
    {
        { SS: not null } => SS([.. Sorted(value.SS)]),
        { NS: not null } => NS([.. Sorted(value.NS)]),
        { BS: not null } => BS([.. SortedBytes(value.BS)]),
        { L: not null } => L([.. value.L.Select(CanonicalSets)]),
        { M: not null } => new AttributeValue { M = CanonicalSets(value.M) },
        _ => value,
    };

    /// <summary><see cref="CanonicalSets(AttributeValue)"/> of each of an item's attributes.</summary>
    public static Dictionary<string, AttributeValue> CanonicalSets(IReadOnlyDictionary<string, AttributeValue> item) =>
        item.ToDictionary(e => e.Key, e => CanonicalSets(e.Value), StringComparer.Ordinal);
}
