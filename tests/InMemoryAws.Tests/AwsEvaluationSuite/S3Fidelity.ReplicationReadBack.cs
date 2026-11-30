using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the replication validation ports share: a bucket's replication rules as boto3 reads them back
/// (Python <c>repr</c> of the rule, filter and destination dicts), the configuration or none, and
/// configurations the .NET SDK can't express, sent as raw XML.
/// </summary>
internal static class ReplicationReadBack
{
    /// <summary>
    /// <c>_rules(s3, bucket)</c>: the bucket's replication rules, or null when it has no replication
    /// configuration (<see cref="S3Fidelity.ReplicationOrNone"/>).
    /// </summary>
    public static async Task<List<ReplicationRule>?> Rules(FidelityContext ctx, IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.ReplicationOrNone(ctx, s3, bucket))?.Rules;

    /// <summary>
    /// <c>_refusal(lambda: s3.get_bucket_replication(Bucket=bucket))</c>: the (code, message) of
    /// GetBucketReplication's refusal, read off the wire.
    /// </summary>
    public static async Task<(string? Code, string? Message)> GetRefusal(FidelityContext ctx, string bucket)
    {
        var error = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?replication", "expected a refusal, but GetBucketReplication succeeded");
        return (error.Code, error.Message);
    }

    /// <summary>
    /// PutBucketReplication with a configuration document the .NET SDK's model can't express (two
    /// <c>Prefix</c> elements, <c>Prefix</c> beside <c>Tag</c> outside <c>And</c>), sent over raw
    /// HTTP; returns S3's (code, message), and (null, null) on success.
    /// </summary>
    public static async Task<(string? Code, string? Message)> RawPut(FidelityContext ctx, string bucket, string configurationXml)
    {
        var (status, code, message) = await S3Fidelity.Raw(ctx, "PUT", $"{bucket}?replication", configurationXml);
        return status < 300 ? (null, null) : (code, message);
    }

    /// <summary>A <c>ReplicationConfiguration</c> document of one role and the given rule elements.</summary>
    public static string ConfigurationXml(string role, params string[] rules) =>
        "<ReplicationConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">" +
        $"<Role>{Escape(role)}</Role>" + string.Concat(rules) + "</ReplicationConfiguration>";

    public static string Escape(string value) => System.Security.SecurityElement.Escape(value) ?? value;

    /// <summary>A list of rules as Python's <c>repr</c> shows boto3's list of rule dicts.</summary>
    public static string RulesRepr(IEnumerable<ReplicationRule>? rules) =>
        rules is null ? "None" : "[" + string.Join(", ", rules.Select(RuleRepr)) + "]";

