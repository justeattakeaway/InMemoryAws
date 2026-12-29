// Translated from behavioral/sqs/check_send_outside_the_vpc_endpoint_a_queue_policy_requires_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-outside-the-vpc-endpoint-a-queue-policy-requires-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendOutsideTheVpcEndpointAQueuePolicyRequiresRejected
{
    private const string Check = "send-outside-the-vpc-endpoint-a-queue-policy-requires-rejected";
    // An interface endpoint id that no request of this check travels through.
    private const string EndpointId = "vpce-0a1b2c3d4e5f60718";

    /// <summary>
    /// A queue policy that denies SendMessage unless aws:SourceVpce names one endpoint refuses a send
    /// over the public endpoint with an explicit-deny AccessDenied and enqueues nothing, while receives
    /// stay allowed; removing the statement lets the same send through.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-internetwork-traffic-privacy.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-outside-the-vpc-endpoint-a-queue-policy-requires-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.SourceVpce, "a statement conditioned on aws:SourceVpce is skipped, so the send is accepted")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var caller = ctx.CallerArn;
        var name = FidelityContext.UniqueName("sim2real-behav-vpcesend-");
        var url = await Create(ctx, sqs, name, Check);
        UrlOk(ctx, url, name);
        var arn = ArnOk(ctx, await SqsFidelity.QueueArn(sqs, url), name);

        var before = IdOk((await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = $"before-policy:{name}" })).MessageId);

        var policy =
            "{\"Version\": \"2012-10-17\", \"Statement\": [{\"Sid\": \"OnlyThroughTheEndpoint\", \"Effect\": \"Deny\", " +
            $"\"Principal\": {{\"AWS\": \"arn:aws:iam::{ctx.Account}:root\"}}, " +
            $"\"Action\": \"sqs:SendMessage\", \"Resource\": \"{arn}\", " +
            $"\"Condition\": {{\"StringNotEquals\": {{\"aws:SourceVpce\": \"{EndpointId}\"}}}}}}]}}";
        await SetAttribute(sqs, url, "Policy", policy);

        HashSet<string> accepted = [before];
        List<(string Body, string? Code, string? Message)> refused = [];
        await Until(ctx, "a send to be refused by the SourceVpce condition", async () =>
        {
            var body = $"over-public-endpoint:{name}:{accepted.Count + refused.Count}";
            var (response, error) = await FidelityContext.Capture(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body }));
            if (error is null)
            {
                accepted.Add(IdOk(response!.MessageId));
                return false; // the new policy has not reached every writer yet
            }

            if (error.Code != "AccessDenied")
            {
                throw error.Exception;
            }

            refused.Add((body, error.Code, error.Message));
            return true;
        });
        var (refusedBody, code, message) = refused[0];
        (string?, string?) want = ("AccessDenied",
            $"User: {caller} is not authorized to perform: sqs:sendmessage on resource: {arn} " +
            "with an explicit deny in a resource-based policy");
        Ensure((code, message) == want, $"the refused send answered {(code, message)}, expected {want}");

        var drained = new Dictionary<string, string>();
        await Until(ctx, "every accepted send to be received", async () =>
        {
            await Drain(sqs, url, drained);
            return accepted.IsSubsetOf(drained.Keys);
        });
        Ensure(!drained.ContainsValue(refusedBody), $"the refused send '{refusedBody}' was delivered anyway: {Sorted(drained.Values)}");

        await SetAttribute(sqs, url, "Policy", "");
        var afterBody = $"after-policy:{name}";
        var after = "";
        await Until(ctx, "the same send to be accepted once the statement is removed", async () =>
        {
            var (response, error) = await FidelityContext.Capture(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = afterBody }));
            if (error is not null)
            {
                // the removed statement has not reached every writer yet
                return error.Code == "AccessDenied" ? false : throw error.Exception;
            }

            after = IdOk(response!.MessageId);
            return true;
        });
        var late = new Dictionary<string, string>();
        await Until(ctx, "the send accepted after the policy removal to be received", async () =>
        {
            await Drain(sqs, url, late);
            return late.ContainsKey(after);
        });
        Ensure(late[after] == afterBody, $"the accepted send came back as '{late[after]}'");
        Ensure(!late.ContainsValue(refusedBody), $"the refused send '{refusedBody}' surfaced after the policy removal");
    }

    /// <summary>
    /// Every message one bounded series of receives hands out, deleting each, put into
    /// <paramref name="into"/> as MessageId -> Body.
    /// </summary>
    private static async Task Drain(AmazonSQSClient sqs, string url, Dictionary<string, string> into)
    {
        for (var i = 0; i < 10; i++)
        {
            var msgs = await Receive(sqs, url, max: 10, wait: 1);
            if (msgs.Count == 0)
            {
                break;
            }

            foreach (var m in msgs)
            {
                into[m.MessageId] = m.Body;
                await Delete(sqs, url, m);
            }
        }
    }
}
