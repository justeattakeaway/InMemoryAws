// Translated from behavioral/s3/check_s3_lifecycle_tag_cli_upstream_query_selects_the_tag_filtered_expiration_rules.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-cli-upstream-query-selects-the-tag-filtered-expiration-rules</summary>
/// <remarks>
/// The check runs <c>aws s3api get-bucket-lifecycle-configuration --query ...</c>; the CLI reads the
/// configuration and applies the JMESPath query on the client. Here the read is
/// GetBucketLifecycleConfiguration, and the two queries are evaluated over its rules as boto3
/// parses them:
/// <c>Rules[?Expiration.Days != null &amp;&amp; (Filter.Tag != null || Filter.And.Tags != null)]</c>,
/// projected to <c>.ID</c> (JSON output) and to
/// <c>.[Filter.Tag.Key, Filter.And.Tags[0].Key][0] | [?@ != null] | [0]</c> (text output).
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagCliUpstreamQuerySelectsTheTagFilteredExpirationRules
{
    /// <summary>
    /// A client-side AWS CLI JMESPath query selects exactly the two tag-filtered expiration rules. Of
    /// Filter.Tag and And.Tags expirations, a prefix expiration and a tag transition, it yields the
    /// first two IDs in order, and the key projection prints shouldDelete.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-cli-upstream-query-selects-the-tag-filtered-expiration-rules")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        LifecycleRule[] rules =
        [
            Expiring("tag-expire", TagFilter(ShouldDelete()), 1),
            Expiring("and-expire", AndFilter(null, S3Fidelity.LifecycleTag("a", "1"), S3Fidelity.LifecycleTag("b", "2")), 4),
            Expiring("prefix-expire", PrefixFilter("logs/"), 7),
            new()
            {
                Id = "tag-transition",
                Status = LifecycleRuleStatus.Enabled,
                Filter = TagFilter(S3Fidelity.LifecycleTag("c", "3")),
                Transitions = [new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.Glacier }],
            },
        ];
        await PutRules(s3, bucket, rules);
        await AwaitRules(s3, bucket, rules.Select(r => r.Id), "all four rules readable");

        var selected = UpstreamFilter(RulesOf(await Read(s3, bucket)));
        var ids = selected.Select(r => (string?)r.GetValueOrDefault("ID")).ToList();
        Ensure(
            ids.SequenceEqual(["tag-expire", "and-expire"]),
            "the filter must select exactly the two tag-filtered EXPIRATION rules in document "
            + $"order; it selected {Py.Repr(ids)}");
        var key = KeyProjection(UpstreamFilter(RulesOf(await Read(s3, bucket))));
        Ensure(key == "shouldDelete", $"the key extraction must print the first matching rule's tag key; it printed {Py.Repr(key)}");
    }

    /// <summary><c>Rules[?Expiration.Days != null &amp;&amp; (Filter.Tag != null || Filter.And.Tags != null)]</c>.</summary>
    private static List<Dictionary<string, object?>> UpstreamFilter(List<Dictionary<string, object?>> rules) =>
        [.. rules.Where(r => Dig(r, "Expiration", "Days") is not null && (Dig(r, "Filter", "Tag") is not null || Dig(r, "Filter", "And", "Tags") is not null))];

    /// <summary>
    /// <c>.[Filter.Tag.Key, Filter.And.Tags[0].Key][0] | [?@ != null] | [0]</c> in text output: each
    /// rule's first key candidate, the non-null ones, the first of those (<c>None</c> when there is none).
    /// </summary>
    private static string KeyProjection(List<Dictionary<string, object?>> rules)
    {
        var firsts = rules
            .Select(r => Dig(r, "Filter", "Tag", "Key") ?? (Dig(r, "Filter", "And", "Tags") is List<object?> { Count: > 0 } tags ? (tags[0] as Dictionary<string, object?>)?.GetValueOrDefault("Key") : null))
            .Where(k => k is not null)
            .ToList();
        return firsts.Count > 0 ? (string)firsts[0]! : "None";
    }

    /// <summary>A JMESPath field path over boto3 dicts: null where any step is missing.</summary>
    private static object? Dig(object? value, params string[] path)
    {
        foreach (var step in path)
        {
            value = (value as Dictionary<string, object?>)?.GetValueOrDefault(step);
        }

        return value;
    }
}
