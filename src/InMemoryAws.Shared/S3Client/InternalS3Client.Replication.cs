using System.Globalization;
using System.Net;
using System.Xml.Linq;
using InMemoryAws.Iam;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// Replication: a bucket's replication configuration, and copying each new version (and, where a
/// rule says so, each delete marker) a rule selects into the rule's destination bucket.
/// </summary>
/// <remarks>
/// Replication happens as the version is written, so a replica is readable as soon as the write
/// returns, and the source version reports <c>COMPLETED</c> (or <c>FAILED</c>, when the destination
/// is gone or no longer versioned) from the start. A replica keeps its source's version id, ETag,
/// metadata, tags, ACL and Object Lock retention and legal hold, reports <c>REPLICA</c>, and is not
/// replicated again. A version encrypted with a KMS key is selected only by a rule that opts in with
/// <c>SseKmsEncryptedObjects</c>; its replica keeps the source's key (the cloud models no KMS). Objects written before
/// a rule are never copied (that is S3 Batch Replication's work), and deleting a version by id is
/// never replicated. S3 acts with the configuration's role: when the cloud has it, its policies (and the
/// destination's) must let it read the source and write the destination, or the version reports
/// <c>FAILED</c>. A role the cloud doesn't have can do both.
/// </remarks>
internal sealed partial class InternalS3Client
{
    /// <summary>
    /// Sets the bucket's replication configuration, validated as S3 validates it: first the schema
    /// (<c>MalformedXML</c>: enumerations, required members, a <c>Filter</c> naming one of its
    /// choices), then the bucket (versioned), the role (an ARN), each rule
    /// (<see cref="ValidateReplicationRule"/>), unique priorities and IDs, rule-level prefixes that
    /// don't overlap, and each destination (exists, versioned, owned by the account it names).
    /// </summary>
    public override PutBucketReplicationOutput PutBucketReplication(PutBucketReplicationRequest request)
    {
        var configuration = request.ReplicationConfiguration;
        if (configuration?.Rules is not { Count: > 0 } rules || string.IsNullOrEmpty(configuration.Role))
        {
            throw S3Errors.MalformedXml();
        }

        CheckReplicationDocument(Request?.LoadXml());
        foreach (var rule in rules)
        {
            CheckReplicationRuleSchema(rule);
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            if (!bucket.VersioningEnabled)
            {
                throw S3Errors.InvalidRequest("Versioning must be 'Enabled' on the bucket to apply a replication configuration");
            }

            if (!IsRoleArn(configuration.Role!))
            {
                throw S3Errors.InvalidArgument("Invalid Role specified in replication configuration");
            }

            foreach (var rule in rules)
            {
                ValidateReplicationRule(rule);
            }

            var priorities = new HashSet<int>();
            foreach (var rule in rules)
            {
                if (rule.Priority is { } priority && !priorities.Add(priority))
                {
                    throw S3Errors.InvalidRequest($"Found duplicate priority {priority.ToString(CultureInfo.InvariantCulture)}.");
                }
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in rules)
            {
                if (rule.ID is { } id && !ids.Add(id))
                {
                    throw S3Errors.InvalidArgument("Rule Id must be unique");
                }
            }

            CheckOverlappingPrefixes(rules);

            foreach (var rule in rules)
            {
                var destination = DestinationBucket(rule) ?? throw S3Errors.InvalidRequest("Destination bucket must exist.");
                if (!destination.VersioningEnabled)
                {
                    throw S3Errors.InvalidRequest("Destination bucket must have versioning enabled.");
                }

                if (rule.Destination!.Account is { } account && !string.Equals(account, _cloud.CurrentAccountId, StringComparison.Ordinal))
                {
                    throw S3Errors.InvalidArgument("The destination bucket owner is different from the one specified in Account", "Account", account);
                }
            }

            bucket.Replication = configuration;
            return new PutBucketReplicationOutput();
        }
    }