    /// <summary>A rule as boto3 reads it back, as Python's <c>repr</c> shows it (members in S3's order).</summary>
    public static string RuleRepr(ReplicationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var parts = new List<string>();
        if (rule.Id is not null)
        {
            parts.Add($"'ID': {Py.Repr(rule.Id)}");
        }

        if (rule.Priority is { } priority)
        {
            parts.Add($"'Priority': {Py.Repr(priority)}");
        }

#pragma warning disable CS0618 // The V1 schema's rule-level Prefix is read back as boto3 reads it.
        if (rule.Prefix is not null)
        {
            parts.Add($"'Prefix': {Py.Repr(rule.Prefix)}");
        }
#pragma warning restore CS0618

        if (rule.Filter is not null)
        {
            parts.Add($"'Filter': {FilterRepr(rule.Filter)}");
        }

        if (rule.Status is not null)
        {
            parts.Add($"'Status': {Py.Repr(rule.Status.Value)}");
        }

        if (rule.SourceSelectionCriteria is { } criteria)
        {
            var members = new List<string>();
            if (criteria.SseKmsEncryptedObjects is { } kms)
            {
                members.Add($"'SseKmsEncryptedObjects': {{'Status': {Py.Repr(kms.SseKmsEncryptedObjectsStatus?.Value)}}}");
            }

            if (criteria.ReplicaModifications is { } modifications)
            {
                members.Add($"'ReplicaModifications': {{'Status': {Py.Repr(modifications.Status?.Value)}}}");
            }

            parts.Add("'SourceSelectionCriteria': {" + string.Join(", ", members) + "}");
        }

        if (rule.ExistingObjectReplication is { } existing)
        {
            parts.Add($"'ExistingObjectReplication': {{'Status': {Py.Repr(existing.Status?.Value)}}}");
        }

        if (rule.Destination is not null)
        {
            parts.Add($"'Destination': {DestinationRepr(rule.Destination)}");
        }

        if (rule.DeleteMarkerReplication is { } markers)
        {
            parts.Add($"'DeleteMarkerReplication': {{'Status': {Py.Repr(markers.Status?.Value)}}}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    /// <summary>A rule filter as boto3 reads it back, as Python's <c>repr</c> shows it.</summary>
    public static string FilterRepr(ReplicationRuleFilter? filter)
    {
        if (filter is null)
        {
            return "None";
        }

        var parts = new List<string>();
        if (filter.Prefix is not null)
        {
            parts.Add($"'Prefix': {Py.Repr(filter.Prefix)}");
        }

        if (filter.Tag is not null)
        {
            parts.Add($"'Tag': {TagRepr(filter.Tag)}");
        }

        if (filter.And is not null)
        {
            parts.Add($"'And': {AndRepr(filter.And)}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    /// <summary>An <c>And</c> operator as boto3 reads it back.</summary>
    public static string AndRepr(ReplicationRuleAndOperator and)
    {
        ArgumentNullException.ThrowIfNull(and);
        var parts = new List<string>();
        if (and.Prefix is not null)
        {
            parts.Add($"'Prefix': {Py.Repr(and.Prefix)}");
        }

        if (and.Tags is { Count: > 0 })
        {
            parts.Add($"'Tags': {TagsRepr(and.Tags)}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    public static string TagRepr(Tag tag) => $"{{'Key': {Py.Repr(tag?.Key)}, 'Value': {Py.Repr(tag?.Value)}}}";

    public static string TagsRepr(IEnumerable<Tag>? tags) => "[" + string.Join(", ", (tags ?? []).Select(TagRepr)) + "]";

    /// <summary>A destination as boto3 reads it back, as Python's <c>repr</c> shows it.</summary>
    public static string DestinationRepr(ReplicationDestination? destination)
    {
        if (destination is null)
        {
            return "None";
        }

        var parts = new List<string> { $"'Bucket': {Py.Repr(destination.BucketArn)}" };
        if (destination.AccountId is not null)
        {
            parts.Add($"'Account': {Py.Repr(destination.AccountId)}");
        }

        if (destination.StorageClass is not null)
        {
            parts.Add($"'StorageClass': {Py.Repr(destination.StorageClass.Value)}");
        }

        if (destination.AccessControlTranslation is not null)
        {
            parts.Add($"'AccessControlTranslation': {{'Owner': {Py.Repr(destination.AccessControlTranslation.Owner?.Value)}}}");
        }

        if (destination.EncryptionConfiguration is not null)
        {
            parts.Add($"'EncryptionConfiguration': {{'ReplicaKmsKeyID': {Py.Repr(destination.EncryptionConfiguration.ReplicaKmsKeyID)}}}");
        }

        if (destination.ReplicationTime is { } time)
        {
            parts.Add($"'ReplicationTime': {{'Status': {Py.Repr(time.Status?.Value)}, 'Time': {MinutesRepr(time.Time)}}}");
        }

        if (destination.Metrics is { } metrics)
        {
            var members = new List<string> { $"'Status': {Py.Repr(metrics.Status?.Value)}" };
            if (metrics.EventThreshold is not null)
            {
                members.Add($"'EventThreshold': {MinutesRepr(metrics.EventThreshold)}");
            }

            parts.Add("'Metrics': {" + string.Join(", ", members) + "}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    private static string MinutesRepr(ReplicationTimeValue? value) =>
        value is null ? "None" : value.Minutes is { } minutes ? $"{{'Minutes': {Py.Repr(minutes)}}}" : "{}";
}
