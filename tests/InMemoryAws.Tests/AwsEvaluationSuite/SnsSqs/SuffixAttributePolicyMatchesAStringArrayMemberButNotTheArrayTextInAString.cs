// Translated from behavioral/sns__sqs/check_suffix_attribute_policy_matches_a_string_array_member_but_not_the_array_text_in_a_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.suffix-attribute-policy-matches-a-string-array-member-but-not-the-array-text-in-a-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixAttributePolicyMatchesAStringArrayMemberButNotTheArrayTextInAString
{
    private const string Policy = """{"files": [{"suffix": ".csv"}]}""";

    // label -> (DataType, StringValue) of the `files` attribute, and whether the policy admits it.
    private static readonly (string Label, string DataType, string Value, bool Admitted)[] Sends =
    [
        ("array-member-ends-csv", "String.Array", """["notes.txt", "sales.csv"]""", true),
        ("array-csv-inside-only", "String.Array", """["sales.csv.gz", "notes.txt"]""", false),
        ("array-upper-case-suffix", "String.Array", """["SALES.CSV"]""", false),
        ("string-ends-csv", "String", "sales.csv", true),
        ("string-holding-array-text", "String", """["sales.csv"]""", false),
    ];

    /// <summary>
    /// A <c>suffix ".csv"</c> attribute policy admits a String.Array when one member ends in .csv, case
    /// sensitively, and a String ending in .csv, but not a String whose text is <c>["sales.csv"]</c>.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.suffix-attribute-policy-matches-a-string-array-member-but-not-the-array-text-in-a-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var budget = BoundedWait(ctx, floor: 30.0, cap: 240.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var (topic, url, queueArn) = await LabelledRoute(ctx, "sim2real-xsvc-sfxarr", "suffix-string-array");
        var sub = await LabelledSubscription(ctx, topic, queueArn, Policy);
        await EnsureStoredPolicy(ctx, sub, Policy);

        var admitted = Sends.Where(s => s.Admitted).Select(s => s.Label).ToHashSet();
        var seen = await LabelsDelivered(ctx, url, started, budget,
            probe => PublishLabelled(ctx, topic, probe, "files", "String", "probe.csv"),
            "no probe with files=probe.csv reached the queue after ten publishes",
            async () =>
            {
                foreach (var (label, dataType, value, _) in Sends)
                {
                    await PublishLabelled(ctx, topic, label, "files", dataType, value);
                }
            },
            admitted);
        Ensure(seen.SetEquals(admitted),
            $"suffix .csv delivered {Py.Repr(SortedSet(seen))}; expected exactly {Py.Repr(SortedSet(admitted))}");
    }
}