    public override GetBucketReplicationOutput GetBucketReplication(GetBucketReplicationRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return new GetBucketReplicationOutput
            {
                ReplicationConfiguration = bucket.Replication
                    ?? throw new S3Exception(
                        "ReplicationConfigurationNotFoundError",
                        "The replication configuration was not found",
                        HttpStatusCode.NotFound,
                        ("BucketName", bucket.Name)),
            };
        }
    }

    public override DeleteBucketReplicationOutput DeleteBucketReplication(DeleteBucketReplicationRequest request)
    {
        lock (Store.Gate)
        {
            GetBucket(request.Bucket).Replication = null;
            return new DeleteBucketReplicationOutput();
        }
    }

    /// <summary>
    /// Replicates a version just written to <paramref name="bucket"/>: copies it to the destination of
    /// each rule that selects it (the highest-priority rule per destination), and records the outcome
    /// on the version. A replica, or a version no rule selects, is left alone.
    /// </summary>
    private void ReplicateWrite(S3Bucket bucket, S3ObjectVersion version)
    {
        if (version.ReplicationStatus == "REPLICA")
        {
            return;
        }

        var selected = SelectingRules(bucket, version);
        if (selected.Count == 0)
        {
            return;
        }

        var completed = true;
        var role = ReplicationRole(bucket);
        foreach (var rule in selected)
        {
            var destination = DestinationBucket(rule);
            if (destination is null || !destination.VersioningEnabled
                || !Permits(role, "GetObjectVersionForReplication", bucket, version) || !Permits(role, "ReplicateObject", destination, version))
            {
                completed = false;
                continue;
            }

            var replica = version.With(version.Key, version.VersionId, version.LastModified);
            if (rule.Destination?.StorageClass is { } storageClass)
            {
                replica = WithStorageClass(replica, storageClass);
            }

            replica.ReplicationStatus = "REPLICA";
            replica.Acl = version.Acl is null ? null : [.. version.Acl];
            replica.RetentionMode = version.RetentionMode;
            replica.RetainUntil = version.RetainUntil;
            replica.LegalHold = version.LegalHold;
            if (version.Tags.Count > 0 && !PermitsTags(role, bucket, destination, version))
            {
                replica.Tags = [];
            }

            destination.Add(replica);
        }

        version.ReplicationStatus = completed ? "COMPLETED" : "FAILED";
    }

    /// <summary>
    /// Copies an ACL change on a replicated source version to its replicas. A change made on a replica
    /// stays there: replicas are never replicated.
    /// </summary>
    private void ReplicateAcl(S3Bucket bucket, S3ObjectVersion version)
    {
        if (version.ReplicationStatus != "COMPLETED")
        {
            return;
        }

        foreach (var rule in SelectingRules(bucket, version))
        {
            if (DestinationBucket(rule)?.Version(version.Key, version.VersionId) is { ReplicationStatus: "REPLICA" } replica)
            {
                replica.Acl = version.Acl is null ? null : [.. version.Acl];
            }
        }
    }

    /// <summary>
    /// Copies a tag change (PutObjectTagging, DeleteObjectTagging) on a replicated source version to its
    /// replicas, as S3 replicates tag changes; a change made on a replica stays there.
    /// </summary>
    private void ReplicateTags(S3Bucket bucket, S3ObjectVersion version)
    {
        if (version.ReplicationStatus != "COMPLETED")
        {
            return;
        }

        var role = ReplicationRole(bucket);
        foreach (var rule in SelectingRules(bucket, version))
        {
            if (DestinationBucket(rule) is { } destination
                && destination.Version(version.Key, version.VersionId) is { ReplicationStatus: "REPLICA" } replica
                && PermitsTags(role, bucket, destination, version))
            {
                replica.Tags = [.. version.Tags.Select(t => new Tag { Key = t.Key, Value = t.Value })];
            }
        }
    }

    /// <summary>
    /// Replicates a delete marker just created in <paramref name="bucket"/>, to the destination of each
    /// rule that selects its key and replicates delete markers. Rules filtered on tags never do.
    /// </summary>
    private void ReplicateDeleteMarker(S3Bucket bucket, S3ObjectVersion marker)
    {
        foreach (var rule in SelectingRules(bucket, marker))
        {
            var replicatesMarkers = rule.Filter is null && rule.DeleteMarkerReplication is null
                ? true
                : rule.DeleteMarkerReplication?.Status == "Enabled";
            if (replicatesMarkers && !HasTagFilter(rule) && DestinationBucket(rule) is { VersioningEnabled: true } destination
                && Permits(ReplicationRole(bucket), "ReplicateDelete", destination, marker))
            {
                var replica = marker.With(marker.Key, marker.VersionId, marker.LastModified);
                replica.ReplicationStatus = "REPLICA";
                destination.Add(replica);
            }
        }
    }

    /// <summary>What S3 may do with the role the bucket's replication names; <see langword="null"/> when the cloud has no such role.</summary>
    private CallerAccess? ReplicationRole(S3Bucket bucket) =>
        ServiceRole.Assume(_cloud, bucket.Replication!.Role!, "s3.amazonaws.com", bucket.Arn, bucket.Region);

    private static bool Permits(CallerAccess? role, string action, S3Bucket bucket, S3ObjectVersion version) =>
        role?.Refusal("s3:" + action, $"{bucket.Arn}/{version.Key}", bucket.Policy) is null;

    /// <summary>Whether the role may copy an object's tags, which S3 leaves behind when it may not.</summary>
    private static bool PermitsTags(CallerAccess? role, S3Bucket source, S3Bucket destination, S3ObjectVersion version) =>
        Permits(role, "GetObjectVersionTagging", source, version) && Permits(role, "ReplicateTags", destination, version);

    /// <summary>The enabled rules that select <paramref name="version"/>, the highest-priority one per destination.</summary>
    private static List<ReplicationRule> SelectingRules(S3Bucket bucket, S3ObjectVersion version)
    {
        if (bucket.Replication?.Rules is not { } rules)
        {
            return [];
        }

        return [.. rules
            .Where(r => r.Status == "Enabled" && Selects(r, version)
                && (!IsSseKms(version) || r.SourceSelectionCriteria?.SseKmsEncryptedObjects?.Status == "Enabled"))
            .GroupBy(r => r.Destination?.Bucket, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(r => r.Priority ?? 0).First())];
    }

    /// <summary>Whether a rule's filter (or, in the first schema, its prefix) selects the version's key and tags.</summary>
    private static bool Selects(ReplicationRule rule, S3ObjectVersion version)
    {
        var filter = rule.Filter;
        var prefix = filter is null ? rule.Prefix : filter.Prefix ?? filter.And?.Prefix;
        if (!string.IsNullOrEmpty(prefix) && !version.Key.StartsWith(prefix!, StringComparison.Ordinal))
        {
            return false;
        }

        var tags = filter?.Tag is { } tag ? [tag] : filter?.And?.Tags ?? [];
        return tags.TrueForAll(t => version.Tags.Exists(v => v.Key == t.Key && v.Value == t.Value));
    }

    /// <summary>
    /// Whether a version is encrypted with a KMS key, which replication skips unless a rule opts in
    /// with <c>SourceSelectionCriteria.SseKmsEncryptedObjects</c>.
    /// </summary>
    private static bool IsSseKms(S3ObjectVersion version) =>
        version.ServerSideEncryption is "aws:kms" or "aws:kms:dsse";

    private static bool HasTagFilter(ReplicationRule rule) =>
        rule.Filter?.Tag is not null || rule.Filter?.And?.Tags is { Count: > 0 };

    /// <summary>The bucket a rule's destination ARN names, if it exists.</summary>
    private S3Bucket? DestinationBucket(ReplicationRule rule)
    {
        const string prefix = "arn:aws:s3:::";
        var arn = rule.Destination?.Bucket;
        return arn is not null && arn.StartsWith(prefix, StringComparison.Ordinal)
            && Store.Buckets.TryGetValue(arn.Substring(prefix.Length), out var bucket)
            ? bucket
            : null;
    }

    /// <summary>
    /// What S3's schema refuses as <c>MalformedXML</c> in a rule, before anything else is checked:
    /// a status outside its enumeration, a missing destination, a rule with both a rule-level
    /// <c>Prefix</c> and a <c>Filter</c>, a <c>Filter</c> naming more than one of its choices, and
    /// <c>Metrics</c> or <c>ReplicationTime</c> without their required members.
    /// </summary>
    private static void CheckReplicationRuleSchema(ReplicationRule rule)
    {
        static bool IsStatus(string? status) => status is "Enabled" or "Disabled";
        var filter = rule.Filter;
        var destination = rule.Destination;
        var time = destination?.ReplicationTime;
        var metrics = destination?.Metrics;
        var selection = rule.SourceSelectionCriteria;
        if (!IsStatus(rule.Status)
            || destination?.Bucket is null
            || (rule.Prefix is not null && filter is not null)
            || (filter is not null && (filter.Prefix is null ? 0 : 1) + (filter.Tag is null ? 0 : 1) + (filter.And is null ? 0 : 1) > 1)
            || (rule.DeleteMarkerReplication is { } markers && !IsStatus(markers.Status))
            || (rule.ExistingObjectReplication is { } existing && !IsStatus(existing.Status))
            || (selection?.SseKmsEncryptedObjects is { } sseKms && !IsStatus(sseKms.Status))
            || (selection?.ReplicaModifications is { } replicaModifications && !IsStatus(replicaModifications.Status))
            || (metrics is not null && (!IsStatus(metrics.Status) || metrics.EventThreshold is { Minutes: null }))
            || (time is not null && (!IsStatus(time.Status) || time.Time?.Minutes is null))
            || (destination.AccessControlTranslation is { } translation && translation.Owner != "Destination")
            || destination.StorageClass is "OUTPOSTS" or "EXPRESS_ONEZONE")
        {
            // The schema's destination storage classes leave out the ones no replica can be kept in.
            throw S3Errors.MalformedXml();
        }
    }

    /// <summary>
    /// What S3 refuses in the replication document itself, which the request model can't hold: a
    /// rule's <c>Filter</c> holds at most one <c>Prefix</c> and one <c>Tag</c>, and an <c>And</c> at
    /// most one <c>Prefix</c>. Null (a request that didn't come over HTTP) checks nothing.
    /// </summary>
    private static void CheckReplicationDocument(XElement? root)
    {
        foreach (var rule in root?.Elements().Where(e => e.Name.LocalName == "Rule") ?? [])
        {
            foreach (var filter in rule.Elements().Where(e => e.Name.LocalName == "Filter"))
            {
                if (CountChildren(filter, "Prefix") > 1 || CountChildren(filter, "Tag") > 1)
                {
                    throw S3Errors.MalformedXml();
                }

                foreach (var and in filter.Elements().Where(e => e.Name.LocalName == "And"))
                {
                    if (CountChildren(and, "Prefix") > 1)
                    {
                        throw S3Errors.InvalidRequest("An And operator may only contain one 'Prefix'.");
                    }
                }
            }
        }

        static int CountChildren(XElement element, string localName) => element.Elements().Count(e => e.Name.LocalName == localName);
    }

    /// <summary>A replication role is an IAM role ARN, not a role's name.</summary>
    private static bool IsRoleArn(string role)
    {
        var parts = role.Split(':');
        return parts.Length == 6 && parts[0] == "arn" && parts[1].Length > 0 && parts[2] == "iam"
            && parts[5].StartsWith("role/", StringComparison.Ordinal) && parts[5].Length > "role/".Length;
    }

    /// <summary>Checks a rule's values as S3 does, once its schema is valid.</summary>
    private static void ValidateReplicationRule(ReplicationRule rule)
    {
        if (rule.ID is { } id && !IsValidReplicationRuleId(id))
        {
            throw S3Errors.InvalidArgument(
                "The specified replication rule Id is not valid. A rule Id must contain only ASCII characters and at least one " +
                "non-whitespace character, and must not contain ASCII control characters.");
        }

        var filterTags = rule.Filter?.Tag is { } tag ? [tag] : rule.Filter?.And?.Tags ?? [];
        if (filterTags.Exists(t => string.IsNullOrEmpty(t.Key)))
        {
            throw S3Errors.InvalidRequest("Tag key cannot be empty.");
        }

        if (rule.Filter is not null && rule.DeleteMarkerReplication is null)
        {
            throw S3Errors.InvalidRequest(
                "DeleteMarkerReplication must be specified for this version of Cross Region Replication configuration schema. " +
                "Please refer to S3 Developer Guide for more information.");
        }

        if (rule.Filter is not null && rule.Priority is null)
        {
            throw S3Errors.InvalidRequest(
                "Priority must be specified for this version of Cross Region Replication configuration schema. " +
                "Please refer to S3 Developer Guide for more information.");
        }

        if (rule.Priority < 0)
        {
            throw S3Errors.InvalidRequest("Priority must be between 0 and 2147483647.");
        }

        if (HasTagFilter(rule) && rule.DeleteMarkerReplication?.Status == "Enabled")
        {
            throw S3Errors.InvalidRequest(
                "Delete marker replication is not supported if any Tag filter is specified. " +
                "Please refer to S3 Developer Guide for more information.");
        }

        var destination = rule.Destination!;
        if (!destination.Bucket!.StartsWith("arn:aws:s3:::", StringComparison.Ordinal))
        {
            throw S3Errors.InvalidArgument("Invalid bucket ARN.");
        }

        if (destination.Bucket.Length == "arn:aws:s3:::".Length)
        {
            throw S3Errors.InvalidArgument("Failed to parse bucket ARN");
        }

        if (destination.Account is { } account && string.IsNullOrWhiteSpace(account))
        {
            throw S3Errors.InvalidArgument("Account must contain a valid AccountId", "Account", account);
        }

        if (destination.AccessControlTranslation is not null && destination.Account is null)
        {
            throw S3Errors.InvalidRequest("Account must be specified if the Owner in AccessControlTranslation has a value");
        }

        if (rule.SourceSelectionCriteria?.SseKmsEncryptedObjects?.Status == "Enabled"
            && string.IsNullOrEmpty(destination.EncryptionConfiguration?.ReplicaKmsKeyID))
        {
            throw S3Errors.InvalidRequest(
                "ReplicaKmsKeyID or UseSourceMultiRegionKey must be specified in EncryptionConfiguration when SseKmsEncryptedObjects is enabled.");
        }

        var time = destination.ReplicationTime;
        var metrics = destination.Metrics;
        if (time is not null && metrics is null)
        {
            throw S3Errors.InvalidRequest("Replication destination must contain both ReplicationTime and Metrics or neither.");
        }

        if (metrics?.EventThreshold is not null && time?.Status != "Enabled")
        {
            throw S3Errors.InvalidArgument("Metrics cannot contain an event threshold when ReplicationTime is not specified or Disabled");
        }

        if (metrics?.EventThreshold is { Minutes: { } thresholdMinutes } && thresholdMinutes != 15)
        {
            throw S3Errors.InvalidArgument("Invalid event threshold minute value");
        }

        if (time?.Time is { Minutes: { } timeMinutes } && timeMinutes != 15)
        {
            throw S3Errors.InvalidArgument("Invalid time minute value");
        }

        // Replication Time Control needs metrics; metrics alone, beside a disabled RTC, are fine.
        if (time?.Status == "Enabled" && metrics!.Status != "Enabled")
        {
            throw S3Errors.InvalidArgument("ReplicationTime and ReplicationMetrics should have the same status");
        }

        if (time?.Status == "Enabled" && metrics!.EventThreshold is null)
        {
            throw S3Errors.InvalidArgument("ReplicationMetrics must contain an event threshold");
        }
    }

    /// <summary>A rule ID is ASCII, has a non-whitespace character and no control characters.</summary>
    private static bool IsValidReplicationRuleId(string id) =>
        id.Any(c => !char.IsWhiteSpace(c)) && id.All(c => c is >= ' ' and < (char)0x7F);

    /// <summary>
    /// Rules of the first schema (a rule-level <c>Prefix</c>, no <c>Filter</c>) have no priority to
    /// settle an overlap, so their prefixes must not overlap.
    /// </summary>
    private static void CheckOverlappingPrefixes(List<ReplicationRule> rules)
    {
        var v1 = rules.Where(r => r.Filter is null).ToList();
        for (var i = 0; i < v1.Count; i++)
        {
            for (var j = i + 1; j < v1.Count; j++)
            {
                var first = v1[i].Prefix ?? "";
                var second = v1[j].Prefix ?? "";
                if (first.StartsWith(second, StringComparison.Ordinal) || second.StartsWith(first, StringComparison.Ordinal))
                {
                    throw S3Errors.InvalidRequest($"Found overlapping prefixes '{first}' and '{second}'");
                }
            }
        }
    }

    /// <summary>A replica stored in the storage class its rule's destination names.</summary>
    private static S3ObjectVersion WithStorageClass(S3ObjectVersion replica, string storageClass) => new()
    {
        Key = replica.Key,
        VersionId = replica.VersionId,
        IsDeleteMarker = replica.IsDeleteMarker,
        Data = replica.Data,
        ETag = replica.ETag,
        LastModified = replica.LastModified,
        ContentType = replica.ContentType,
        ContentEncoding = replica.ContentEncoding,
        ContentDisposition = replica.ContentDisposition,
        ContentLanguage = replica.ContentLanguage,
        CacheControl = replica.CacheControl,
        Expires = replica.Expires,
        WebsiteRedirectLocation = replica.WebsiteRedirectLocation,
        Metadata = replica.Metadata,
        StorageClass = storageClass,
        ServerSideEncryption = replica.ServerSideEncryption,
        SseKmsKeyId = replica.SseKmsKeyId,
        BucketKeyEnabled = replica.BucketKeyEnabled,
        SseCustomerKeyMd5 = replica.SseCustomerKeyMd5,
        ChecksumAlgorithm = replica.ChecksumAlgorithm,
        Checksum = replica.Checksum,
        ChecksumType = replica.ChecksumType,
        Parts = replica.Parts,
        InitiationOrder = replica.InitiationOrder,
        Tags = replica.Tags,
        OwnerId = replica.OwnerId,
        ReplicationStatus = replica.ReplicationStatus,
    };
}
