// Translated from behavioral/sns__sqs/check_subscribe_with_an_unsupported_protocol_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.subscribe-with-an-unsupported-protocol-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeWithAnUnsupportedProtocolRejected
{
    private const string Check = "subscribe-with-an-unsupported-protocol-rejected";

    /// <summary>
    /// Subscribe with a protocol SNS does not support is rejected, and no subscriber is added. The
    /// positive control subscribes the real queue with <c>sqs</c>, then a publish is actually delivered to
    /// it -- proof the rejection left a genuinely working topic, not just an empty subscriber list.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.subscribe-with-an-unsupported-protocol-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, allowTopic: topic, tag: Check);
        var sns = ctx.Sns;
        const string badProtocol = "sqs-fifo";
        var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = badProtocol, Endpoint = q.Arn }));
        var want = ("InvalidParameter", $"Invalid parameter: Amazon SNS does not support this protocol string: {badProtocol}");
        Ensure(got == want, $"Subscribe with Protocol={Py.Repr(badProtocol)} raised {Py.Repr(got)}, want {Py.Repr(want)}");
        var left = await ByTopic(ctx, topic);
        Ensure(left.Count == 0, $"the rejected call left {Py.Repr(left.Select(Row).ToList())}");
        var ok = await MakeSubscription(ctx, topic, "sqs", q.Arn);
        var listed = await Poll(() => ByTopic(ctx, topic), s => s.Count >= 1,
            description: "the control subscription is listed", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => (s.SubscriptionArn, s.Protocol)).SequenceEqual([(ok, "sqs")]), $"the topic lists {Py.Repr(listed.Select(Row).ToList())}");
        var body = FidelityContext.UniqueName("sim2real-scn-subprotocol-control-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body });
        var delivered = (await Drain(ctx, q.Url, want: 1)).Select(m => (string)JsonNode.Parse(m.Body)!["Message"]!).ToList();
        Ensure(delivered.SequenceEqual([body]),
            $"the real queue behind the working control subscription received {Py.Repr(delivered)}, want [{Py.Repr(body)}]");
    }
}
