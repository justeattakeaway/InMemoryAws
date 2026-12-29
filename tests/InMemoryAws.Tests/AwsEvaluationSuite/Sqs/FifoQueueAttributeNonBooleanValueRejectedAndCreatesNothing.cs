// Translated from behavioral/sqs/check_fifo_queue_attribute_non_boolean_value_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-queue-attribute-non-boolean-value-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueAttributeNonBooleanValueRejectedAndCreatesNothing
{
    private const string Check = "fifo-queue-attribute-non-boolean-value-rejected-and-creates-nothing";

    /// <summary>
    /// CreateQueue reads FifoQueue=yes as not FIFO, so a .fifo name is refused under the standard
    /// queue naming rule and nothing is created; the same name with FifoQueue=true makes a FIFO queue.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_CreateQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-queue-attribute-non-boolean-value-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fqbool-") + ".fifo";
        // Registered before the refused call, so a target that wrongly accepts it leaks nothing.
        ctx.OnCleanup(SqsFidelity.Teardown(
            async () => await sqs.DeleteQueueAsync((await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl), Gone));

        var got = await SqsFidelity.Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "yes" }, Tags = new() { ["sim2real"] = Check },
        }));
        // A value other than true leaves the queue standard, so the ".fifo" name breaks the standard rule.
        Ensure(got == ("InvalidParameterValue", "Can only include alphanumeric characters, hyphens, or underscores. 1 to 80 in length"),
            $"FifoQueue=yes gave {got}");
        var after = await SqsFidelity.Refusal(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        Ensure(after == (Gone, "The specified queue does not exist."), $"after the refused create, GetQueueUrl gave {after}");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        Ensure(FullMatch($"https://[^/]+/{ctx.Account}/{Regex.Escape(name)}", url),
            $"CreateQueue returned QueueUrl '{url}', not the account and queue name path");
        var attrs = await Attributes(sqs, url, "FifoQueue");
        Ensure(Py.Equal(attrs, new Dictionary<string, string> { ["FifoQueue"] = "true" }), $"the control queue reports {Py.Repr(attrs)}");
        Ensure((await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl == url, "GetQueueUrl missed the control queue");
    }
}
