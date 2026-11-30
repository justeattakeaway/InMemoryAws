// Translated from behavioral/sqs/check_change_message_visibility_receipt_handle_with_prepended_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-message-visibility-receipt-handle-with-prepended-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeMessageVisibilityReceiptHandleWithPrependedCharactersRejected
{
    private const string Check = "change-message-visibility-receipt-handle-with-prepended-characters-rejected";
    private const int HideS = 300;

    /// <summary>
    /// Characters placed before a real receipt handle make ChangeMessageVisibility refuse it as
    /// ReceiptHandleIsInvalid and leave the message hidden, while the same characters placed after
    /// the handle are accepted and the unaltered handle then releases the held message.
    /// </summary>
    [Test]
    [DisplayName("sqs.change-message-visibility-receipt-handle-with-prepended-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rhpre-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        const string control = "released-through-suffixed-handle";
        const string held = "held-behind-prefixed-handle";
        foreach (var body in new[] { control, held })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }

        var handles = await ReceiveHandles(sqs, url, 2);

        // The legal neighbour: the same padding after the handle clears visibility.
        var suffixed = handles[control] + new string('x', 1025 - handles[control].Length);
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = suffixed, VisibilityTimeout = 0 });
        var (latency, first) = await Latency(() => Bodies(sqs, url));
        Ensure(first.SequenceEqual([control]), $"after the suffixed change the queue returned [{string.Join(", ", first)}]");

        var prefixed = new string('x', 1025 - handles[held].Length) + handles[held];
        var got = await Refusal(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = prefixed, VisibilityTimeout = 0,
        }));
        var want = ("ReceiptHandleIsInvalid", $"The input receipt handle \"{prefixed}\" is not a valid receipt handle.");
        Ensure(got == want, $"the prefixed handle answered {got}");

        var seen = await AbsentFor(() => Bodies(sqs, url), latency);
        Ensure(seen.Count == 0, $"{seen.Count} message(s) surfaced after the refused change: [{string.Join(", ", seen)}]");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handles[held], VisibilityTimeout = 0 });
        var (_, released) = await Latency(() => Bodies(sqs, url));
        Ensure(released.SequenceEqual([held]), $"the unaltered handle released [{string.Join(", ", released)}], expected ['{held}']");
    }

    /// <summary>(code, message) of the error ``fn`` raises; a success raises instead.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (got, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but returned {got}");
    }

    /// <summary>Bodies of whatever one long poll returns, each hidden again for ``_HIDE_S``.</summary>
    private static async Task<List<string>> Bodies(AmazonSQSClient sqs, string url)
    {
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1, VisibilityTimeout = HideS,
        })).Messages ?? [];
        return msgs.Select(m => m.Body).ToList();
    }

    private static async Task<Dictionary<string, string>> ReceiveHandles(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        var got = new Dictionary<string, string>();
        while (got.Count < want)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, VisibilityTimeout = HideS,
            })).Messages ?? [])
            {
                got[m.Body] = m.ReceiptHandle;
            }

            if (got.Count < want && deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"received [{string.Join(", ", got.Keys.Order(StringComparer.Ordinal))}] after {budgetS}s, wanted {want}");
            }
        }

        return got;
    }

    /// <summary>(seconds, result) until ``observe()`` first returns something non-empty.</summary>
    private static async Task<(double, List<string>)> Latency(Func<Task<List<string>>> observe, double budgetS = 60.0)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            var result = await observe();
            if (result.Count > 0)
            {
                return (start.Elapsed.TotalSeconds, result);
            }

            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"the control message did not reappear within {budgetS}s");
            }
        }
    }

    /// <summary>Everything ``observe()`` returned over ``max(floor_s, 3 * latency_s)`` seconds.</summary>
    private static async Task<List<string>> AbsentFor(Func<Task<List<string>>> observe, double latencyS, double floorS = 10.0)
    {
        var deadline = FidelityTime.StartNew();
        var window = Math.Max(floorS, 3 * latencyS);
        var seen = new List<string>();
        while (true)
        {
            seen.AddRange(await observe());
            if (deadline.Elapsed.TotalSeconds >= window)
            {
                return seen;
            }
        }
    }
}
