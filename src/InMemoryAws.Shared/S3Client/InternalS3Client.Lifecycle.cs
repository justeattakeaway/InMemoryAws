using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// Bucket lifecycle configuration: kept as sent once it passes S3's checks, and answered back. The
/// cloud never runs a rule (nothing expires, transitions or is aborted), but it stamps what S3 stamps
/// from the rules: <c>x-amz-expiration</c> on an object an expiration rule covers, and
/// <c>x-amz-abort-date</c>/<c>x-amz-abort-rule-id</c> on a multipart upload an
/// <c>AbortIncompleteMultipartUpload</c> rule covers.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>The value S3 answers for <c>x-amz-transition-default-minimum-object-size</c> when none was sent.</summary>
    private const string DefaultTransitionMinimumObjectSize = "all_storage_classes_128K";

    /// <summary>The values <c>x-amz-transition-default-minimum-object-size</c> may take, as S3 spells them.</summary>
    private static readonly string[] TransitionMinimumObjectSizes = [DefaultTransitionMinimumObjectSize, "varies_by_storage_class"];

    /// <summary>
    /// The storage classes a <c>Transition</c> may move objects to, in the order S3's transition
    /// waterfall allows (an object only moves down it).
    /// </summary>
    private static readonly string[] TransitionClasses =
        ["STANDARD_IA", "INTELLIGENT_TIERING", "ONEZONE_IA", "GLACIER_IR", "GLACIER", "DEEP_ARCHIVE"];

    /// <summary>The longest prefix a lifecycle rule may filter on, in UTF-8 bytes.</summary>
    private const int MaxLifecyclePrefixBytes = 1024;

    public override Task<PutBucketLifecycleConfigurationOutput> PutBucketLifecycleConfigurationAsync(PutBucketLifecycleConfigurationRequest request, CancellationToken cancellationToken)
    {
        // S3 matches the value regardless of case and stores its canonical spelling.
        var sentSize = request.TransitionDefaultMinimumObjectSize ?? DefaultTransitionMinimumObjectSize;
        var minimumSize = TransitionMinimumObjectSizes.FirstOrDefault(v => string.Equals(v, sentSize, StringComparison.OrdinalIgnoreCase))
            ?? throw S3Errors.InvalidRequest("Invalid TransitionDefaultMinimumObjectSize found: " + sentSize);

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            if (bucket.IsDirectory && request.TransitionDefaultMinimumObjectSize is not null)
            {
                throw S3Errors.NotImplemented();
            }

            CheckLifecycleDocument(Request?.LoadXml());
            var rules = request.LifecycleConfiguration?.Rules;
            if (rules is null || rules.Count is 0 or > 1000)
            {
                throw S3Errors.MalformedXml();
            }

            CheckLifecycleRules(rules);
            if (bucket.IsDirectory)
            {
                CheckDirectoryLifecycleRules(rules);
            }

            // S3 mints an ID for a rule sent without one, and keeps it.
            foreach (var rule in rules)
            {
                rule.ID ??= Convert.ToBase64String(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()));
            }

            bucket.LifecycleRules = rules;

            // A directory bucket has no storage classes to transition to, so no transition minimum.
            bucket.TransitionDefaultMinimumObjectSize = bucket.IsDirectory ? null : minimumSize;
            return Task.FromResult(new PutBucketLifecycleConfigurationOutput { TransitionDefaultMinimumObjectSize = bucket.TransitionDefaultMinimumObjectSize });
        }
    }

    public override Task<GetBucketLifecycleConfigurationOutput> GetBucketLifecycleConfigurationAsync(GetBucketLifecycleConfigurationRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var rules = bucket.LifecycleRules ?? throw NoSuchLifecycleConfiguration(bucket);
            return Task.FromResult(new GetBucketLifecycleConfigurationOutput
            {
                Rules = rules,
                TransitionDefaultMinimumObjectSize = bucket.IsDirectory ? null : bucket.TransitionDefaultMinimumObjectSize ?? DefaultTransitionMinimumObjectSize,
            });
        }
    }

    public override Task<DeleteBucketLifecycleOutput> DeleteBucketLifecycleAsync(DeleteBucketLifecycleRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            bucket.LifecycleRules = null;
            bucket.TransitionDefaultMinimumObjectSize = null;
            return Task.FromResult(new DeleteBucketLifecycleOutput());
        }
    }

    private static S3Exception NoSuchLifecycleConfiguration(S3Bucket bucket) =>
        S3Errors.NoSuchConfiguration(
            "NoSuchLifecycleConfiguration",
            bucket.IsDirectory ? "The bucket lifecycle configuration does not exist" : "The lifecycle configuration does not exist",
            bucket.Name);

    /// <summary>
    /// What a directory bucket's lifecycle can't do: its objects only expire, by age (<c>Days</c>), and
    /// its rules filter by prefix and size only. Anything else is <c>NotImplemented</c>.
    /// </summary>
    private static void CheckDirectoryLifecycleRules(List<LifecycleRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Transitions is { Count: > 0 } || rule.NoncurrentVersionTransitions is { Count: > 0 })
            {
                throw DirectoryLifecycleNotImplemented("Transition rules are not supported in S3 Express lifecycle configurations.");
            }

            if (rule.NoncurrentVersionExpiration is not null || rule.Expiration?.ExpiredObjectDeleteMarker is not null)
            {
                throw DirectoryLifecycleNotImplemented("Noncurrent version and delete marker expiration rules are not supported in S3 Express lifecycle configurations.");
            }

            if (rule.Expiration?.Date is not null)
            {
                throw DirectoryLifecycleNotImplemented("Expiration based on Date is not supported in S3 Express lifecycle configurations.");
            }

            if (HasTagFilter(rule.Filter))
            {
                throw DirectoryLifecycleNotImplemented("Tag filters are not supported in S3 Express lifecycle configurations.");
            }
        }

        static S3Exception DirectoryLifecycleNotImplemented(string message) => new("NotImplemented", message, System.Net.HttpStatusCode.NotImplemented);
    }

    /// <summary>
    /// The <c>x-amz-expiration</c> header for a version: the earliest expiry of the enabled rules
    /// whose filter covers it and whose <c>Expiration</c> has days or a date, as
    /// <c>expiry-date="...", rule-id="..."</c>; null when no rule covers it. Only a current version
    /// that is not a delete marker expires this way.
    /// </summary>
    private static string? LifecycleExpiration(S3Bucket bucket, S3ObjectVersion version)
    {
        if (bucket.LifecycleRules is not { } rules || version.IsDeleteMarker || !ReferenceEquals(bucket.Current(version.Key), version))
        {
            return null;
        }

        (DateTime Date, string Id)? earliest = null;
        foreach (var rule in rules)
        {
            if (rule.Status != "Enabled" || rule.Expiration is not { } expiration || !RuleCovers(rule, version.Key, version.Size, version.Tags))
            {
                continue;
            }

            DateTime date;
            if (expiration.Days is { } days)
            {
                date = NextMidnight(version.LastModified.AddDays(days));
            }
            else if (expiration.Date is { } at)
            {
                date = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at;
            }
            else
            {
                continue;
            }

            if (earliest is null || date < earliest.Value.Date)
            {
                earliest = (date, rule.ID ?? string.Empty);
            }
        }

        return earliest is { } found
            ? $"expiry-date=\"{Http.S3Wire.FormatTimestamp(found.Date, "rfc822")}\", rule-id=\"{found.Id}\""
            : null;
    }

    /// <summary>
    /// Stamps a new multipart upload with the abort date and rule of the enabled
    /// <c>AbortIncompleteMultipartUpload</c> rule that covers its key (the earliest, when several
    /// do), fixed when the upload is created.
    /// </summary>
    private static void ApplyAbortRule(S3Bucket bucket, S3MultipartUpload upload)
    {
        if (bucket.LifecycleRules is not { } rules)
        {
            return;
        }

        foreach (var rule in rules)
        {
            if (rule.Status != "Enabled" || rule.AbortIncompleteMultipartUpload?.DaysAfterInitiation is not { } days
                || !RuleCovers(rule, upload.Key, size: null, tags: null))
            {
                continue;
            }

            var date = NextMidnight(upload.Initiated.AddDays(days));
            if (upload.AbortDate is null || date < upload.AbortDate)
            {
                upload.AbortDate = date;
                upload.AbortRuleId = rule.ID;
            }
        }
    }

    /// <summary>S3 rounds a lifecycle date up to the next midnight UTC.</summary>
    private static DateTime NextMidnight(DateTime value) => DateTime.SpecifyKind(value.Date.AddDays(1), DateTimeKind.Utc);

    /// <summary>
    /// Whether a rule's filter (or its legacy <c>Prefix</c>) covers an object: its prefix, tags and
    /// size bounds all hold. An upload has no tags or size yet, so only the prefix is checked.
    /// </summary>
    private static bool RuleCovers(LifecycleRule rule, string key, long? size, List<Tag>? tags)
    {
        var filter = rule.Filter;
        var and = filter?.And;
        var prefix = rule.Prefix ?? filter?.Prefix ?? and?.Prefix ?? string.Empty;
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var wanted = new List<Tag>();
        if (filter?.Tag is { } tag)
        {
            wanted.Add(tag);
        }

        wanted.AddRange(and?.Tags ?? []);
        if (wanted.Count > 0 && (tags is null || !wanted.All(w => tags.Any(t => t.Key == w.Key && t.Value == w.Value))))
        {
            return false;
        }

        if (size is { } length)
        {
            if ((filter?.ObjectSizeGreaterThan ?? and?.ObjectSizeGreaterThan) is { } greater && length <= greater)
            {
                return false;
            }

            if ((filter?.ObjectSizeLessThan ?? and?.ObjectSizeLessThan) is { } less && length >= less)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// What S3 refuses in the lifecycle document itself, which the request model can't hold: a
    /// rule's <c>Filter</c> holds at most one <c>Prefix</c> and one <c>Tag</c> (S3's schema), and an
    /// <c>And</c> at most one <c>Prefix</c>. Null (no document, or a request that didn't come over
    /// HTTP) checks nothing.
    /// </summary>
    private static void CheckLifecycleDocument(XElement? root)
    {
        foreach (var rule in root?.Elements() ?? [])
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

    /// <summary>Checks a lifecycle configuration's rules as S3 does, with its codes and messages.</summary>
    private static void CheckLifecycleRules(List<LifecycleRule> rules)
    {
        // One document is lifecycle V1 (rules scoped by the rule-level Prefix) or V2 (by a Filter), not both.
        if (rules.Any(r => r.Prefix is not null && r.Filter is null) && rules.Any(r => r.Filter is not null && r.Prefix is null))
        {
            throw S3Errors.InvalidRequest("Filter element can only be used in Lifecycle V2.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            // A rule is scoped by a Filter (lifecycle V2) or the legacy rule-level Prefix: exactly one.
            if (rule.Status is not ("Enabled" or "Disabled") || (rule.Filter is null) == (rule.Prefix is null))
            {
                throw S3Errors.MalformedXml();
            }

            if (new[] { rule.Prefix, rule.Filter?.Prefix, rule.Filter?.And?.Prefix }.Any(p => p is not null && Encoding.UTF8.GetByteCount(p) > MaxLifecyclePrefixBytes))
            {
                throw S3Errors.InvalidRequest("The maximum size of a prefix is " + MaxLifecyclePrefixBytes.ToString(CultureInfo.InvariantCulture));
            }

            if (rule.ID is { } id)
            {
                if (id.Length > 255)
                {
                    throw S3Errors.InvalidArgument("ID length should not exceed allowed limit of 255", "ID", id);
                }

                if (!ids.Add(id))
                {
                    throw S3Errors.InvalidArgument("Rule ID must be unique. Found same ID for more than one rule", "ID", id);
                }
            }

            CheckLifecycleFilter(rule.Filter);
            if (rule.Expiration is null && rule.Transitions is null && rule.NoncurrentVersionTransitions is null
                && rule.NoncurrentVersionExpiration is null && rule.AbortIncompleteMultipartUpload is null)
            {
                throw S3Errors.InvalidRequest("At least one action needs to be specified in a rule");
            }

            if (rule.Expiration is { } expiration)
            {
                // S3's schema makes Date, Days and ExpiredObjectDeleteMarker a choice: one of them.
                var timed = expiration.Days is not null || expiration.Date is not null;
                if ((expiration.Days is not null && expiration.Date is not null) || (timed && expiration.ExpiredObjectDeleteMarker is true)
                    || (!timed && expiration.ExpiredObjectDeleteMarker is null))
                {
                    throw S3Errors.MalformedXml();
                }

                if (expiration.Days is { } days && days <= 0)
                {
                    throw S3Errors.InvalidArgument("'Days' for Expiration action must be a positive integer");
                }

                if (expiration.ExpiredObjectDeleteMarker is not null && timed)
                {
                    throw S3Errors.InvalidArgument("ExpiredObjectDeleteMarker cannot be specified with Days or Date in a Lifecycle Expiration Policy.");
                }

                // A delete marker has no tags and no size, so a filter on either can't select one.
                if (expiration.ExpiredObjectDeleteMarker is not null)
                {
                    if (HasTagFilter(rule.Filter))
                    {
                        throw S3Errors.InvalidRequest("ExpiredObjectDeleteMarker cannot be specified with Tags.");
                    }

                    if (HasSizeFilter(rule.Filter))
                    {
                        throw S3Errors.InvalidRequest("ExpiredObjectDeleteMarker cannot be specified with Object Size.");
                    }
                }

                CheckMidnight(expiration.Date);
            }

            if (rule.AbortIncompleteMultipartUpload is { } abort)
            {
                if (abort.DaysAfterInitiation is not { } days || days <= 0)
                {
                    throw S3Errors.InvalidArgument("'DaysAfterInitiation' for AbortIncompleteMultipartUpload action must be a positive integer");
                }

                if (HasTagFilter(rule.Filter))
                {
                    throw S3Errors.InvalidRequest("AbortIncompleteMultipartUpload cannot be specified with Tags.");
                }

                if (HasSizeFilter(rule.Filter))
                {
                    throw S3Errors.InvalidRequest("AbortIncompleteMultipartUpload cannot be specified with Object Size.");
                }
            }

            if (rule.NoncurrentVersionExpiration is { } noncurrent)
            {
                if (noncurrent.NoncurrentDays is not { } days || days <= 0)
                {
                    throw S3Errors.InvalidArgument("'NoncurrentDays' for NoncurrentVersionExpiration action must be a positive integer");
                }

                CheckNewerNoncurrentVersions(rule, noncurrent.NewerNoncurrentVersions, "NoncurrentVersionExpiration");
            }

            foreach (var transition in rule.NoncurrentVersionTransitions ?? [])
            {
                // StorageClass is required by S3's schema.
                if (transition.StorageClass is null)
                {
                    throw S3Errors.MalformedXml();
                }

                if (Array.IndexOf(TransitionClasses, transition.StorageClass) < 0)
                {
                    throw S3Errors.InvalidArgument("Invalid target Storage class for NoncurrentVersionTransition action");
                }

                if (transition.NoncurrentDays is not { } days || days < 0)
                {
                    throw S3Errors.InvalidArgument("'NoncurrentDays' for NoncurrentVersionTransition action must be a nonnegative integer");
                }

                CheckNewerNoncurrentVersions(rule, transition.NewerNoncurrentVersions, "NoncurrentVersionTransition");
            }

            CheckTransitions(rule);
            CheckNoncurrentTransitionOrder(rule);
            CheckExpirationAfterTransitions(rule);
        }
    }

    /// <summary>
    /// A noncurrent action's <c>NewerNoncurrentVersions</c>: 1 to 100, and only in a rule scoped by a
    /// <c>Filter</c> (lifecycle V2), not by the legacy rule-level <c>Prefix</c>.
    /// </summary>
    private static void CheckNewerNoncurrentVersions(LifecycleRule rule, int? newer, string action)
    {
        if (newer is null)
        {
            return;
        }

        if (rule.Filter is null)
        {
            throw S3Errors.InvalidRequest("NewerNoncurrentVersions element can only be used in Lifecycle V2.");
        }

        if (newer is <= 0 or > 100)
        {
            throw S3Errors.InvalidArgument($"'NewerNoncurrentVersions' for {action} action must be a positive integer and not exceed 100");
        }
    }

    /// <summary>The filter as S3 names it in its transition messages: <c>(prefix=logs/)</c>, or <c>()</c> with no prefix.</summary>
    private static string LifecycleFilterName(LifecycleRule rule) =>
        (rule.Prefix ?? rule.Filter?.Prefix ?? rule.Filter?.And?.Prefix) is { } prefix ? $"(prefix={prefix})" : "()";

    /// <summary>
    /// A rule's noncurrent-version transitions, in <c>NoncurrentDays</c> order, move down the same
    /// waterfall as its transitions.
    /// </summary>
    private static void CheckNoncurrentTransitionOrder(LifecycleRule rule)
    {
        var ordered = (rule.NoncurrentVersionTransitions ?? []).OrderBy(t => t.NoncurrentDays).ToList();
        var filter = LifecycleFilterName(rule);
        for (var i = 1; i < ordered.Count; i++)
        {
            var earlier = ordered[i - 1];
            var later = ordered[i];
            if (Array.IndexOf(TransitionClasses, later.StorageClass) <= Array.IndexOf(TransitionClasses, earlier.StorageClass))
            {
                throw S3Errors.InvalidArgument(
                    $"'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass '{earlier.StorageClass}' for filter '{filter}' must be greater than "
                    + $"'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass '{later.StorageClass}' for filter '{filter}'");
            }

            var minimum = MinimumStorageDays(earlier.StorageClass);
            if (later.NoncurrentDays!.Value - earlier.NoncurrentDays!.Value < minimum)
            {
                throw S3Errors.InvalidArgument(
                    $"'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass '{later.StorageClass}' for filter '{filter}' must be "
                    + $"{minimum.ToString(CultureInfo.InvariantCulture)} days more than 'filter '{filter}'' in the 'NoncurrentVersionTransition' action for StorageClass '{earlier.StorageClass}'");
            }
        }
    }

    /// <summary>
    /// How long an object must stay in a class before a later transition takes it on: 30 days for
    /// <c>STANDARD_IA</c> and <c>ONEZONE_IA</c>, 90 for <c>GLACIER_IR</c> and <c>GLACIER</c>.
    /// </summary>
    private static int MinimumStorageDays(string? storageClass) => storageClass switch
    {
        "STANDARD_IA" or "ONEZONE_IA" => 30,
        "GLACIER_IR" or "GLACIER" => 90,
        _ => 0,
    };

    /// <summary>Whether a rule's filter selects by tag (a bare <c>Tag</c>, or tags in its <c>And</c>).</summary>
    private static bool HasTagFilter(LifecycleRuleFilter? filter) => filter?.Tag is not null || filter?.And?.Tags is { Count: > 0 };

    /// <summary>Whether a rule's filter selects by object size, bare or in its <c>And</c>.</summary>
    private static bool HasSizeFilter(LifecycleRuleFilter? filter) =>
        (filter?.ObjectSizeGreaterThan ?? filter?.ObjectSizeLessThan ?? filter?.And?.ObjectSizeGreaterThan ?? filter?.And?.ObjectSizeLessThan) is not null;

    /// <summary>A lifecycle action's <c>Date</c> is a midnight UTC.</summary>
    private static void CheckMidnight(DateTime? date)
    {
        if (date is { } at && (at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at).TimeOfDay != TimeSpan.Zero)
        {
            throw S3Errors.InvalidArgument("'Date' must be at midnight GMT");
        }
    }

    /// <summary>A rule's expiration comes after its last transition, by days.</summary>
    private static void CheckExpirationAfterTransitions(LifecycleRule rule)
    {
        if (rule.Expiration?.Days is not { } expires || rule.Transitions is not { Count: > 0 } transitions
            || transitions.Max(t => t.Days) is not { } last || expires > last)
        {
            return;
        }

        throw S3Errors.InvalidArgument(
            $"'Days' in the Expiration action for filter '{LifecycleFilterName(rule)}' must be greater than 'Days' in the Transition action");
    }

    /// <summary>
    /// A rule's filter holds one predicate: a prefix, a tag, a size bound or an <c>And</c> of
    /// several. An <c>And</c>'s size range must be a real range.
    /// </summary>
    private static void CheckLifecycleFilter(LifecycleRuleFilter? filter)
    {
        if (filter is null)
        {
            return;
        }

        var members = (filter.Prefix is null ? 0 : 1) + (filter.Tag is null ? 0 : 1) + (filter.ObjectSizeGreaterThan is null ? 0 : 1)
            + (filter.ObjectSizeLessThan is null ? 0 : 1) + (filter.And is null ? 0 : 1);
        if (members > 1)
        {
            throw S3Errors.MalformedXml();
        }

        // A tag needs both its Key and its Value (an empty Value is one), by S3's schema.
        if (filter.Tag is { } tag && (tag.Key is null || tag.Value is null)
            || filter.And?.Tags?.Any(t => t.Key is null || t.Value is null) == true)
        {
            throw S3Errors.MalformedXml();
        }

        // An And combines two or more predicates (an empty Prefix counts as one).
        if (filter.And is { } combined
            && (combined.Prefix is null ? 0 : 1) + (combined.Tags?.Count ?? 0) + (combined.ObjectSizeGreaterThan is null ? 0 : 1) + (combined.ObjectSizeLessThan is null ? 0 : 1) < 2)
        {
            throw S3Errors.MalformedXml();
        }

        // A tag filter's key and value have an object tag's lengths: 1 to 128 and 0 to 256 characters.
        var filterTags = new List<Tag>(filter.And?.Tags ?? []);
        if (filter.Tag is { } single)
        {
            filterTags.Add(single);
        }

        foreach (var filterTag in filterTags)
        {
            if (filterTag.Key!.Length is < 1 or > 128)
            {
                throw S3Errors.InvalidRequest("A Tag's Key must be a length between 1 and 128.");
            }

            if (filterTag.Value!.Length > 256)
            {
                throw S3Errors.InvalidRequest("A Tag's Value must be a length between 0 and 256.");
            }
        }

        if (filter.ObjectSizeGreaterThan < 0 || filter.ObjectSizeLessThan <= 0)
        {
            throw S3Errors.InvalidRequest("'ObjectSizeGreaterThan' and 'ObjectSizeLessThan' must be non-negative.");
        }

        if (filter.And is { } and)
        {
            if (and.ObjectSizeGreaterThan is { } greater && and.ObjectSizeLessThan is { } less && less <= greater)
            {
                throw S3Errors.InvalidRequest("'ObjectSizeLessThan' has to be a value greater than 'ObjectSizeGreaterThan'.");
            }

            if (and.Tags is { } tags)
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                if (tags.Any(t => !keys.Add(t.Key ?? string.Empty)))
                {
                    throw S3Errors.InvalidRequest("Duplicate Tag Keys are not allowed.");
                }
            }
        }
    }

    /// <summary>
    /// A rule's transitions: each to a class S3 transitions to, and in day order from warmer to
    /// colder classes, each a class's minimum storage duration after the one before (30 days after
    /// <c>STANDARD_IA</c> or <c>ONEZONE_IA</c>, 90 after <c>GLACIER_IR</c> or <c>GLACIER</c>).
    /// </summary>
    private static void CheckTransitions(LifecycleRule rule)
    {
        if (rule.Transitions is not { Count: > 0 } transitions)
        {
            return;
        }

        foreach (var transition in transitions)
        {
            // StorageClass is required by S3's schema.
            if (transition.StorageClass is null)
            {
                throw S3Errors.MalformedXml();
            }

            if (Array.IndexOf(TransitionClasses, transition.StorageClass) < 0)
            {
                throw S3Errors.InvalidArgument("Invalid target Storage class for Transition action");
            }

            // S3 has no floor on Days for any class (STANDARD_IA after 1 day is accepted).
            if (transition.Days is { } days)
            {
                if (days < 0)
                {
                    throw S3Errors.InvalidArgument("'Days' in Transition action must be nonnegative");
                }
            }
            else if (transition.Date is null)
            {
                throw S3Errors.MalformedXml();
            }

            CheckMidnight(transition.Date);
        }

        var filter = LifecycleFilterName(rule);
        var ordered = transitions.Where(t => t.Days is not null).OrderBy(t => t.Days).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            var earlier = ordered[i - 1];
            var later = ordered[i];
            if (Array.IndexOf(TransitionClasses, later.StorageClass) <= Array.IndexOf(TransitionClasses, earlier.StorageClass))
            {
                throw S3Errors.InvalidArgument(
                    $"'Days' in the 'Transition' action for StorageClass '{earlier.StorageClass}' for filter '{filter}' must be greater than "
                    + $"'Days' in the 'Transition' action for StorageClass '{later.StorageClass}' for filter '{filter}'");
            }

            var minimum = MinimumStorageDays(earlier.StorageClass);
            if (later.Days!.Value - earlier.Days!.Value < minimum)
            {
                throw S3Errors.InvalidArgument(
                    $"'Days' in the 'Transition' action for StorageClass '{later.StorageClass}' for filter '{filter}' must be "
                    + $"{minimum.ToString(CultureInfo.InvariantCulture)} days more than 'filter '{filter}'' in the 'Transition' action for StorageClass '{earlier.StorageClass}'");
            }
        }
    }
}

/// <summary>A bucket's lifecycle configuration.</summary>
internal sealed partial class S3Bucket
{
    /// <summary>The lifecycle rules, as sent; null when the bucket has no lifecycle configuration.</summary>
    public List<LifecycleRule>? LifecycleRules { get; set; }

    /// <summary>The <c>x-amz-transition-default-minimum-object-size</c> sent with the lifecycle configuration.</summary>
    public string? TransitionDefaultMinimumObjectSize { get; set; }
}

/// <summary>What a lifecycle rule stamps on a multipart upload.</summary>
internal sealed partial class S3MultipartUpload
{
    /// <summary>When an <c>AbortIncompleteMultipartUpload</c> rule would abort the upload; fixed at creation.</summary>
    public DateTime? AbortDate { get; set; }

    /// <summary>The id of the rule that sets <see cref="AbortDate"/>.</summary>
    public string? AbortRuleId { get; set; }
}
