// Translated from behavioral/sns__sqs/check_anything_but_attribute_policy_admits_an_unlisted_array_member_but_no_string_holding_array_text.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.anything-but-attribute-policy-admits-an-unlisted-array-member-but-no-string-holding-array-text</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButAttributePolicyAdmitsAnUnlistedArrayMemberButNoStringHoldingArrayText
{
    private const string Policy = """{"sport": [{"anything-but": ["rugby"]}]}""";

    // label -> (DataType, StringValue) of the `sport` attribute, and whether the policy admits it.
    private static readonly (string Label, string DataType, string Value, bool Admitted)[] Sends =
    [
        ("array-only-listed", "String.Array", """["rugby"]""", false),
        ("array-with-unlisted", "String.Array", """["rugby", "hockey"]""", true),
        ("string-holding-array-text", "String", """["rugby"]""", false),
        ("string-holding-unlisted-array-text", "String", """["hockey"]""", false),
        ("string-holding-mixed-array-text", "String", """["rugby", "hockey"]""", false),
        ("string-listed", "String", "rugby", false),
        ("string-unlisted", "String", "hockey", true),
    ];

    /// <summary>
    /// <c>anything-but ["rugby"]</c> on attributes admits String "hockey" and a String.Array with an unlisted
    /// member, and withholds "rugby", a rugby-only array and every String whose text is a JSON array.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.anything-but-attribute-policy-admits-an-unlisted-array-member-but-no-string-holding-array-text")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var budget = BoundedWait(ctx, floor: 30.0, cap: 240.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var (topic, url, queueArn) = await LabelledRoute(ctx, "sim2real-xsvc-abtyped", "anything-but-typed");
        var sub = await LabelledSubscription(ctx, topic, queueArn, Policy);
        await EnsureStoredPolicy(ctx, sub, Policy);

        var admitted = Sends.Where(s => s.Admitted).Select(s => s.Label).ToHashSet();
        var seen = await LabelsDelivered(ctx, url, started, budget,
            probe => PublishLabelled(ctx, topic, probe, "sport", "String", "cricket"),
            "no probe with sport=cricket reached the queue after ten publishes",
            async () =>
            {
                foreach (var (label, dataType, value, _) in Sends)
                {
                    await PublishLabelled(ctx, topic, label, "sport", dataType, value);
                }
            },
            admitted);
        Ensure(seen.SetEquals(admitted),
            $"anything-but [rugby] delivered {Py.Repr(SortedSet(seen))}; expected exactly {Py.Repr(SortedSet(admitted))}");
    }
}
