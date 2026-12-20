// Translated from behavioral/sns/check_anything_but_list_mixing_numbers_and_strings_or_empty_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.anything-but-list-mixing-numbers-and-strings-or-empty-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButListMixingNumbersAndStringsOrEmptyRejected
{
    private const string Check = "anything-but-list-mixing-numbers-and-strings-or-empty-rejected";

    private const string MixedReason = "Inside anything but list, either all values are number or string, " +
                                       "mixed type is not supported";

    /// <summary>
    /// An anything-but list must hold only numbers or only strings: a mixed list and an empty
    /// list are refused and leave the stored policy as it was, while each single-type list is stored.
    /// </summary>
    [Test]
    [DisplayName("sns.anything-but-list-mixing-numbers-and-strings-or-empty-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-sns-abmix-", Check);
        var (_, queueArn) = await CreateQueue(ctx, "sim2real-sns-abmix-", Check);
        var sub = await Subscribe(ctx, topic, queueArn);

        Task<SetSubscriptionAttributesResponse> Put(JsonNode policy) =>
            sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = PyDumps(policy, compact: true),
            });

        // Legal neighbours: an all-string list, then an all-number list, each stored as given.
        var strings = JsonNode.Parse("""{"tier": [{"anything-but": ["gold", "silver"]}]}""")!;
        await Put(strings);
        var read = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(read, strings), $"the all-string list read back as {ReprJson(read)}");
        var numbers = JsonNode.Parse("""{"tier": [{"anything-but": [100, 500]}]}""")!;
        await Put(numbers);
        read = await StoredFilterPolicy(ctx, sub);
        Ensure(JsonNode.DeepEquals(read, numbers), $"the all-number list read back as {ReprJson(read)}");

        (string Label, JsonNode Policy, int Column)[] cases =
        [
            ("mixed", JsonNode.Parse("""{"tier": [{"anything-but": [100, "gold"]}]}""")!, 38),
            ("empty", JsonNode.Parse("""{"tier": [{"anything-but": []}]}""")!, 28),
        ];
        foreach (var (label, policy, column) in cases)
        {
            (string?, string?) expected = ("InvalidParameter",
                $"Invalid parameter: FilterPolicy: {MixedReason}\n" +
                $" at [Source: (String)\"{PyDumps(policy, compact: true)}\"; line: 1, column: {column}]");
            var got = await Refusal(() => Put(policy));
            Ensure(got == expected, $"the {label} anything-but list: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
            read = await StoredFilterPolicy(ctx, sub);
            Ensure(JsonNode.DeepEquals(read, numbers), $"the refused {label} list changed the stored policy to {ReprJson(read)}");
        }
    }
}
