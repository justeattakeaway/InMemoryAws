// Translated from behavioral/sns/check_filter_policy_one_byte_over_256_kib_rejected_and_the_stored_policy_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.filter-policy-one-byte-over-256-kib-rejected-and-the-stored-policy-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class FilterPolicyOneByteOver256KibRejectedAndTheStoredPolicyKept
{
    private const string Check = "filter-policy-one-byte-over-256-kib-rejected-and-the-stored-policy-kept";

    private const int Limit = 256 * 1024;

    /// <summary>
    /// A subscription filter policy may be 256 KiB of UTF-8: exactly 262144 bytes is stored, and
    /// 262145 bytes is refused with InvalidParameter however few characters they encode, while the
    /// stored policy stays in place.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.filter-policy-one-byte-over-256-kib-rejected-and-the-stored-policy-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-fpsize-topic-"), Check);
        Ensure(IsTopicArnWithPrefix(ctx, "sim2real-fpsize-topic-", topicArn),
            $"CreateTopic returned an ARN of an unexpected shape: {Py.Repr(ArnHead(topicArn))}");
        var (_, queueArn) = await CreateQueue(ctx, "sim2real-fpsize-q-", Check);
        var sub = await SubscribeUuid(ctx, topicArn, queueArn);

        Task<SetSubscriptionAttributesResponse> SetFilterPolicy(string policy) => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "FilterPolicy", AttributeValue = policy,
        });

        var atLimit = PolicyOfSize(Limit);
        await SetFilterPolicy(atLimit);

        // The new policy may take a moment to read back; poll until it does.
        var start = FidelityTime.StartNew();
        while (true)
        {
            var stored = await SubscriptionAttribute(ctx, sub, "FilterPolicy");
            if (SameJson(stored, atLimit))
            {
                break;
            }

            if (Past(start, 60))
            {
                throw Fail($"the {Limit}-byte policy was not stored as sent; stored {(stored ?? "").Length} characters");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var over = PolicyOfSize(Limit + 1);
        var got = await Refusal(() => SetFilterPolicy(over));
        var want = ("InvalidParameter", $"Invalid parameter: FilterPolicy: must be at most {Limit} bytes long in UTF-8 encoding");
        Ensure(got == want, $"a {Limit + 1}-byte policy: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        // The bound is on bytes, not characters: this policy has far fewer than 262144 characters.
        var wide = PolicyOfSize(Limit + 1, wide: true);
        Ensure(wide.Length < (Limit / 2) + 64, $"the two-byte policy holds {wide.Length} characters");
        var gotWide = await Refusal(() => SetFilterPolicy(wide));
        Ensure(gotWide == want,
            $"a {Limit + 1}-byte policy of {wide.Length} characters: expected {Py.Repr(want)}, got {Py.Repr(gotWide)}");

        var kept = await SubscriptionAttribute(ctx, sub, "FilterPolicy");
        Ensure(SameJson(kept, atLimit), $"the refused policy changed the stored one; it now holds {(kept ?? "").Length} characters");
    }

    /// <summary>
    /// A one-key policy whose JSON text is exactly <paramref name="size"/> UTF-8 bytes; <paramref name="wide"/>
    /// fills it with a two-byte character, so it holds about half as many characters.
    /// </summary>
    private static string PolicyOfSize(int size, bool wide = false)
    {
        var room = size - """{"tier":[""]}""".Length;
        var fill = wide ? new string('\u00e9', room / 2) + new string('p', room % 2) : new string('p', room);
        var text = $$"""{"tier":["{{fill}}"]}""";
        var bytes = Encoding.UTF8.GetByteCount(text);
        Ensure(bytes == size, $"built a {bytes}-byte policy, wanted {size}");
        return text;
    }
}
