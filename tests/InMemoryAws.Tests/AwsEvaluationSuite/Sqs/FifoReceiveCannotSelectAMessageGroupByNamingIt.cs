// Translated from behavioral/sqs/check_fifo_receive_cannot_select_a_message_group_by_naming_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-cannot-select-a-message-group-by-naming-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveCannotSelectAMessageGroupByNamingIt
{
    private const string Check = "fifo-receive-cannot-select-a-message-group-by-naming-it";

    /// <summary>
    /// A FIFO ReceiveMessage that names a message group is not filtered to it: it returns another
    /// group's head, and the named group's next message stays withheld while its head is in flight.
    ///
    /// Reference: https://repost.aws/knowledge-center/sqs-fifo-messages-not-returned
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-cannot-select-a-message-group-by-naming-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));

        // Long enough that a received message leaves flight only through its delete.
        var url = await Create(ctx, sqs, FidelityContext.UniqueName("sim2real-fifo-pick-") + ".fifo", Check,
            new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "600" });
        Ensure(url.TrimEnd('/').EndsWith(".fifo", StringComparison.Ordinal), $"CreateQueue returned a URL '{url}' not naming a .fifo queue");

        var runId = Guid.NewGuid().ToString("N")[..10];
        var (first, second, other) = ($"first-{runId}", $"second-{runId}", $"other-{runId}");
        foreach (var body in new[] { first, second })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = "alpha", MessageDeduplicationId = body });
        }

        var http = ctx.RawHttpClient();
        List<JsonObject> sent = [];
        // Only group alpha holds messages; a receive naming beta still gets alpha's head.
        var got = await UntilSome(() => ReceiveNaming(ctx, http, url, "beta", sent, max: 1, wait: 5), budget);
        Ensure(Groups(got).SequenceEqual([(first, "alpha")]),
            "a receive naming group 'beta' on a queue holding only group alpha returned " +
            $"{Py.Repr(Groups(got))}, expected alpha's head '{first}'");
        var headHandle = got[0].ReceiptHandle;

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = other, MessageGroupId = "beta", MessageDeduplicationId = other });
        // alpha's head is in flight, so naming alpha cannot release its next message.
        got = await UntilSome(() => ReceiveNaming(ctx, http, url, "alpha", sent, max: 10, wait: 5), budget);
        Ensure(Groups(got).SequenceEqual([(other, "beta")]),
            "a receive naming group 'alpha' while alpha's head was in flight returned " +
            $"{Py.Repr(Groups(got))}, expected only beta's head '{other}'");
        var named = sent.Select(b => (string?)b["MessageGroupId"]).ToList();
        Ensure(named[0] == "beta" && named[^1] == "alpha",
            $"the receive requests did not carry the named groups: {string.Join(", ", sent.Select(b => b.ToJsonString()))}");

        // Releasing alpha's head serves its next message to a plain receive.
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = headHandle });
        got = await UntilSome(async () => (await Receive(sqs, url, max: 10, wait: 5, system: ["MessageGroupId"]))
            .Select(m => new Received(m.Body, m.Attributes["MessageGroupId"], m.ReceiptHandle)).ToList(), budget);
        Ensure(Groups(got).SequenceEqual([(second, "alpha")]),
            $"after deleting alpha's head a receive returned {Py.Repr(Groups(got))}, expected alpha's next message '{second}'");
    }

    private sealed record Received(string Body, string Group, string ReceiptHandle);

    /// <summary>
    /// One ReceiveMessage whose JSON body also carries <c>MessageGroupId: group</c>. The Python adds it
    /// in a <c>before-call</c> hook; here the request is hand-written, as the SDK can't send it.
    /// </summary>
    private static async Task<List<Received>> ReceiveNaming(
        FidelityContext ctx, HttpClient http, string url, string group, List<JsonObject> sentBodies, int max, int wait)
    {
        var body = new JsonObject
        {
            ["QueueUrl"] = url, ["MessageSystemAttributeNames"] = new JsonArray("MessageGroupId"),
            ["MaxNumberOfMessages"] = max, ["WaitTimeSeconds"] = wait, ["MessageGroupId"] = group,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/");
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body.ToJsonString()));
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/x-amz-json-1.0");
        request.Headers.TryAddWithoutValidation("X-Amz-Target", "AmazonSQS.ReceiveMessage");
        sentBodies.Add(body);
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(ctx.CancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw Fail($"a ReceiveMessage naming a group answered {(int)response.StatusCode}: {text}");
        }

        return (JsonNode.Parse(text)!["Messages"]?.AsArray() ?? [])
            .Select(m => new Received((string)m!["Body"]!, (string)m["Attributes"]!["MessageGroupId"]!, (string)m["ReceiptHandle"]!)).ToList();
    }

    /// <summary>Repeat <paramref name="fetch"/> (a long poll) until it returns messages; fail when the budget runs out.</summary>
    private static async Task<List<Received>> UntilSome(Func<Task<List<Received>>> fetch, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await fetch();
            if (got.Count > 0)
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message was received within {budgetS:0}s");
            }
        }
    }

    private static List<(string Body, string Group)> Groups(List<Received> msgs) => msgs.Select(m => (m.Body, m.Group)).ToList();
}
